using System.IO;

namespace NzbDrone.Core.Multifile.Files
{
    public static class LinkResolver
    {
        private const int MaximumLinks = 40;

        /// <summary>
        /// Return the path with every symbolic link in it replaced by its target, or
        /// null when the links form a circle.
        /// </summary>
        public static string Resolve(string path)
        {
            var links = 0;

            return Resolve(Path.GetFullPath(path), ref links);
        }

        private static string Resolve(string path, ref int links)
        {
            var parent = Path.GetDirectoryName(path);

            if (parent == null)
            {
                return path;
            }

            var realParent = Resolve(parent, ref links);

            if (realParent == null)
            {
                return null;
            }

            var realPath = Path.Combine(realParent, Path.GetFileName(path));
            var target = new FileInfo(realPath).LinkTarget;

            if (target == null)
            {
                return realPath;
            }

            links++;

            return links > MaximumLinks ? null : Resolve(Path.GetFullPath(target, realParent), ref links);
        }
    }
}
