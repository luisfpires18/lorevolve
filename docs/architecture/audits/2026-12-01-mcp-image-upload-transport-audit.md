# Audit: MCP picture upload transport and ChatGPT conversation exhaustion

Issue #611, plan and review on PR #633. Date: 2026-12-01. Investigation only: no product code changed. The measuring
test stays as a guard: `tests/LorEvolve.Api.Tests/McpImageTransportBudgetTests.cs`.
Follow-up fix: #635 ([LOREX-155]).

## Verdict

LorEvolve does not cause the ChatGPT "maximum length for this conversation" warning on the `image_file` route: a file
upload is a call of 300 bytes answered in 560 bytes, with one server-side fetch, whatever the picture's size. What can fill
a conversation is the other route. `image_base64` makes the model write the whole picture into the call: 4.37 MB of
request for a 3.04 MB picture, 10.4 MB for a 7.2 MB one. The tool text offers that route ("or as image_base64 if you can
read its bytes"), so a model that cannot or does not use the file route has been invited to it.

One defect is proven by measurement: the host caps a request body at 8 MiB, no `/mcp` route raises it, and the tool tells
the model "up to 8 MB". A base64 picture above about 6.29 MB is rejected by the transport with a 413 before the tool runs.
That is a wrong promise and a retry trap, independent of ChatGPT.

Not proven, and not provable from the server: which route ChatGPT used for the Corrupted Soldier upload, and how long the
conversation already was. Both need the owner's ChatGPT (deferred checks below).

## Current data flow

```
ChatGPT file ----> openai/fileParams { download_url, file_id }  in the tool call
  -> POST /mcp/universes/{id}  JSON-RPC, about 300 bytes
  -> LorEvolveMcpEntryImageTools.DownloadAsync  GET once, HTTPS, host *.oaiusercontent.com, no redirect, 8 MB stream cap, 20 s
  -> ImagePreparation  decode, pixel and size bounds
  -> AiChangeMediaEndpoints.HoldAsync  quarantined on the media store (R2), 64 MB staged per account
  -> { proposalId, status, reviewUrl, uploaded, message }  about 560 bytes
  -> the owner approves on the review page; approval attaches the picture

Base64 route: the same flow without the download; the bytes ride inside the call (1.33 characters per byte).
```

No Adobe, Drive or other hop exists in LorEvolve code (H5). Any intermediary between ChatGPT and the call is on the client
side and invisible here.

## Measurements

Test host, real HTTP JSON-RPC to the MCP endpoint, synthetic pictures (no universe content). Sizes are bytes on the wire,
from `ITestOutputHelper` lines of the test. No token figures: ChatGPT's accounting is not observable.

### A and B: one upload, by transport and picture size

| Picture (PNG) | Bytes | `image_base64` request | `image_file` request | Response (both) | Fetches |
| --- | --- | --- | --- | --- | --- |
| 640x480 | 5,640 | 7,865 | 300 | 560 | 0 / 1 |
| 1536x1024 noisy | 3,044,325 | 4,374,445 | 300 | 560 | 0 / 1 |
| 2300x1050 noise | 7,249,669 | 10,417,203 | 300 | 560 | 0 / 1 |

The file route's cost does not depend on the picture. The base64 route's request is the picture times 1.33 plus about 200
bytes, and the model has to produce it as output text. The response never carries bytes.

### C: baseline

`get_universe_overview` with no picture: 103 request, 1,118 response. A picture upload answers in about half of that.

### D: three uploads in sequence, each checked with a preview (the reported pattern)

| Transport | Upload request x3 | Upload response x3 | Preview response x3 | Total request | Total response |
| --- | --- | --- | --- | --- | --- |
| `image_file` | 300 each | 560 each | 5,704 each | 1,476 | 18,792 |
| `image_base64` | 4,374,445 each | 560 each | 5,704 each | 13,123,911 | 18,792 |

Picture 3,044,325 bytes each. The response side is constant and small on both transports. The request side is where the
transports differ: 1.5 KB against 13.1 MB for three uploads. The preview was a low-entropy test picture; a photograph's
preview is larger, so the 5.7 KB is a floor, not a typical value.

### E: failures

All errors are `invalid_image`, 234 to 293 bytes, none longer than 1 KB.

| Case | Request | Response | Text |
| --- | --- | --- | --- |
| host not allowed | 224 | 268 | That file link isn't one LorEvolve may download from. Nothing was staged. |
| plain http | 231 | 268 | same |
| no download_url | 176 | 268 | same |
| expired link (404) | 300 | 293 | The file link didn't give a file. It may have expired; send the picture again. Nothing was staged. |
| over 8 MB, length known | 300 | 234 | The picture is over 8 MB. Nothing was staged. |
| over 8 MB, length unknown | 300 | 234 | same (stream cap) |
| not a picture | 300 | 279 | That file is not an image LorEvolve can read. Use a JPEG, PNG or WebP. Nothing was staged. |
| invalid base64 | 168 | 247 | image_base64 isn't valid base64. Nothing was staged. |
| base64 over 8 MB | 12,583,077 | 234 | The picture is over 8 MB. Nothing was staged. |

H3: no `image_file` error mentions base64 so none invites a base64 retry. "send the picture again" is neutral: it does not
say to retry the file. The slow body case (20 s timeout) was not run; it is code-inspected only.

### F: reading a picture back (`get_lore_image`)

| Variant | Request | Response |
| --- | --- | --- |
| preview (default, 1024 px WebP) | 212 | 5,703 |
| thumbnail | 214 | 1,907 |
| original (3.04 MB source) | 213 | 4,375,654 |
| preview again | 212 | 5,703 |

Each fetch puts the variant into the conversation again, so a repeat costs the same. The original is the only expensive
variant (up to 4 MB, base64 on the wire) and is opt-in.

### H6: the transport's body cap

| Fact | Value |
| --- | --- |
| Kestrel `MaxRequestBodySize` (`Program.cs:57`) | 8,388,608 |
| `/mcp` routes with their own size limit | 0 of 4 |
| 4.0 MB picture as base64: request body | 5,333,498: accepted |
| 6.0 MB picture, request body | 8,000,165: accepted |
| 6.5 MB picture, request body | 8,666,831: 413 |
| 7.0 MB and 8.0 MB pictures | 9,333,498 and 10,666,831: 413 |

The largest base64 picture that fits is about 6.29 MB. The tool says "up to 8 MB", `ImagePreparation.MaxUploadBytes` is 8
MiB, and the file route does accept 8 MB. Limit of the method: the test host (TestServer) does not enforce Kestrel's limit,
which is why the existing 12 MB case in `McpEntryImageToolTests` reaches the tool and proves nothing about the transport.
The 413 rows come from a real Kestrel started in the test with the host's own configured limit value, not from the
production pipeline end to end. Production behavior of a hosting proxy in front of Kestrel is not covered.

## Hypotheses

| # | Result |
| - | --- |
| H1 ChatGPT sent base64 | Plausible, unproven. The cost is large (above) and the tool text invites the route. Cannot be observed server side. Owner check 1 decides it. |
| H2 `image_file` used, server side minimal | The server side is minimal and constant (300 / 560 bytes, one fetch). Whether the exhaustion came from the conversation itself cannot be seen from here. |
| H3 failure led to a base64 fallback | Not from our text: no file error mentions base64. A client may still choose to. |
| H4 `get_lore_image` adds images each time | True per fetch (5.7 KB preview, up to 4.4 MB original); small by default. Not a likely cause alone. |
| H5 unneeded intermediary | None in LorEvolve code. Client side: owner check 3. |
| H6 8 MB body cap | Proven (table above). |

## Code inspection

- `LorEvolveMcpEntryImageTools.cs`: two inputs, `image_file` (`McpFileInput`, `[McpMeta("openai/fileParams")]`) and
  `image_base64`. Description line 55 offers base64 without ranking the routes. Line 59 states "up to 8 MB".
- Download: HTTPS only, host allow-list `Mcp:ImageDownloadHosts` (default `oaiusercontent.com` suffix), 8 MB stream cap, 20 s
  timeout; the public-address guard and no-redirect are configured on the real handler in `McpSetup.cs`. The test replaces
  that handler, so those two are not exercised end to end here; the guard keeps its own unit coverage.
- `AiChangeMedia.HoldAsync`: writes under future keys before the database record, `MaxStagedBytesPerAccount` is 64 MB, a
  new upload for the same change replaces the earlier one and the old objects are swept after commit. A refused hold stages
  nothing (checked in `McpEntryImageToolTests`). Retention timing and the sweep were read, not measured.
- Approval attaches the held picture to the entry; `McpEntryImageToolTests` asserts the stored original exists and the
  held row is gone after approval. Image re-encoding fidelity was not measured here.
- Authorization: `propose_entry_image` is listed only to a connection that may propose (the viewer does not see it; a viewer
  call is `not_allowed`). The tool takes any entity of the universe, lore entry or project entry.
- Reading back: `get_lore_image` and `list_lore_images` serve lore entries and their appearances. A project entry's read
  (`get_project_entry`) lists its pictures with an `imageId` and sends no bytes (existing project entity test); this audit
  measured `get_lore_image` on a lore entry only, so how a game unit's picture is fetched, and what it costs, is not measured.

## External limits against LorEvolve

OpenAI's Apps SDK reference states that `openai/fileParams` hands the tool a temporary `download_url` and `file_id`, and
states no size limit on tool arguments or results and no conversation length rule. The warning is a ChatGPT product limit
that LorEvolve cannot read. Not stated in the docs: whether a model-generated image is offered as a file parameter, or only
a user upload. Anything about how ChatGPT counts a tool call is unverified.

Claude Code style clients: a local path is never usable by a remote MCP server, and `image_file` downloads work only from
allowed hosts, so a non-OpenAI client has `image_base64` as its only supported route today and meets H6 at about 6.29 MB.
Another client's own file mechanism is unverified.

## Recommended path

1. File first. Reword the tool description: send `image_file`; `image_base64` only for a client that already holds the
   bytes, never something to assemble in text.
2. On an `image_file` failure, say to retry the file, not to fall back to base64.
3. H6: raise the `/mcp` route body limit to cover base64 of 8 MB (about 11.2 MB), or lower the stated base64 ceiling to what
   fits (about 6 MB) in the tool text and ADR 0062. Either way the text and the limit must agree.
4. Keep the compact payloads. The regression guard is in the test class below.
5. `get_lore_image`: keep the preview default. No change without a measured cost.

## Regression criteria

`McpImageTransportBudgetTests` asserts: a success or error answer stays under 1 KB and carries no picture bytes; an
`image_file` request stays under 600 bytes and fetches once; three uploads add a constant response size; the 6 MB base64
body passes and the 8 MB one is refused at Kestrel's limit. After the follow-up changes the limit or the text, the last
assertion changes with it.

## Deferred owner checks

1. In ChatGPT, redo the Corrupted Soldier upload with the connector's tool-call details open: record whether the call used
   `image_file` or `image_base64`, and the argument size shown.
2. Whether ChatGPT offers a model-generated image as a file parameter, or only a user-uploaded file.
3. Whether Adobe or Drive connectors were enabled in that chat (H5).
4. How long the conversation already was when the warning appeared.
5. A controlled run: three uploads in a fresh and in an already-long conversation, plus a no-upload control with the same
   number of turns, noting whether and when the warning appears.

## Visibility limits

LorEvolve MCP is stateless (`HttpServerSessionMode.Stateless`): the server sees no conversation, its length or its token
count. Fresh against long, and what ChatGPT does with a tool result, are client side. Everything measured here is bytes
on the wire in a test host.

## Follow-up

#635 ([LOREX-155]): file-first tool description, file-failure wording and the `/mcp` body limit, with tests. Filed
because H6 is proven and the description offers the base64 route (H1 plausible).
