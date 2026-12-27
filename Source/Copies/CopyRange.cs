namespace NzbDrone.Core.Multifile.Copies
{
    /// <summary>The picture sizes of one copy, from its start up to the start of the next higher copy.</summary>
    public class CopyRange
    {
        public CopyRange(CopyStart start, CopyStart? upTo)
        {
            Start = start;
            UpTo = upTo;
        }

        public CopyStart Start { get; }

        /// <summary>The first size that is not in the range, or null when the range has no end.</summary>
        public CopyStart? UpTo { get; }

        public bool Contains(CopyStart size)
        {
            return size >= Start && !IsBelow(size);
        }

        /// <summary>Return whether the whole range is below the size.</summary>
        public bool IsBelow(CopyStart size)
        {
            return UpTo != null && size >= UpTo;
        }

        public bool IsInside(CopyRange other)
        {
            return Start >= other.Start && (other.UpTo == null || (UpTo != null && UpTo <= other.UpTo));
        }
    }
}
