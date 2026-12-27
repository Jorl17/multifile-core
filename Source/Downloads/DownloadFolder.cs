using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NzbDrone.Common.Multifile;
using NzbDrone.Core.MediaFiles;

namespace NzbDrone.Core.Multifile.Downloads
{
    public static class DownloadFolder
    {
        private static readonly string[] SampleFolderNames = { "Sample", "Samples" };

        /// <summary>
        /// Return whether every video that is still in the folder is a sample: the import
        /// refused it only for that reason, or it is in a subfolder for samples. Any other
        /// video was not imported, so a person may still need it. The result is true for a
        /// folder that is gone, and false when we cannot read the folder or a part of it.
        /// </summary>
        public static bool HasOnlySamples(string folder, IEnumerable<string> refusedSamples)
        {
            switch (DiskPaths.GetState(folder))
            {
                case PathState.Gone:
                    return true;
                case PathState.Unreadable:
                    return false;
            }

            var samples = refusedSamples.Select(Path.GetFullPath).ToHashSet(StringComparer.Ordinal);

            try
            {
                return FindVideos(Path.GetFullPath(folder)).All(samples.Contains);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static IEnumerable<string> FindVideos(string folder)
        {
            return DiskPaths.GetFiles(folder)
                .Where(path => MediaFileExtensions.Extensions.Contains(Path.GetExtension(path)))
                .Where(path => !IsInSampleFolder(folder, path));
        }

        private static bool IsInSampleFolder(string folder, string path)
        {
            return Path.GetDirectoryName(Path.GetRelativePath(folder, path))
                .Split(Path.DirectorySeparatorChar)
                .Any(name => SampleFolderNames.Contains(name, StringComparer.OrdinalIgnoreCase));
        }
    }
}
