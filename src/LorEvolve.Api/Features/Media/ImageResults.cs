namespace LorEvolve.Api.Features.Media;

/// <summary>Response helpers shared by the image endpoints.</summary>
public static class ImageResults
{
    /// <summary>
    /// A stored picture as a plain stream, no range processing: a derived variant is always WebP,
    /// the original keeps the content type it was uploaded with.
    /// </summary>
    public static IResult Stream(Stream content, string originalContentType, bool derived) =>
        Results.Stream(content, derived ? ImageContentTypes.Webp : originalContentType, enableRangeProcessing: false);
}
