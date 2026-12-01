using System.Text.Json.Nodes;
using LorEvolve.Api.Features.Restore;
using static LorEvolve.Api.Tests.RestoreTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>Deleted types in a backup (version 62, #610): a tombstone must name a type of the file that no live entry uses.</summary>
public sealed partial class BackupValidationTests
{
    [Fact]
    public async Task A_tombstone_naming_no_type_or_a_type_a_live_entry_uses_is_refused()
    {
        var (client, archive) = await Setup("tombstones");

        static JsonArray One(string typeId, string name) =>
            [new JsonObject { ["entityTypeId"] = typeId, ["originalName"] = name, ["deletedAt"] = "2026-11-30T10:00:00Z" }];

        await AssertIssue(
            client,
            Rewrite(archive, root => Payload(root)["entityTypeTombstones"] = One(Guid.NewGuid().ToString(), "Gone")),
            BackupIssueCodes.MissingReference,
            "deleted type");
        await AssertIssue(
            client,
            Rewrite(archive, root => Payload(root)["entityTypeTombstones"] = One(EntityNamed(root, "Corin Ash")["entityTypeId"]!.GetValue<string>(), "Person")),
            BackupIssueCodes.InvalidValue,
            "outside the Trash");
        await AssertIssue(
            client,
            Rewrite(archive, root => Payload(root)["entityTypeTombstones"] = One(EntityNamed(root, "Corin Ash")["entityTypeId"]!.GetValue<string>(), " ")),
            BackupIssueCodes.MissingMember,
            "name");
    }
}
