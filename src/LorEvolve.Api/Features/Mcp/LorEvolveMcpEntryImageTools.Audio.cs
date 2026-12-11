using System.ComponentModel;
using LorEvolve.Api.Features.AiChanges;
using LorEvolve.Api.Features.Lore;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using static LorEvolve.Api.Features.Mcp.McpResults;

namespace LorEvolve.Api.Features.Mcp;

/// <summary>
/// The AI proposes an MP3 for one Audio field of an entry, such as a game level's "Main Menu Theme": one media change is
/// staged with the field named, exactly as <see cref="ProposeEntryImageAsync"/> stages a picture. A file the person uploaded
/// in the conversation is fetched by the same vetted link download and held for review; without one, the change waits on the
/// review page, where the person uploads the MP3. Nothing is attached until the person approves.
/// </summary>
public sealed partial class LorEvolveMcpEntryImageTools
{
    public const string ProposeAudioTool = "propose_entry_audio";

    [McpServerTool(Name = ProposeAudioTool, Title = "Propose an MP3 for an entry's Audio field", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [McpMeta("openai/fileParams", JsonValue = """["audio_file"]""")]
    [Description("Send an MP3 for one Audio field of an entry - a lore entry, or a project's entry such as a game's level - for the person to review in LorEvolve. "
        + "Only when the person asked for it. It becomes the field's track, replacing the current one once approved. Find Audio fields with get_project_schema or get_change_options, "
        + "and current tracks with list_entry_audio. Send audio_file only for a file the person uploaded in this conversation. "
        + "Otherwise send no file: the change is staged and the result gives a review link where the person uploads it. Never write audio out as base64. "
        + "MP3 only, up to 20 MB. Nothing changes until the person approves it.")]
    public async Task<CallToolResult> ProposeEntryAudioAsync(
        [Description("The entry's id, exactly as a read tool gave it.")] string entry,
        [Description("The Audio field's id, exactly as a read tool gave it.")] string field,
        [Description("Optional: one short line for the reviewer, such as \"Calm main menu loop\".")] string? note = null,
        [Description("Optional: the MP3, as a file the person uploaded in this conversation. Leave it out otherwise.")] McpFileInput? audio_file = null,
        CancellationToken cancellationToken = default)
    {
        if (await RoleAsync(db, caller, cancellationToken) is not { } role)
        {
            return Error("not_allowed", "Your role in this universe can only read, or this connection can't propose changes. Nothing was staged.");
        }

        if (!Guid.TryParse(entry, out var entityId) || !Guid.TryParse(field, out var fieldId))
        {
            return Error("invalid_input", "Give the entry's id and the Audio field's id, exactly as a read tool gave them.");
        }

        // Project entries sit behind the lore filter; an explicit, universe-scoped read is the one that may see them.
        var name = await db.Entities.IgnoreQueryFilters().AsNoTracking()
            .Where(candidate => candidate.Id == entityId && candidate.UniverseId == caller.UniverseId && candidate.DeletedAt == null)
            .Select(candidate => candidate.Name)
            .FirstOrDefaultAsync(cancellationToken);
        if (name is null)
        {
            return Error("not_found", "That entry isn't in this universe, or it is in the Trash. Nothing was staged.");
        }

        if (!await EntityFieldAudioEndpoints.IsAudioFieldOfAsync(db, caller.UniverseId, entityId, fieldId, cancellationToken))
        {
            return Error("not_found", "That field isn't an Audio field of this entry's type. Nothing was staged.");
        }

        MemoryStream? bytes = null;
        if (audio_file is not null)
        {
            (bytes, var problem) = await DownloadAsync(audio_file, cancellationToken, EntityFieldAudioEndpoints.MaxUploadBytes, AudioTooLarge);
            if (problem is not null)
            {
                return Error("invalid_input", problem);
            }

            if (!EntityFieldAudioEndpoints.LooksLikeMp3(bytes!.GetBuffer().AsSpan(0, (int)Math.Min(bytes.Length, 4))))
            {
                await bytes.DisposeAsync();
                return Error("invalid_input", "That file is not an MP3. Nothing was staged.");
            }
        }

        using var _ = bytes;
        var staged = await AiChangeStaging.StageAsync(
            db,
            clock,
            caller.UniverseId,
            caller.UserId,
            new AiChangeOrigin(AiChangeSource.Mcp, caller.ConnectionId, caller.ClientName, caller.CanProposeSchema),
            new AiChangeSubmission(
                string.IsNullOrWhiteSpace(note) ? $"An MP3 for {name}" : note,
                [new AiChangeOperationInput("audio", "create", "image", Image: new AiImageInput(entityId, null, note, null, fieldId))]),
            cancellationToken);
        if (staged.Proposal is not { } made)
        {
            return Error("invalid_proposal", "Nothing was staged: " + string.Join(" ", staged.Issues.Select(issue => issue.Message)));
        }

        var reviewUrl = ReviewUrl(made.Id);
        if (bytes is null)
        {
            return Result(new
            {
                proposalId = made.Id,
                status = "waiting_for_review",
                reviewUrl,
                uploaded = false,
                message = "Staged for review without the MP3. Give the person the review link: they upload the MP3 there and approve it. Don't say the track was added.",
            });
        }

        var refusal = await AiChangeMediaEndpoints.HoldAsync(
            db, store, clock, loggerFactory.CreateLogger(AiChangeMediaEndpoints.LoggerName), caller.UniverseId, made.Id, made.Operations.Single().Id,
            caller.UserId, role, new MediaValues(entityId, null, note, null, fieldId), bytes, prepared: null, FileName(name, "mp3"), cancellationToken);

        return Result(new
        {
            proposalId = made.Id,
            status = "waiting_for_review",
            reviewUrl,
            uploaded = refusal is null,
            message = refusal is null
                ? "Staged for review with the MP3. Nothing in the universe has changed: tell the person to listen and approve or reject it on the review page."
                : $"Staged for review, but the MP3 could not be held: {refusal.Message} Tell the person to upload it on the review page. Don't say the track was added.",
        });
    }

    private static readonly string AudioTooLarge =
        $"The MP3 is over {EntityFieldAudioEndpoints.MaxUploadBytes / (1024 * 1024)} MB. Nothing was staged.";
}
