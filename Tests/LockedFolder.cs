using System;
using System.IO;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>
    /// A folder that we cannot enter, or cannot change, until this object is disposed. The
    /// test is skipped for a user with access to every folder, such as root with all
    /// capabilities.
    /// </summary>
    public sealed class LockedFolder : IDisposable
    {
        private const uint NoAccess = 0;
        private const uint ReadAccess = 0x140;
        private const uint OwnerAccess = 0x1C0;

        private readonly string _path;

        public LockedFolder(string path, bool isReadable = false)
        {
            _path = path;
            SetAccess(isReadable ? ReadAccess : NoAccess);

            if (isReadable ? CanWrite() : CanRead())
            {
                Dispose();
                Assert.Ignore("This user has access to every folder");
            }
        }

        public void Dispose()
        {
            SetAccess(OwnerAccess);
        }

        private bool CanRead()
        {
            try
            {
                return Directory.GetFileSystemEntries(_path).Length >= 0;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        private bool CanWrite()
        {
            var file = Path.Combine(_path, Path.GetRandomFileName());

            try
            {
                File.WriteAllText(file, string.Empty);
                File.Delete(file);
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        private void SetAccess(uint mode)
        {
            if (chmod(_path, mode) != 0)
            {
                throw new IOException($"Unable to change the permissions of '{_path}'");
            }
        }

        [DllImport("libc")]
        private static extern int chmod(string path, uint mode);
    }
}
