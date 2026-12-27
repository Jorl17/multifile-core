using System;
using System.Runtime.InteropServices;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Multifile;

namespace NzbDrone.Mono.Multifile
{
    public class UnixExclusiveRename : IExclusiveRename
    {
        private const int CurrentFolder = -100;
        private const uint LinuxNoReplace = 1;
        private const uint MacExclusive = 4;

        // These error numbers are the same on Linux and macOS.
        private const int Exists = 17;
        private const int OtherDisk = 18;

        public bool? TryRename(string source, string destination)
        {
            if (Rename(source, destination) is not { } answer)
            {
                return null;
            }

            if (answer.Result == 0)
            {
                return true;
            }

            return answer.Error switch
            {
                Exists => throw new DestinationAlreadyExistsException($"'{destination}' already exists"),
                OtherDisk => false,
                _ => null
            };
        }

        /// <summary>Return the result of the system call and its error number, or null when we do not have a call for this system.</summary>
        protected virtual (long Result, int Error)? Rename(string source, string destination)
        {
            if (OperatingSystem.IsMacOS())
            {
                return (renamex_np(source, destination, MacExclusive), Marshal.GetLastWin32Error());
            }

            if (OperatingSystem.IsLinux() && GetLinuxCallNumber() is { } number)
            {
                return (syscall(number, CurrentFolder, source, CurrentFolder, destination, LinuxNoReplace), Marshal.GetLastWin32Error());
            }

            return null;
        }

        /// <summary>Return the number of renameat2. In some versions of musl, there is no function for this call.</summary>
        private static int? GetLinuxCallNumber()
        {
            return RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => 316,
                Architecture.Arm64 => 276,
                Architecture.Arm => 382,
                _ => null
            };
        }

        [DllImport("libc", SetLastError = true)]
        private static extern nint syscall(nint number, nint sourceFolder, string source, nint destinationFolder, string destination, nuint flags);

        [DllImport("libc", SetLastError = true)]
        private static extern int renamex_np(string source, string destination, uint flags);
    }
}
