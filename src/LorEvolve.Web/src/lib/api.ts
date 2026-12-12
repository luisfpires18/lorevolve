import { apiErrorMessage, currentLocale, t } from '../i18n'

/**
 * Shape of an RFC 7807 response, plus the field errors ASP.NET Core adds and the
 * extensions this API flattens alongside them. `code` is a stable machine-readable
 * marker on the refusals that carry one, so a client never has to match prose.
 */
interface ProblemDetails {
  title?: string
  detail?: string
  errors?: Record<string, string[]>
  code?: string
}

/**
 * A failed request, carrying per-field messages when the API supplied them.
 *
 * `code` and `problem` exist for the refusals that say more than a sentence. The whole
 * body is kept rather than parsed here, because what a given code carries alongside it is
 * that feature's business - see `canon/blocked.ts` for the one case that has any.
 */
export class ApiError extends Error {
  readonly status: number
  readonly fieldErrors: Record<string, string>
  readonly code: string | null
  readonly problem: unknown

  constructor(
    status: number,
    message: string,
    fieldErrors: Record<string, string> = {},
    code: string | null = null,
    problem: unknown = null,
  ) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.fieldErrors = fieldErrors
    this.code = code
    this.problem = problem
  }
}

/** The API's own message when the failure is an `ApiError`, else the caller's fallback. */
export function messageFromError(error: unknown, fallback: string): string {
  return error instanceof ApiError ? error.message : fallback
}

function flattenFieldErrors(errors: Record<string, string[]> | undefined) {
  const flattened: Record<string, string> = {}
  for (const [field, messages] of Object.entries(errors ?? {})) {
    if (messages.length > 0) {
      flattened[field.toLowerCase()] = messages[0]
    }
  }
  return flattened
}

/**
 * One failed response, read the same way whichever transport carried it.
 *
 * Exported because the upload helper in `lib/upload.ts` uses `XMLHttpRequest` rather than
 * `fetch` - it is the only way to see byte progress - and a failure there has to become exactly
 * the `ApiError` every caller already handles.
 */
export function apiErrorFrom(
  status: number,
  payload: unknown,
  fallbackMessage: string = t('shell.api.fallbackError'),
) {
  const problem = (payload ?? {}) as ProblemDetails
  const fieldErrors = flattenFieldErrors(problem.errors)
  // A refusal LorEvolve has words for is said in the reader's language; anything else keeps the server's own
  // English sentence, so a refusal is never swallowed and the API can add one without the web app changing (#108).
  const translated = problem.code ? apiErrorMessage(problem.code) : null
  const message =
    translated ??
    problem.detail ??
    Object.values(fieldErrors)[0] ??
    problem.title ??
    fallbackMessage

  return new ApiError(status, message, fieldErrors, problem.code ?? null, payload)
}

/** A failed `fetch` response (body read as ProblemDetails when it is JSON) as the `ApiError` every caller handles. */
export async function apiErrorFromResponse(response: Response, fallbackMessage?: string) {
  const isJson = response.headers.get('content-type')?.includes('json') ?? false
  return apiErrorFrom(response.status, isJson ? await response.json() : null, fallbackMessage)
}

/**
 * Fired on `window` when the API answers 401 outside `/api/auth/`: the session ended while the author was working. Only
 * a missing session gets a 401 there (a wrong password is `/api/auth/` and stays the screen's own answer), so
 * `AuthProvider` clears the user and the route guards send them to sign in, remembering where they were.
 */
export const SESSION_ENDED = 'lorevolve:session-ended'

/** What any screen says when the server could not be reached at all. */
export function networkFailure() {
  return t('shell.api.networkFailure')
}

/**
 * Calls the API on the same origin. The session cookie is HttpOnly, so the browser
 * attaches it and no token is ever held in JavaScript.
 */
/**
 * Reads started before anything asked for them (`warmStart`), each held for the one caller that asks for the same
 * address next. One use only, and only within a few seconds: a read taken from here is exactly the read the screen would
 * have made, just started at boot instead of three round trips later, and nothing here outlives a write.
 */
const primed = new Map<string, { at: number; read: Promise<unknown> }>()
const PRIMED_FOR_MS = 10_000
let priming = 0

/** Starts a GET now and keeps its answer for the first screen that asks for the same address; hands the read back too. */
export function prime<T>(read: () => Promise<T>): Promise<T> {
  priming++
  try {
    const started = read()
    started.catch(() => undefined)
    return started
  } finally {
    priming--
  }
}

export function apiFetch<T>(path: string, init?: RequestInit): Promise<T> {
  if ((init?.method ?? 'GET').toUpperCase() === 'GET') {
    if (priming > 0) {
      const read = performFetch<T>(path, init, true)
      primed.set(path, { at: Date.now(), read })
      return read
    }
    const hit = primed.get(path)
    if (hit) {
      primed.delete(path)
      if (Date.now() - hit.at < PRIMED_FOR_MS) return hit.read as Promise<T>
    }
  }
  return performFetch<T>(path, init, false)
}

async function performFetch<T>(
  path: string,
  init: RequestInit | undefined,
  isPrimed: boolean,
): Promise<T> {
  // A FormData body carries its own multipart content type, complete with the boundary the
  // browser generated. Declaring JSON over it would make the request unparseable, so the
  // default only applies to the JSON bodies every other call sends.
  const isForm = init?.body instanceof FormData

  let response: Response
  try {
    response = await fetch(path, {
      ...init,
      credentials: 'same-origin',
      headers: {
        Accept: 'application/json',
        // The language the reader chose here, not the list the browser sends of its own accord (ADR 0071). The API
        // writes in it where it writes at all: the two emails, a new universe's starter types, and the language it
        // tells a connected AI app to answer in.
        'Accept-Language': currentLocale(),
        ...(init?.body && !isForm ? { 'Content-Type': 'application/json' } : {}),
        ...init?.headers,
      },
    })
  } catch (error: unknown) {
    // An abort is the caller's own doing and is passed on as it is. Anything else is the network, and the browser's
    // own words for it ("Failed to fetch", "NetworkError when…") are not something to put in front of an author.
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new ApiError(0, networkFailure(), {}, null, null)
  }

  if (response.status === 204) {
    return undefined as T
  }

  const isJson = response.headers.get('content-type')?.includes('json') ?? false
  const payload: unknown = isJson ? await response.json() : null

  if (!response.ok) {
    // A primed read that meets no session is not a session that ended: the session probe beside it says so itself.
    if (response.status === 401 && !path.startsWith('/api/auth/') && !isPrimed) {
      window.dispatchEvent(new Event(SESSION_ENDED))
    }
    throw apiErrorFrom(response.status, payload)
  }

  return payload as T
}
