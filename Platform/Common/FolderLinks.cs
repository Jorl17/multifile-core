using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NzbDrone.Common.Multifile
{
    /// <summary>A link to a folder leads to files that belong to another folder.</summary>
    public static class FolderLinks
    {
        public static bool IsLink(string path)
        {
            return new FileInfo(path).LinkTarget != null;
        }

        /// <summary>Leave out the links and everything behind a link to a folder.</summary>
        public static IEnumerable<string> WithoutLinks(string root, IEnumerable<string> paths)
        {
            return paths.Where(path => !IsLink(path) && !IsBehindLink(root, path));
        }

        /// <summary>Return whether a folder between the root and the file is a link.</summary>
        public static bool IsBehindLink(string root, string path)
        {
            for (var folder = Path.GetDirectoryName(path); folder != null && folder.Length > root.TrimEnd(Path.DirectorySeparatorChar).Length; folder = Path.GetDirectoryName(folder))
            {
                if (IsLink(folder))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
