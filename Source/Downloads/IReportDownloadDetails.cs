using System.Collections.Generic;
using NzbDrone.Core.Download;

namespace NzbDrone.Core.Multifile.Downloads
{
    /// <summary>A download client that reports more than the official interface contains.</summary>
    public interface IReportDownloadDetails
    {
        DownloadDetails GetDetails(DownloadClientItem item);

        /// <summary>Return the downloads that moved to the category for imported downloads.</summary>
        List<DownloadClientItem> GetImportedItems();
    }
}
