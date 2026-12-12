using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Ideas;

namespace LorEvolve.Api.Features.Restore;

/// <summary>The idea part of a backup's content checks: ideas and idea boards.</summary>
internal static partial class BackupValidation
{
    private sealed partial class ContentChecks
    {
        private void CheckIdea(BackupIdea idea)
        {
            if (idea is null)
            {
                Missing("an idea");
                return;
            }

            var what = $"The idea {Quote(idea.Title)}";
            Register(idea.Id, what);
            _ideas.Add(idea.Id);
            Text(idea.Title, IdeaLimits.TitleMaxLength, $"{what}'s title", required: true);

            if (idea.Body is null)
            {
                Missing($"the body of {what.ToLowerInvariant()}");
            }
            else
            {
                Text(idea.Body, IdeaLimits.BodyMaxLength, $"{what}'s body");
            }

            if (idea.ProjectId is { } projectId)
            {
                Reference(_projects.Contains(projectId), $"{what} is in a project the backup does not hold.");
            }

            var references = new HashSet<(IdeaReferenceKind, Guid)>();

            foreach (var reference in Required(idea.References, $"{what}'s references"))
            {
                if (reference is null)
                {
                    Missing($"a reference of {what.ToLowerInvariant()}");
                    continue;
                }

                // The kind is read as written and never inferred: an id that is an entry is still refused as a scene.
                var resolves = reference.Kind switch
                {
                    IdeaReferenceKind.Entity => _entities.ContainsKey(reference.Id),
                    IdeaReferenceKind.Story => _stories.Contains(reference.Id),
                    IdeaReferenceKind.Scene => _sceneStory.ContainsKey(reference.Id),
                    IdeaReferenceKind.PlotArc => _arcs.Contains(reference.Id),
                    _ => false,
                };

                if (!Enum.IsDefined(reference.Kind))
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} has a reference of a kind LorEvolve does not know.");
                }
                else
                {
                    Reference(resolves, $"{what} refers to something the backup does not hold.");
                }

                if (!references.Add((reference.Kind, reference.Id)))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} lists the same reference twice.");
                }
            }
        }

        // ---------- World rules ----------

        /// <summary>
        /// Idea boards (ADR 0066, since version 36): each titled within bounds, its cards one thing each, in bounds and with
        /// ids unique on the board; an entry card naming an entry of this file, an idea card naming an idea of this file or
        /// carrying the title of one outside it; every line between two different cards of the same board, once per pair.
        /// </summary>
        private void CheckIdeaBoards(IReadOnlyList<BackupIdeaBoard> boards)
        {
            foreach (var board in boards)
            {
                if (board is null)
                {
                    Missing("an idea board");
                    continue;
                }

                var what = $"The idea board {Quote(board.Title)}";
                Register(board.Id, what);
                Text(board.Title, IdeaBoardLimits.TitleMaxLength, $"{what}'s title", required: true);

                var cards = Required(board.Cards, $"{what}'s cards");
                if (cards.Count > IdeaBoardLimits.MaxCards)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} has more cards than a board holds.");
                }

                var cardIds = new HashSet<Guid>();
                foreach (var card in cards)
                {
                    if (card is null)
                    {
                        Missing($"a card of {what}");
                        continue;
                    }

                    if (!cardIds.Add(card.Id))
                    {
                        Add(BackupIssueCodes.Duplicate, $"{what} has two cards with one id.");
                    }

                    CheckBoardCard(card, what);
                }

                var connections = Required(board.Connections, $"{what}'s lines");
                if (connections.Count > IdeaBoardLimits.MaxConnections)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} has more lines than a board holds.");
                }

                var lineIds = new HashSet<Guid>();
                var pairs = new HashSet<(Guid, Guid)>();
                foreach (var connection in connections)
                {
                    if (connection is null)
                    {
                        Missing($"a line of {what}");
                        continue;
                    }

                    if (!lineIds.Add(connection.Id))
                    {
                        Add(BackupIssueCodes.Duplicate, $"{what} has two lines with one id.");
                    }

                    Reference(
                        cardIds.Contains(connection.FromCardId)
                            && cardIds.Contains(connection.ToCardId)
                            && connection.FromCardId != connection.ToCardId,
                        $"{what} has a line that does not join two of its cards.");
                    Text(connection.Label, IdeaBoardLimits.LabelMaxLength, $"A line's label on {what}");

                    var pair = connection.FromCardId.CompareTo(connection.ToCardId) < 0
                        ? (connection.FromCardId, connection.ToCardId)
                        : (connection.ToCardId, connection.FromCardId);
                    if (!pairs.Add(pair))
                    {
                        Add(BackupIssueCodes.Duplicate, $"{what} joins two cards with more than one line.");
                    }
                }
            }
        }

        private void CheckBoardCard(BackupIdeaBoardCard card, string what)
        {
            var onePayload = card.Kind switch
            {
                IdeaBoardCardKind.Note => card.Text is not null && card.IdeaId is null && card.EntityId is null,
                IdeaBoardCardKind.Idea => card.IdeaId is not null && card.Text is null && card.EntityId is null,
                IdeaBoardCardKind.Entity => card.EntityId is not null && card.Text is null && card.IdeaId is null,
                _ => false,
            };

            if (!onePayload)
            {
                Add(BackupIssueCodes.InvalidValue, $"{what} has a card that is not one note, idea or entry.");
                return;
            }

            static bool Coordinate(double value) => double.IsFinite(value) && Math.Abs(value) <= IdeaBoardLimits.MaxCoordinate;
            static bool Size(double value) =>
                double.IsFinite(value) && value >= IdeaBoardLimits.MinCardSize && value <= IdeaBoardLimits.MaxCardSize;

            if (!Coordinate(card.X) || !Coordinate(card.Y) || !Size(card.Width) || !Size(card.Height))
            {
                Add(BackupIssueCodes.InvalidValue, $"{what} has a card placed or sized outside what a board allows.");
            }

            switch (card.Kind)
            {
                case IdeaBoardCardKind.Note:
                    Text(card.Text, IdeaBoardLimits.NoteMaxLength, $"A note on {what}");
                    break;
                case IdeaBoardCardKind.Entity:
                    Reference(_entities.ContainsKey(card.EntityId!.Value), $"{what} shows an entry the backup does not hold.");
                    break;
                case IdeaBoardCardKind.Idea when !_ideas.Contains(card.IdeaId!.Value):
                    Text(card.OutsideIdeaTitle, IdeaLimits.TitleMaxLength, $"The title of an idea outside the backup on {what}", required: true);
                    break;
            }
        }
    }
}
