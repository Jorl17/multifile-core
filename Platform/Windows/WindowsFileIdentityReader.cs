using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NzbDrone.Common.Multifile;

namespace NzbDrone.Windows.Multifile
{
    public class WindowsFileIdentityReader : IFileIdentityReader
    {
        private const uint ShareAll = 7;
        private const uint OpenExisting = 3;

        // Without this flag, a folder cannot be opened.
        private const uint BackupSemantics = 0x02000000;

        public FileIdentity Read(string path)
        {
            using var handle = CreateFileW(path, 0, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);

            if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var information))
            {
                return null;
            }

            return new FileIdentity(
                information.VolumeSerialNumber,
                Combine(information.FileIndexHigh, information.FileIndexLow),
                (long)Combine(information.FileSizeHigh, information.FileSizeLow),
                DateTime.FromFileTimeUtc((long)Combine(information.LastWriteTimeHigh, information.LastWriteTimeLow)));
        }

        private static ulong Combine(uint high, uint low)
        {
            return ((ulong)high << 32) | low;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation information);

        [StructLayout(LayoutKind.Sequential)]
        private struct FileInformation
        {
            public uint Attributes;
            public uint CreationTimeLow;
            public uint CreationTimeHigh;
            public uint LastAccessTimeLow;
            public uint LastAccessTimeHigh;
            public uint LastWriteTimeLow;
            public uint LastWriteTimeHigh;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }
    }
}
