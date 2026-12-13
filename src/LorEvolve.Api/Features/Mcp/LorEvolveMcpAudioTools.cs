using System.ComponentModel;
using System.Text.Json;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Media;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using static LorEvolve.Api.Features.Mcp.McpResults;

namespace LorEvolve.Api.Features.Mcp;

/// <summary>
/// The MCP audio tools: what MP3s an entry's Audio fields hold, and one of them as MCP audio content, so an AI app can listen
/// to a game's "Main Menu Theme". Read-only, over the same rows and object store the app reads, scoped to the caller's
/// universe and to live entries, Lore and project entries alike. Bytes go inline, never as a URL that outlives the
/// authorization; a track past <see cref="McpLimits.AudioInlineBytes"/> is refused with the entry's page link instead.
/// </summary>
[McpServerToolType]
public sealed partial class LorEvolveMcpAudioTools(
    LorEvolveDbContext db,
    McpCaller caller,
    McpSite site,
    IMediaObjectStore store,
    ILogger<LorEvolveMcpAudioTools> logger)
{
    public const string ListTool = "list_entry_audio";
    public const string GetTool = "get_entry_audio";

    private sealed record Head(Guid Id, string Name, string TypeName, Guid? ProjectId);

    [McpServerTool(Name = ListTool, Title = "List an entry's audio tracks", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("List the MP3 tracks an entry holds in its Audio fields, such as a game entry's \"Main Menu Theme\": each with its "
        + "field, file name and size. Give the entry by id: a lore entry's, or a project's own entry's from list_project_entries. "
        + "Listen to one with get_entry_audio.")]
    public async Task<CallToolResult> ListEntryAudioAsync(
        [Description("The entry's id, exactly as a result gave it.")] string entry,
        CancellationToken cancellationToken = default)
    {
        if (Guard(caller) is { } refused)
        {
            return refused;
        }

        if (!Guid.TryParse(entry, out var entryId) || await HeadAsync(entryId, cancellationToken) is not { } head)
        {
            return NotFound();
        }

        // An archived field's track stays stored and out of the read, as the entry read leaves it out.
        var tracks = await db.EntityFieldAudios.AsNoTracking().IgnoreQueryFilters()
            .Where(audio => audio.EntityId == head.Id && audio.FieldDefinition!.ArchivedAt == null)
            .OrderBy(audio => audio.FieldDefinition!.DisplayOrder)
            .Select(audio => new
            {
                fieldId = audio.FieldDefinitionId,
                field = audio.FieldDefinition!.Name,
                fileName = audio.FileName,
                bytes = audio.ByteSize,
                uploadedAt = audio.UploadedAt,
            })
            .ToListAsync(cancellationToken);

        return Result(new
        {
            entry = new { id = head.Id, name = head.Name, type = head.TypeName, projectId = head.ProjectId, url = EntryUrl(head) },
            tracks,
            note = tracks.Count == 0 ? "This entry holds no audio tracks." : null,
        });
    }

    [McpServerTool(Name = GetTool, Title = "Listen to an entry's audio track", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Fetch the MP3 one of an entry's Audio fields holds, as audio content, by the entry's id and the fieldId "
        + "list_entry_audio gave. Tracks up to 4 MB are handed over inline; a larger one is refused with a LorEvolve link where "
        + "the person can play it. The result also carries metadata. Client support for audio varies: if the person cannot "
        + "hear it, give them the link; do not claim the track was played unless it visibly was.")]
    public async Task<CallToolResult> GetEntryAudioAsync(
        [Description("The entry's id, exactly as a result gave it.")] string entry,
        [Description("The Audio field's id, exactly as list_entry_audio gave it.")] string field,
        CancellationToken cancellationToken = default)
    {
        if (Guard(caller) is { } refused)
        {
            return refused;
        }

        if (!Guid.TryParse(entry, out var entryId) || !Guid.TryParse(field, out var fieldId)
            || await HeadAsync(entryId, cancellationToken) is not { } head)
        {
            return NotFound();
        }

        var track = await db.EntityFieldAudios.AsNoTracking().IgnoreQueryFilters()
            .Where(audio => audio.EntityId == head.Id && audio.FieldDefinitionId == fieldId && audio.FieldDefinition!.ArchivedAt == null)
            .Select(audio => new { audio.ObjectKey, audio.ContentType, audio.ByteSize, audio.FileName, Field = audio.FieldDefinition!.Name })
            .FirstOrDefaultAsync(cancellationToken);
        if (track is null)
        {
            return NotFound();
        }

        var url = EntryUrl(head);
        if (track.ByteSize > McpLimits.AudioInlineBytes)
        {
            return Error(
                "audio_too_large",
                $"The track is {ImagePreparation.Megabytes(track.ByteSize)} MB, over the {ImagePreparation.Megabytes(McpLimits.AudioInlineBytes)} MB handed over inline. "
                + $"Give the person the LorEvolve link to play it: {url}",
                new { bytes = track.ByteSize, limit = McpLimits.AudioInlineBytes, url });
        }

        byte[] bytes;
        try
        {
            await using var stored = await store.GetAsync(track.ObjectKey, cancellationToken);
            if (stored is null)
            {
                return NotFound();
            }

            // Bounded as it streams, not only as the row says: a longer stream is refused, never cut into a partial track.
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stored.Content.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + read > McpLimits.AudioInlineBytes)
                {
                    return Error("audio_too_large", $"The track is over the inline limit. Give the person the LorEvolve link to play it: {url}", new { url });
                }

                buffer.Write(chunk, 0, read);
            }

            bytes = buffer.ToArray();
        }
        catch (MediaStorageException exception)
        {
            if (exception is MediaStorageFailedException)
            {
                LogStorageFailure(logger, entryId, exception);
            }

            return Error("storage_unavailable", MediaProblem.UnavailableDetail);
        }

        var about = new
        {
            entryId = head.Id,
            entryName = head.Name,
            entryType = head.TypeName,
            projectId = head.ProjectId,
            fieldId,
            field = track.Field,
            contentType = track.ContentType,
            bytes = bytes.Length,
            fileName = track.FileName,
            url,
        };

        return new CallToolResult
        {
            Content =
            [
                AudioContentBlock.FromBytes(bytes, track.ContentType),
                new TextContentBlock { Text = $"If the audio cannot be played in this client, [open the LorEvolve page]({url}). Sign-in and current access to this universe are required." },
                new TextContentBlock { Text = JsonSerializer.Serialize(about, Json) },
            ],
        };
    }

    /// <summary>A live entry of the caller's universe, Lore or project: the filter that hides project entries is lifted.</summary>
    private Task<Head?> HeadAsync(Guid id, CancellationToken cancellationToken) =>
        db.Entities.AsNoTracking().IgnoreQueryFilters()
            .Where(entity => entity.Id == id && entity.UniverseId == caller.UniverseId && entity.DeletedAt == null)
            .Select(entity => new Head(entity.Id, entity.Name, entity.EntityType!.Name, entity.ProjectId))
            .FirstOrDefaultAsync(cancellationToken);

    private string EntryUrl(Head entry) => entry.ProjectId is { } projectId
        ? $"{site.Base}/app/universes/{caller.UniverseId:D}/projects/{projectId:D}"
        : $"{site.Base}/app/universes/{caller.UniverseId:D}/lore/{entry.Id:D}";

    [LoggerMessage(Level = LogLevel.Error, Message = "Audio storage failed reading a track of entry {EntityId} for an MCP client.")]
    private static partial void LogStorageFailure(ILogger logger, Guid entityId, Exception exception);
}
