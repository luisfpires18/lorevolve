namespace LorEvolve.Api.Features.Media;

/// <summary>Content types the image pipeline reads and writes.</summary>
public static class ImageContentTypes
{
    /// <summary>The output of every derived picture: thumbnail, card, crop, display.</summary>
    public const string Webp = "image/webp";

    public const string Jpeg = "image/jpeg";

    public const string Png = "image/png";

    /// <summary>True for the three formats the upload gate accepts as an original.</summary>
    public static bool IsStoredOriginal(string? contentType) => contentType is Jpeg or Png or Webp;

    /// <summary>
    /// The file extension for a stored content type. Derived from the type that was decided by
    /// decoding the bytes, never from the object key and never from what the author called the
    /// file, so the name in the archive says what the file actually is.
    /// </summary>
    public static string ExtensionFor(string contentType) => contentType switch
    {
        Jpeg => "jpg",
        Png => "png",
        Webp => "webp",

        // Unreachable while the upload gate accepts exactly three formats. Kept honest rather
        // than throwing: a backup must not fail because of a leaf name.
        _ => "bin",
    };
}
