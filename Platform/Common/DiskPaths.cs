using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NzbDrone.Common.Multifile
{
    public enum PathState
    {
        Unreadable = 0,
        Exists = 1,
        Gone = 2
    }

    /// <summary>
    /// Reads paths without mistaking a permission or network error for a missing file,
    /// as File.Exists and Directory.Exists do.
    /// </summary>
    public static class DiskPaths
    {
        /// <summary>
        /// A path is gone only when we can list the nearest folder above it and the next
        /// part of the path is not there. An empty folder can belong to a disk that is not
        /// mounted, so the path is unreadable then.
        /// </summary>
        public static PathState GetState(string path)
        {
            var current = Path.GetFullPath(path);

            if (Exists(current))
            {
                return PathState.Exists;
            }

            for (var parent = Path.GetDirectoryName(current); parent != null; parent = Path.GetDirectoryName(parent))
            {
                if (Directory.Exists(parent))
                {
                    return IsMissingIn(parent, Path.GetFileName(current)) ? PathState.Gone : PathState.Unreadable;
                }

                current = parent;
            }

            return PathState.Unreadable;
        }

        /// <summary>Return every file below a folder, without entering links. Throw when a part of it cannot be read.</summary>
        public static List<string> GetFiles(string folder)
        {
            return Directory.GetFiles(folder)
                .Concat(Directory.GetDirectories(folder).Where(path => !FolderLinks.IsLink(path)).SelectMany(GetFiles))
                .ToList();
        }

        private static bool Exists(string path)
        {
            return File.Exists(path) || Directory.Exists(path) || FolderLinks.IsLink(path);
        }

        private static bool IsMissingIn(string folder, string name)
        {
            try
            {
                var names = Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).ToList();

                return names.Count > 0 && !names.Any(n => string.Equals(n.Normalize(), name.Normalize(), StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
