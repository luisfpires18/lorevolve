using LorEvolve.Api.Features.CanonIntegrity;
using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.RuleValidation;
using LorEvolve.Api.Features.Systems;
using LorEvolve.Api.Features.WorldRules;

namespace LorEvolve.Api.Features.Restore;

/// <summary>The rule part of a backup's content checks: world rules, system rules, Systems, validation terms and dismissed findings.</summary>
internal static partial class BackupValidation
{
    private sealed partial class ContentChecks
    {
        /// <summary>A rule's shape only: an id, a title, a description that is there and fits. What it says is never judged.</summary>
        private void CheckWorldRule(BackupWorldRule rule)
        {
            if (rule is null)
            {
                Missing("a world rule");
                return;
            }

            var what = $"The world rule {Quote(rule.Title)}";
            Register(rule.Id, what);
            Text(rule.Title, WorldRuleLimits.TitleMaxLength, $"{what}'s title", required: true);

            if (rule.Description is null)
            {
                Missing($"the description of {what.ToLowerInvariant()}");
            }
            else
            {
                Text(rule.Description, WorldRuleLimits.DescriptionMaxLength, $"{what}'s description");
            }

            // A check's shape only: a pattern LorEvolve knows, terms of the right kind in the file, a limit it can count to.
            if (rule.Validation is { } check
                && Defined(check.Kind, $"{what}'s check")
                && check.Kind != WorldRuleValidationKind.None)
            {
                Term(check.EventKindTermId, ValidationTermKind.EventKind, $"{what}'s check limits an event kind the backup does not hold.");
                Term(check.MethodTermId, ValidationTermKind.Method, $"{what}'s check limits a method the backup does not hold.");

                if (check.MaxOccurrences is < 1 or > RuleValidationLimits.MaxOccurrencesCeiling)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what}'s check has a limit that is not a whole number from 1 to {RuleValidationLimits.MaxOccurrencesCeiling:N0}.");
                }
            }
        }

        // ---------- World Logic ----------

        /// <summary>
        /// Each rule definition's id, words, scope, condition and declared dependencies (version 44, ADR 0072).
        ///
        /// The condition is checked with the same <see cref="ConditionSchema"/> a save is held to, so a file cannot
        /// restore a tree the endpoints would have refused. Its ids are not resolved here: a restore translates every
        /// id it knows and leaves the rest, and an id the file does not hold is reported by evaluation as
        /// <c>invalid_reference</c> rather than refusing a whole restore over one rule.
        /// </summary>
        private void CheckSystemRules(IReadOnlyList<BackupSystemRule> rules)
        {
            foreach (var rule in rules)
            {
                if (rule is null)
                {
                    Missing("a rule definition");
                    continue;
                }

                var what = $"The rule {Quote(rule.Title)}";
                Register(rule.Id, what);
                _systemRules.Add(rule.Id);

                if (rule.ProjectId is { } ruleProject)
                {
                    _systemRuleProjects[rule.Id] = ruleProject;
                }

                Text(rule.Title, WorldLogicLimits.NameMaxLength, $"{what}'s title", required: true);

                if (rule.Description is null)
                {
                    Missing($"the description of {what.ToLowerInvariant()}");
                }
                else
                {
                    Text(rule.Description, WorldLogicLimits.DescriptionMaxLength, $"{what}'s description");
                }

                CheckWorldLogicScope(rule.Scope, rule.ProjectId, what);
                CheckCondition(rule.SchemaVersion, rule.Condition, what);
                CheckExceptions(rule.SchemaVersion, rule.Exceptions, what);

                if (rule.Version < 1)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} is at a version below 1.");
                }

                if (rule.DependsOn.Count > WorldLogicLimits.MaxDependenciesPerRule)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} declares more dependencies than LorEvolve allows.");
                }

                if (rule.DependsOn.Contains(rule.Id))
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} depends on itself.");
                }

                foreach (var revision in rule.Revisions)
                {
                    if (revision is null)
                    {
                        Missing($"a saved state of {what.ToLowerInvariant()}");
                        continue;
                    }

                    Text(revision.Title, WorldLogicLimits.NameMaxLength, $"{what}'s saved title", required: true);
                    Text(revision.Body, WorldLogicLimits.DescriptionMaxLength, $"{what}'s saved description");
                    CheckCondition(revision.SchemaVersion, revision.Condition, $"{what}'s saved state");
                    CheckExceptions(revision.SchemaVersion, revision.Exceptions, $"{what}'s saved state");
                }
            }

            // The dependency ids after every rule is registered, so order in the file never decides the answer.
            foreach (var rule in rules)
            {
                if (rule is null)
                {
                    continue;
                }

                foreach (var dependency in rule.DependsOn)
                {
                    if (!_systemRules.Contains(dependency))
                    {
                        Add(
                            BackupIssueCodes.MissingReference,
                            $"The rule {Quote(rule.Title)} depends on a rule the backup does not hold.");
                    }
                }
            }
        }

        /// <summary>
        /// Each System's id, name, scope, saved states and the rule definitions it references (version 44).
        /// Two Systems in one scope never share a name, which is what the unique index enforces on a restore.
        /// </summary>
        private void CheckLoreSystems(IReadOnlyList<BackupLoreSystem> systems)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);

            foreach (var system in systems)
            {
                if (system is null)
                {
                    Missing("a System");
                    continue;
                }

                var what = $"The System {Quote(system.Name)}";
                Register(system.Id, what);
                _loreSystems.Add(system.Id);

                if (Text(system.Name, WorldLogicLimits.NameMaxLength, $"{what}'s name", required: true)
                    && !names.Add(FormattableString.Invariant($"{system.ProjectId}|{system.Name}")))
                {
                    Add(BackupIssueCodes.Duplicate, $"Two Systems in one scope are both called {Quote(system.Name)}.");
                }

                Text(system.Summary, WorldLogicLimits.SummaryMaxLength, $"{what}'s summary");
                CheckWorldLogicScope(system.Scope, system.ProjectId, what);

                if (system.Version < 1)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} is at a version below 1.");
                }

                if (system.RuleIds.Count > WorldLogicLimits.MaxRulesPerSystem)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} references more rules than LorEvolve allows.");
                }

                if (system.RuleIds.Distinct().Count() != system.RuleIds.Count)
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} references one rule twice.");
                }

                foreach (var ruleId in system.RuleIds)
                {
                    if (!_systemRules.Contains(ruleId))
                    {
                        Add(BackupIssueCodes.MissingReference, $"{what} references a rule the backup does not hold.");
                    }
                }

                foreach (var revision in system.Revisions)
                {
                    if (revision is null)
                    {
                        Missing($"a saved state of {what.ToLowerInvariant()}");
                        continue;
                    }

                    Text(revision.Title, WorldLogicLimits.NameMaxLength, $"{what}'s saved name", required: true);
                    Text(revision.Body, WorldLogicLimits.SummaryMaxLength, $"{what}'s saved summary");
                }

                if (system.Machine is { } machine)
                {
                    CheckSystemMachine(machine, system.ProjectId, what);
                }
            }
        }

        /// <summary>
        /// A System's machine (version 57, ADR 0073), held to the same check a save is, and every guard a rule
        /// definition this file holds that is the universe's or the System's own project's.
        /// </summary>
        private void CheckSystemMachine(BackupSystemMachine machine, Guid? systemProject, string what)
        {
            if (machine.States is null || machine.Transitions is null)
            {
                Missing($"the states or transitions of {what.ToLowerInvariant()}'s machine");
                return;
            }

            var request = new SystemMachineRequest(
                machine.SchemaVersion,
                new SystemMachineBinding(machine.SubjectType, machine.Attribute),
                [
                    .. machine.States.Select(state => state is null
                        ? null!
                        : new SystemMachineState(state.Id, state.Name, state.Value, state.Initial, state.X, state.Y)),
                ],
                [
                    .. machine.Transitions.Select(transition => transition is null
                        ? null!
                        : new SystemMachineTransition(
                            transition.Id, transition.FromStateId, transition.ToStateId, transition.Label, transition.GuardRuleId)),
                ],
                ExpectedVersion: null);

            if (SystemMachineEndpoints.Problem(request) is { } problem)
            {
                Add(BackupIssueCodes.InvalidValue, $"{what}'s machine cannot be saved as it is: {problem.Message}");
                return;
            }

            foreach (var transition in machine.Transitions)
            {
                if (transition.GuardRuleId is not { } guard)
                {
                    continue;
                }

                if (!_systemRules.Contains(guard))
                {
                    Add(BackupIssueCodes.MissingReference, $"{what}'s machine names a guard the backup does not hold.");
                }
                else if (_systemRuleProjects.TryGetValue(guard, out var guardProject) && guardProject != systemProject)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what}'s machine names a guard from another project.");
                }
            }
        }

        /// <summary>
        /// A rule's exceptions, held to the same structural check a save is (version 45, ADR 0072). An exception
        /// without a condition to except from is a modelling mistake the restore reports rather than carries.
        /// </summary>
        private void CheckExceptions(int? schemaVersion, string? exceptions, string what)
        {
            if (exceptions is null)
            {
                return;
            }

            if (schemaVersion is null)
            {
                Add(BackupIssueCodes.InvalidValue, $"{what} carries exceptions without a schema version.");
                return;
            }

            if (ConditionSchema.ValidateExceptions(exceptions, schemaVersion.Value) is { } problem)
            {
                Add(
                    BackupIssueCodes.InvalidValue,
                    $"{what}'s exceptions are not ones LorEvolve can read ({problem.Code} at {problem.Path}).");
            }
        }

        /// <summary>A scope and its project agree, and the project is one this file holds.</summary>
        private void CheckWorldLogicScope(WorldLogicScope scope, Guid? projectId, string what)
        {
            if (!Enum.IsDefined(scope))
            {
                Add(BackupIssueCodes.InvalidValue, $"{what} is in a scope LorEvolve does not have.");
                return;
            }

            switch (scope)
            {
                case WorldLogicScope.Universe when projectId is not null:
                    Add(BackupIssueCodes.InvalidValue, $"{what} is the universe's but names a project.");
                    break;

                case WorldLogicScope.Project when projectId is null:
                    Add(BackupIssueCodes.InvalidValue, $"{what} is a project's but names no project.");
                    break;

                case WorldLogicScope.Project when !_projects.Contains(projectId!.Value):
                    Add(BackupIssueCodes.MissingReference, $"{what} is in a project the backup does not hold.");
                    break;
            }
        }

        /// <summary>
        /// A condition's text and schema version, held to the same structural check a save is (ADR 0072). Both null
        /// is a rule that is words only, which is normal; one without the other is not.
        /// </summary>
        private void CheckCondition(int? schemaVersion, string? condition, string what)
        {
            if (condition is null && schemaVersion is null)
            {
                return;
            }

            if (condition is null || schemaVersion is null)
            {
                Add(BackupIssueCodes.InvalidValue, $"{what} carries a condition without its schema version, or the reverse.");
                return;
            }

            if (ConditionSchema.Validate(condition, schemaVersion.Value) is { } problem)
            {
                Add(
                    BackupIssueCodes.InvalidValue,
                    $"{what}'s condition is not one LorEvolve can read ({problem.Code} at {problem.Path}).");
            }
        }

        // ---------- Event kinds and methods ----------

        /// <summary>Each term's id, kind and name, and no two of one kind an author could not tell apart. Nothing a name says is judged.</summary>
        private void RegisterValidationTerms(IReadOnlyList<BackupValidationTerm> terms)
        {
            var names = new HashSet<(ValidationTermKind, string)>();

            foreach (var term in terms)
            {
                if (term is null)
                {
                    Missing("an event kind or method");
                    continue;
                }

                var what = $"The event kind or method {Quote(term.Name)}";
                Register(term.Id, what);
                var named = Text(term.Name, RuleValidationLimits.TermNameMaxLength, $"{what}'s name", required: true);

                if (!Defined(term.Kind, $"{what}'s kind"))
                {
                    continue;
                }

                _terms[term.Id] = term.Kind;

                if (named && !names.Add((term.Kind, ValidationTerm.Normalize(term.Name))))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} has the same name as another {ValidationTermEndpoints.Word(term.Kind)}.");
                }
            }
        }

        /// <summary>A reference to a term in the file, of exactly the kind named. Absent is allowed; a term of the other kind is not there.</summary>
        private void Term(Guid? termId, ValidationTermKind kind, string message)
        {
            if (termId is { } id)
            {
                Reference(_terms.TryGetValue(id, out var found) && found == kind, message);
            }
        }

        // ---------- Canon ----------

        private void CheckDismissedConflict(BackupDismissedConflict conflict)
        {
            if (conflict is null)
            {
                Missing("a dismissed Canon conflict");
                return;
            }

            Text(conflict.RuleCode, CanonIntegrityLimits.RuleCodeMaxLength, "A dismissed Canon conflict's rule", required: true);
            Defined(conflict.Severity, "A dismissed Canon conflict's severity");

            if (conflict.Fingerprint is null || !FingerprintPattern().IsMatch(conflict.Fingerprint))
            {
                Add(BackupIssueCodes.InvalidValue, "A dismissed Canon conflict does not carry a fingerprint LorEvolve wrote.");
            }
        }

        /// <summary>
        /// One dismissed World Logic finding (version 46). Its rule and its project have to be ones this file
        /// holds, because the restore re-applies the dismissal to the finding that rule produces in that scope; a
        /// dismissal naming a rule the file does not carry could never be matched to anything.
        ///
        /// The evidence ids are not resolved: they are the evaluator's own text, which is a row id in production
        /// and a fixture's label in a test, and a restore translates the ones it knows and leaves the rest.
        /// </summary>
        private void CheckDismissedFinding(BackupDismissedFinding finding)
        {
            if (finding is null)
            {
                Missing("a dismissed World Logic finding");
                return;
            }

            const string what = "A dismissed World Logic finding";

            Defined(finding.Outcome, $"{what}'s outcome");
            Reference(_systemRules.Contains(finding.RuleId), $"{what} names a rule the backup does not hold.");

            if (finding.ProjectId is { } projectId)
            {
                Reference(_projects.Contains(projectId), $"{what} is in a project the backup does not hold.");
            }

            Text(finding.ErrorCode, WorldLogicFindingLimits.ErrorCodeMaxLength, $"{what}'s error code");
            Text(finding.Rationale, WorldLogicFindingLimits.RationaleMaxLength, $"{what}'s rationale", required: true);

            if (finding.RuleVersion < 1)
            {
                Add(BackupIssueCodes.InvalidValue, $"{what} is at a rule version below 1.");
            }

            CheckFindingEvidence(finding.Evidence, what);
        }

        /// <summary>
        /// A dismissed machine finding (version 59, #360): a System this file holds, a defined check and outcome, a
        /// state only on <c>no_transition_holds</c>, a value only on <c>undeclared_state</c>, and evidence within bounds.
        /// Its subject may name an entry the file does not hold; the restore then leaves the dismissal out.
        /// </summary>
        private void CheckDismissedMachineFinding(BackupDismissedMachineFinding finding)
        {
            if (finding is null)
            {
                Missing("a dismissed machine finding");
                return;
            }

            const string what = "A dismissed machine finding";

            Defined(finding.Outcome, $"{what}'s outcome");
            Defined(finding.Check, $"{what}'s check");
            Reference(_loreSystems.Contains(finding.SystemId), $"{what} names a System the backup does not hold.");

            if (finding.ProjectId is { } projectId)
            {
                Reference(_projects.Contains(projectId), $"{what} is in a project the backup does not hold.");
            }

            if ((finding.StateId is null) != (finding.Check == MachineCheck.UndeclaredState)
                || (finding.Value is not null && finding.Check != MachineCheck.UndeclaredState))
            {
                Add(BackupIssueCodes.InvalidValue, $"{what} names a state or a value its check does not have.");
            }

            Text(finding.Value, WorldLogicFindingLimits.MachineValueMaxLength, $"{what}'s value");
            Text(finding.ErrorCode, WorldLogicFindingLimits.ErrorCodeMaxLength, $"{what}'s error code");
            Text(finding.Rationale, WorldLogicFindingLimits.RationaleMaxLength, $"{what}'s rationale", required: true);

            if (finding.SystemVersion < 1)
            {
                Add(BackupIssueCodes.InvalidValue, $"{what} is at a System version below 1.");
            }

            CheckFindingEvidence(finding.Evidence, what);
        }

        /// <summary>The evidence a dismissed finding of either kind carries, each piece within its column.</summary>
        private void CheckFindingEvidence(IReadOnlyList<BackupFindingEvidence>? evidence, string what)
        {
            if (evidence is null)
            {
                Missing($"the evidence of {what.ToLowerInvariant()}");
                return;
            }

            foreach (var item in evidence)
            {
                if (item is null)
                {
                    Missing($"one piece of evidence of {what.ToLowerInvariant()}");
                    continue;
                }

                Text(item.Source, WorldLogicFindingLimits.SourceMaxLength, $"{what}'s evidence source", required: true);
                Text(item.Id, WorldLogicFindingLimits.SourceRowIdMaxLength, $"{what}'s evidence id", required: true);
                Text(item.Role, WorldLogicFindingLimits.RoleMaxLength, $"{what}'s evidence role", required: true);
            }
        }

        // ---------- Maps ----------
    }
}
