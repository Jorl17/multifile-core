using System;
using System.IO;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Multifile;

namespace NzbDrone.Core.Multifile.Files
{
    /// <summary>
    /// Finds out whether two paths lead to the same place, for example through a link
    /// or through two mounts of one folder. An answer of null means that we cannot
    /// read the identity. Do not delete anything then.
    /// </summary>
    public interface IFileIdentities
    {
        /// <summary>
        /// Return whether a delete of one path also removes the other one. Two hard links
        /// of a file are different entries.
        /// </summary>
        bool? IsSameEntry(string first, string second);

        /// <summary>Return whether the path is the folder itself or something in it.</summary>
        bool? IsInside(string folder, string path);

        /// <summary>
        /// Return the path that a file has below the folder. When the file is not in the
        /// folder, return the path unchanged.
        /// </summary>
        string GetPathBelow(string folder, string path);
    }

    public class FileIdentities : IFileIdentities
    {
        private readonly IFileIdentityReader _reader;

        public FileIdentities(IFileIdentityReader reader)
        {
            _reader = reader;
        }

        public bool? IsSameEntry(string first, string second)
        {
            if (first.PathEquals(second))
            {
                return true;
            }

            if (!string.Equals(Path.GetFileName(first), Path.GetFileName(second), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return AreSame(first, second) switch
            {
                true => AreSame(Path.GetDirectoryName(first), Path.GetDirectoryName(second)),
                var isSame => isSame
            };
        }

        public bool? IsInside(string folder, string path)
        {
            if (folder.PathEquals(path) || folder.IsParentPath(path))
            {
                return true;
            }

            var folderIdentity = _reader.Read(folder);

            if (folderIdentity == null || _reader.Read(path) == null)
            {
                return null;
            }

            for (var parent = path; parent != null; parent = Path.GetDirectoryName(parent))
            {
                var identity = _reader.Read(parent);

                if (identity == null)
                {
                    return null;
                }

                if (identity.IsSameFile(folderIdentity))
                {
                    return true;
                }
            }

            return false;
        }

        public string GetPathBelow(string folder, string path)
        {
            if (folder.IsParentPath(path))
            {
                return path;
            }

            var folderIdentity = _reader.Read(folder);

            if (folderIdentity == null)
            {
                return path;
            }

            for (var parent = Path.GetDirectoryName(path); parent != null; parent = Path.GetDirectoryName(parent))
            {
                if (folderIdentity.IsSameFile(_reader.Read(parent)))
                {
                    return Path.Combine(folder, Path.GetRelativePath(parent, path));
                }
            }

            return path;
        }

        private bool? AreSame(string first, string second)
        {
            var firstIdentity = _reader.Read(first);
            var secondIdentity = _reader.Read(second);

            return firstIdentity == null || secondIdentity == null ? null : firstIdentity.IsSameFile(secondIdentity);
        }
    }
}
