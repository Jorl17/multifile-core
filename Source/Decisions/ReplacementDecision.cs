using System.Collections.Generic;

namespace NzbDrone.Core.Multifile.Decisions
{
    public enum ReplacementOutcome
    {
        Refuse = 0,

        /// <summary>The new file becomes the main file in the official tables.</summary>
        Main = 1,

        /// <summary>The new file becomes an extra version in our table.</summary>
        Extra = 2
    }

    public enum RefusalReason
    {
        None = 0,
        VanishedFile,
        UnknownVideo,
        UnknownCopy,
        ItemHasFile,
        SeveralReplaceableFiles,
        PartialCoverage,
        MainAndExtra,
        NotAnUpgrade,
        NoRecycleBin,
        FirstScan
    }

    public class ReplacementDecision
    {
        public ReplacementOutcome Outcome { get; private init; }

        /// <summary>Whether a later import may replace the new file.</summary>
        public bool Replaceable { get; private init; }

        /// <summary>The files to move to the recycle bin before the new file gets its final name.</summary>
        public List<ExistingVersion> Replaces { get; private init; } = new List<ExistingVersion>();

        public RefusalReason Reason { get; private init; }
        public string Message { get; private init; }

        public bool IsRefused => Outcome == ReplacementOutcome.Refuse;

        public static ReplacementDecision Add(ReplacementOutcome outcome, bool replaceable)
        {
            return new ReplacementDecision { Outcome = outcome, Replaceable = replaceable };
        }

        public static ReplacementDecision Replace(ReplacementOutcome outcome, List<ExistingVersion> replaces)
        {
            return new ReplacementDecision { Outcome = outcome, Replaceable = true, Replaces = replaces };
        }

        public static ReplacementDecision Refuse(RefusalReason reason, string message)
        {
            return new ReplacementDecision { Outcome = ReplacementOutcome.Refuse, Reason = reason, Message = message };
        }
    }
}
