namespace LorEvolve.Api.Features.Admin;

/// <summary>The <c>PlatformAdmin</c> section. <see cref="OwnerUserId"/> is optional: unset means no account is made Admin.</summary>
public sealed class PlatformAdminOptions
{
    public string? OwnerUserId { get; set; }
}
