using System.ComponentModel.DataAnnotations;

namespace LorEvolve.Api.Features.Email;

/// <summary>
/// The <c>Email</c> section. Every setting is optional: without <see cref="ApiKey"/> and <see cref="From"/> email is off.
/// Only the format of an address is checked, and only when one is given.
/// </summary>
public sealed class EmailOptions
{
    public string? ApiKey { get; set; }

    [RegularExpression(@"^(\s*|.*@.*)$", ErrorMessage = "Email:From must contain an address.")]
    public string? From { get; set; }

    [RegularExpression(@"^(\s*|.*@.*)$", ErrorMessage = "Email:ReplyTo must contain an address.")]
    public string? ReplyTo { get; set; }
}
