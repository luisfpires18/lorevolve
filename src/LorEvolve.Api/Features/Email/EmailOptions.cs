namespace LorEvolve.Api.Features.Email;

/// <summary>
/// The <c>Email</c> section. Every setting is optional: without <see cref="ApiKey"/> and <see cref="From"/> email is off.
/// Nothing is checked at startup; a bad address is refused by the sender when a message goes out.
/// </summary>
public sealed class EmailOptions
{
    public string? ApiKey { get; set; }

    public string? From { get; set; }

    public string? ReplyTo { get; set; }
}
