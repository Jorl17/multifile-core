using System.IO;
using NzbDrone.Common.Disk;

namespace NzbDrone.Core.Multifile.Files
{
    public static class RelativePaths
    {
        /// <summary>Compare two relative paths by the rules of the current platform.</summary>
        public static bool AreSame(string first, string second)
        {
            return string.Equals(first.Normalize(), second.Normalize(), DiskProviderBase.PathStringComparison);
        }

        public static string WithoutExtension(string path)
        {
            return Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, Path.GetFileNameWithoutExtension(path));
        }
    }
}
