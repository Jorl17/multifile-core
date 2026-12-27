using System;

namespace NzbDrone.Core.Multifile.Downloads
{
    /// <summary>
    /// When we remove finished downloads from the download client. A download is due
    /// when one of the limits is reached. Null means no limit.
    /// </summary>
    public class RemovalRule
    {
        public bool IsOn { get; set; }

        /// <summary>Days after the later of the completion and the last import. With 0, a download is due right after the import.</summary>
        public int? Days { get; set; }

        public double? Ratio { get; set; }

        public bool IsDue(DateTime? completedAt, DateTime importedAt, double? ratio, DateTime now)
        {
            if (Ratio != null && ratio >= Ratio)
            {
                return true;
            }

            if (Days == null || completedAt == null)
            {
                return false;
            }

            var start = completedAt.Value > importedAt ? completedAt.Value : importedAt;

            return now >= start.AddDays(Days.Value);
        }
    }
}
