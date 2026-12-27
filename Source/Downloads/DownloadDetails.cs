using System;
using System.Collections.Generic;

namespace NzbDrone.Core.Multifile.Downloads
{
    /// <summary>
    /// What a download client reports about a finished download, in addition to the
    /// official DownloadClientItem. Null means unknown.
    /// </summary>
    public class DownloadDetails
    {
        /// <summary>The local paths of all files in the download.</summary>
        public List<string> Files { get; set; }

        public DateTime? CompletedAt { get; set; }
        public double? Ratio { get; set; }

        /// <summary>Whether another download in the client uses the same files.</summary>
        public bool? SharesFiles { get; set; }
    }
}
