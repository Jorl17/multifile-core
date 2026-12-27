using System;
using Mono.Unix.Native;
using NzbDrone.Common.Multifile;

namespace NzbDrone.Mono.Multifile
{
    public class UnixFileIdentityReader : IFileIdentityReader
    {
        private const int NanosecondsPerTick = 100;

        public FileIdentity Read(string path)
        {
            if (Syscall.stat(path, out var status) != 0)
            {
                return null;
            }

            var modified = DateTime.UnixEpoch.AddSeconds(status.st_mtime).AddTicks(status.st_mtime_nsec / NanosecondsPerTick);

            return new FileIdentity(status.st_dev, status.st_ino, status.st_size, modified);
        }
    }
}
