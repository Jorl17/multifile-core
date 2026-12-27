using System.Collections.Generic;
using System.Linq;

namespace NzbDrone.Core.Multifile.Decisions
{
    /// <summary>
    /// Decide whether a new file is added, replaces existing files or is refused.
    /// The decision is all or nothing for the complete set of items in the file.
    /// </summary>
    public static class ReplacementPolicy
    {
        public static ReplacementDecision Decide(ReplacementRequest request, IVersionComparer comparer)
        {
            var existing = request.Existing.Where(e => e.Items.Overlaps(request.Items)).ToList();

            if (request.Source == VersionSource.AlreadyInFolder)
            {
                return ReplacementDecision.Add(OutcomeWithoutReplacement(existing), false);
            }

            if (request.Source == VersionSource.Automatic && request.HasVanishedFile)
            {
                return ReplacementDecision.Refuse(RefusalReason.VanishedFile, "A file of this item disappeared from the disk. Pick a release or restore the file first");
            }

            if (request.Source == VersionSource.Automatic && request.HasUnknownVideo)
            {
                return ReplacementDecision.Refuse(RefusalReason.UnknownVideo, "The folder contains a video that is not in the library yet. Scan the folder or pick a release");
            }

            if (request.CopyId == null && request.Source != VersionSource.ManualImport)
            {
                return ReplacementDecision.Refuse(RefusalReason.UnknownCopy, "The picture size is unknown, so the file cannot be compared with the existing files");
            }

            if (existing.Count == 0)
            {
                return ReplacementDecision.Add(ReplacementOutcome.Main, request.CopyId != null);
            }

            var candidates = existing
                .Where(e => e.IsReplaceable && !e.IsFromSameCommand && request.CopyId != null && e.CopyId == request.CopyId)
                .ToList();

            return request.Source == VersionSource.Automatic
                ? DecideAutomatic(request, existing, candidates, comparer)
                : DecidePicked(request, existing, candidates, comparer);
        }

        private static ReplacementDecision DecideAutomatic(ReplacementRequest request, List<ExistingVersion> existing, List<ExistingVersion> candidates, IVersionComparer comparer)
        {
            var filledItems = existing.SelectMany(e => e.Items).Where(request.Items.Contains).ToHashSet();
            var candidateItems = candidates.SelectMany(c => c.Items).ToHashSet();

            if (!filledItems.IsSubsetOf(candidateItems))
            {
                return ReplacementDecision.Refuse(RefusalReason.ItemHasFile, "There is already a file, and no replaceable file in the same copy");
            }

            if (HasSeveralPerItem(candidates))
            {
                return ReplacementDecision.Refuse(RefusalReason.SeveralReplaceableFiles, "There is more than one replaceable file in the same copy");
            }

            if (!candidates.All(c => c.Items.IsSubsetOf(request.Items)))
            {
                return ReplacementDecision.Refuse(RefusalReason.PartialCoverage, "A replaceable file contains more episodes than the new file");
            }

            var outcome = OutcomeOfReplacement(request, existing, candidates);

            if (outcome == ReplacementOutcome.Refuse)
            {
                return ReplacementDecision.Refuse(RefusalReason.MainAndExtra, "The new file would replace main files and extra versions at the same time");
            }

            var rejection = candidates.Select(comparer.GetUpgradeRejection).FirstOrDefault(r => r != null);

            if (rejection != null)
            {
                return ReplacementDecision.Refuse(RefusalReason.NotAnUpgrade, rejection);
            }

            return ReplacementDecision.Replace(outcome, candidates);
        }

        private static ReplacementDecision DecidePicked(ReplacementRequest request, List<ExistingVersion> existing, List<ExistingVersion> candidates, IVersionComparer comparer)
        {
            var canReplace = candidates.Count > 0 &&
                             !HasSeveralPerItem(candidates) &&
                             candidates.All(c => c.Items.IsSubsetOf(request.Items));

            var outcome = canReplace ? OutcomeOfReplacement(request, existing, candidates) : ReplacementOutcome.Refuse;

            if (outcome == ReplacementOutcome.Refuse)
            {
                // A file imported by the same command also counts here, because an
                // item has at most one replaceable file in each copy.
                var copyIsTaken = existing.Any(e => (e.IsReplaceable || e.IsMarked) && (request.CopyId == null || e.CopyId == request.CopyId));

                return ReplacementDecision.Add(OutcomeWithoutReplacement(existing), request.CopyId != null && !copyIsTaken);
            }

            var lowerReason = candidates.Select(comparer.GetLowerReason).FirstOrDefault(r => r != null);

            if (lowerReason == null)
            {
                return ReplacementDecision.Replace(outcome, candidates);
            }

            if (request.Source == VersionSource.ManualImport)
            {
                return ReplacementDecision.Add(OutcomeWithoutReplacement(existing), false);
            }

            return ReplacementDecision.Refuse(RefusalReason.NotAnUpgrade, lowerReason);
        }

        /// <summary>
        /// Return Main when the candidates are all main files and no other main file
        /// has one of the items, Extra when they are all extra versions that together
        /// contain every item, and Refuse for anything else.
        /// </summary>
        private static ReplacementOutcome OutcomeOfReplacement(ReplacementRequest request, List<ExistingVersion> existing, List<ExistingVersion> candidates)
        {
            if (candidates.Count == 0)
            {
                return ReplacementOutcome.Refuse;
            }

            if (candidates.All(c => c.IsMain))
            {
                return existing.Except(candidates).Any(e => LeavesNoRoomForMain(request, candidates, e))
                    ? ReplacementOutcome.Refuse
                    : ReplacementOutcome.Main;
            }

            var coversEveryItem = request.Items.IsSubsetOf(candidates.SelectMany(c => c.Items));

            return candidates.All(c => !c.IsMain) && coversEveryItem ? ReplacementOutcome.Extra : ReplacementOutcome.Refuse;
        }

        private static bool LeavesNoRoomForMain(ReplacementRequest request, List<ExistingVersion> candidates, ExistingVersion other)
        {
            if (other.IsMain)
            {
                return true;
            }

            var itemsWithoutCandidate = request.Items.Except(candidates.SelectMany(c => c.Items));

            return other.Items.Overlaps(itemsWithoutCandidate);
        }

        private static ReplacementOutcome OutcomeWithoutReplacement(List<ExistingVersion> existing)
        {
            return existing.Any(e => e.IsMain) ? ReplacementOutcome.Extra : ReplacementOutcome.Main;
        }

        private static bool HasSeveralPerItem(List<ExistingVersion> candidates)
        {
            return candidates.SelectMany(c => c.Items).GroupBy(i => i).Any(g => g.Count() > 1);
        }
    }
}
