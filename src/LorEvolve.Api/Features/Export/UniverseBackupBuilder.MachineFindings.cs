using LorEvolve.Api.Data;
using LorEvolve.Api.Features.CanonIntegrity;
using LorEvolve.Api.Features.Ideas;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Maps;
using LorEvolve.Api.Features.Progression;
using LorEvolve.Api.Features.Publishing;
using LorEvolve.Api.Features.Restore;
using LorEvolve.Api.Features.Systems;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Export;

public sealed partial class UniverseBackupBuilder
{
    /// <summary>
    /// The machine findings the author dismissed (version 59, #360), carried as the rule dismissals are: what the
    /// fingerprint was taken over, so a restore can take it again from the restored ids.
    /// </summary>
    private async Task<IReadOnlyList<BackupDismissedMachineFinding>> DismissedMachineFindingsAsync(
        Guid universeId,
        CancellationToken cancellationToken)
    {
        var dismissed = await db.WorldLogicFindingMachines.AsNoTracking()
            .Where(link => link.Finding!.UniverseId == universeId
                && link.Finding.Status == WorldLogicFindingStatus.Dismissed)
            .Select(link => new
            {
                link.SystemId,
                link.Finding!.ProjectId,
                link.Check,
                link.StateId,
                link.SubjectId,
                link.Value,
                link.Finding.Outcome,
                link.Finding.ErrorCode,
                link.Finding.RuleVersion,
                link.Finding.SchemaVersion,
                link.Finding.Rationale,
                link.Finding.Fingerprint,
                link.Finding.CreatedAt,
                link.Finding.UpdatedAt,
                Evidence = link.Finding.Evidence
                    .OrderBy(item => item.SortOrder)
                    .Select(item => new BackupFindingEvidence(item.Source, item.SourceRowId, item.Role))
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        return
        [
            .. dismissed
                .OrderBy(finding => finding.Fingerprint, StringComparer.Ordinal)
                .Select(finding => new BackupDismissedMachineFinding(
                    finding.SystemId,
                    finding.ProjectId,
                    finding.Check,
                    finding.StateId,
                    finding.SubjectId,
                    finding.Value,
                    finding.Outcome,
                    finding.ErrorCode,
                    finding.RuleVersion,
                    finding.SchemaVersion,
                    finding.Rationale,
                    finding.Evidence,
                    Utc(finding.CreatedAt),
                    Utc(finding.UpdatedAt))),
        ];
    }
}
