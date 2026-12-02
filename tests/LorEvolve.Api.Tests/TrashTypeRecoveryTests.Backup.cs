using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Trash;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>A backup carries tombstones (format 62, #610), so a restored copy can still recover the entry.</summary>
public sealed partial class TrashTypeRecoveryTests
{
    [Fact]
    public async Task A_backup_carries_the_tombstone_so_the_restored_entry_is_still_recoverable()
    {
        var w = await LoreWorld("tombbackup");
        var archive = await RawArchive(w.Client, Guid.Parse(w.U.Split('/')[^1]));

        var backup = RestoreTestClient.BackupOf(archive);
        Assert.Equal(64, backup.FormatVersion);
        Assert.Equal(("Ship", w.Ship), backup.Payload.EntityTypeTombstones!.Select(item => (item.OriginalName, item.EntityTypeId)).Single());

        var validated = await RestoreTestClient.Validated(w.Client, archive);
        var copy = $"/api/universes/{(await RestoreTestClient.Restored(w.Client, validated.Token, "Tombstone copy")).Id}";

        Assert.DoesNotContain((await w.Client.GetFromJsonAsync<List<EntityTypeResponse>>($"{copy}/entity-types"))!, type => type.Name.StartsWith("deleted-", StringComparison.Ordinal));
        var row = Assert.Single((await w.Client.GetFromJsonAsync<TrashPage>($"{copy}/trash"))!.Items);
        Assert.Equal((TrashRestoreBlock.TypeDeleted, "Ship"), (row.BlockedBy, row.EntityTypeName));
        var preview = (await w.Client.GetFromJsonAsync<TrashTypeRecoveryPreview>($"{copy}/trash/{row.Id}/type-recovery"))!;
        Assert.Equal(["Hull", "Rig"], preview.SourceFields.Select(field => field.Name));
    }
}
