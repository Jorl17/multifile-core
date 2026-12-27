using System.Collections.Generic;

namespace NzbDrone.Core.Multifile.Downloads
{
    /// <summary>What the download removal check reads about the owner of an imported file.</summary>
    public interface IDownloadOwners
    {
        /// <summary>Return the full paths of the owner's files with this size, or an empty list when the owner is gone.</summary>
        List<string> GetPaths(OwnerHistory import, long size);

        /// <summary>Return true only when the video is certainly a sample.</summary>
        bool IsSample(OwnerHistory import, string path);
    }
}
