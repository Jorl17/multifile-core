using System;
using System.Runtime.InteropServices;

namespace NzbDrone.Core.Multifile.Files
{
    /// <summary>
    /// Writes a file or the entries of a folder from the memory to the disk. Flushing
    /// a file does not include its name in the folder, so after a power loss a new
    /// file could be missing.
    /// </summary>
    public interface IDiskFlush
    {
        /// <summary>Return false when the file system does not support this.</summary>
        bool TryFlush(string path);
    }

    public class DiskFlush : IDiskFlush
    {
        private const int ReadOnly = 0;

        public bool TryFlush(string path)
        {
            if (OperatingSystem.IsWindows())
            {
                // On Windows, a folder cannot be flushed, and we flush files when we write them.
                return false;
            }

            if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS() && !OperatingSystem.IsFreeBSD())
            {
                throw new PlatformNotSupportedException();
            }

            var descriptor = Open(path, ReadOnly);

            if (descriptor < 0)
            {
                return false;
            }

            try
            {
                return Synchronize(descriptor) == 0;
            }
            finally
            {
                _ = Close(descriptor);
            }
        }

        [DllImport("libc", EntryPoint = "open", SetLastError = true)]
        private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

        [DllImport("libc", EntryPoint = "fsync", SetLastError = true)]
        private static extern int Synchronize(int descriptor);

        [DllImport("libc", EntryPoint = "close", SetLastError = true)]
        private static extern int Close(int descriptor);
    }
}
