using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Trash;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>A recovered link must fit its new field's type or group limit (#610).</summary>
public sealed partial class TrashTypeRecoveryTests
{
    [Fact]
    public async Task A_link_the_target_field_s_limit_refuses_is_400_by_source_field_and_the_entry_stays()
    {
        var w = await LoreWorld("tomblink");
        var port = await AddType(w, "Port");
        var planet = await AddType(w, "Planet");
        var harbor = await PostId($"{w.U}/entities", new EntityRequest(port, "Harbor", null, CanonStatus.Draft, null, null, null), w.Client);
        var craft = await AddType(w, "Craft");
        var dock = await AddField(w, craft, new FieldDefinitionRequest("Dock", EntityFieldKind.EntityReference, false, null, null, null, TargetEntityTypeId: port));
        var skiff = await PostId($"{w.U}/entities", new EntityRequest(craft, "Skiff", null, CanonStatus.Draft, null, null,
            [new FieldValueInput(dock, null, null, null, null, null, harbor)]), w.Client);
        (await w.Client.DeleteAsync($"{w.U}/entities/{skiff}")).EnsureSuccessStatusCode();
        await TombstoneAsync(craft);
        var raft = await AddType(w, "Raft");
        var landing = await AddField(w, raft, new FieldDefinitionRequest("Dock", EntityFieldKind.EntityReference, false, null, null, null, TargetEntityTypeId: planet));

        var refused = await w.Client.PostAsJsonAsync($"{w.U}/trash/{skiff}/type-recovery/restore", new TrashRecoveryRestoreRequest(raft, [new(dock, landing)]));
        await AssertCode(refused, HttpStatusCode.BadRequest, TrashTypeMapping.FieldIncompatibleCode);
        Assert.True(await StillTrashedWithValuesAsync(skiff, 1));
    }

    [Fact]
    public async Task The_preview_leaves_out_a_same_name_link_field_whose_limit_refuses_the_entry_and_lists_it_refused()
    {
        var w = await LoreWorld("tomblinkpreview");
        var port = await AddType(w, "Port");
        var planet = await AddType(w, "Planet");
        var harbor = await PostId($"{w.U}/entities", new EntityRequest(port, "Harbor", null, CanonStatus.Draft, null, null, null), w.Client);
        var craft = await AddType(w, "Craft");
        var dock = await AddField(w, craft, new FieldDefinitionRequest("Dock", EntityFieldKind.EntityReference, false, null, null, null, TargetEntityTypeId: port));
        var skiff = await PostId($"{w.U}/entities", new EntityRequest(craft, "Skiff", null, CanonStatus.Draft, null, null,
            [new FieldValueInput(dock, null, null, null, null, null, harbor)]), w.Client);
        (await w.Client.DeleteAsync($"{w.U}/entities/{skiff}")).EnsureSuccessStatusCode();
        await TombstoneAsync(craft);
        var raft = await AddType(w, "Raft");
        var landing = await AddField(w, raft, new FieldDefinitionRequest("Dock", EntityFieldKind.EntityReference, false, null, null, null, TargetEntityTypeId: planet));

        var target = (await w.Client.GetFromJsonAsync<TrashTypeRecoveryPreview>($"{w.U}/trash/{skiff}/type-recovery?entityTypeId={raft}"))!.Target!;

        Assert.Empty(target.Suggested);
        var pair = Assert.Single(target.Refused);
        Assert.Equal((dock, landing), (pair.FromFieldId, pair.ToFieldId));
    }
}
