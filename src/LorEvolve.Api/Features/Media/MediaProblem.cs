namespace LorEvolve.Api.Features.Media;

/// <summary>
/// The one refusal for a request that needed object storage and did not get it (Issue #108).
///
/// Six features upload or read pictures, and each answered a <see cref="MediaStorageException"/> with its own copy of
/// the same 503. They now share this one, so the refusal carries one stable <c>code</c> rather than a different one per
/// feature: a client that has words for "image storage is unavailable" has them everywhere, and the web app's
/// dictionary needs a single entry.
///
/// The <c>detail</c> is a fixed English sentence, never the exception's text: a storage failure can carry provider,
/// bucket or endpoint details. The callers log the exception where they catch it.
/// </summary>
public static class MediaProblem
{
    /// <summary>Stable marker for the 503 when object storage is not configured or did not answer.</summary>
    public const string UnavailableCode = "image_storage_unavailable";

    /// <summary>The fixed sentence every 503 and MCP storage error carries.</summary>
    public const string UnavailableDetail = "Image storage could not complete the request. Try again later.";

    /// <summary>The 503.</summary>
    public static IResult Unavailable(MediaStorageException exception) =>
        Results.Problem(
            title: "Image storage is unavailable.",
            detail: UnavailableDetail,
            statusCode: StatusCodes.Status503ServiceUnavailable,
            extensions: new Dictionary<string, object?> { ["code"] = UnavailableCode });
}
