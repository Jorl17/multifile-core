using System;

namespace NzbDrone.Common.Multifile
{
    /// <summary>
    /// Device and number are the same for every path that leads to a file, also
    /// over two mounts of one folder. Size and date tell whether it has changed.
    /// </summary>
    public record FileIdentity
    {
        public FileIdentity(ulong device, ulong number, long size, DateTime modified)
        {
            Device = device;
            Number = number;
            Size = size;
            Modified = modified;
        }

        public ulong Device { get; }
        public ulong Number { get; }
        public long Size { get; }
        public DateTime Modified { get; }

        public bool IsSameFile(FileIdentity other)
        {
            return other != null && Device == other.Device && Number == other.Number;
        }
    }

    public interface IFileIdentityReader
    {
        /// <summary>
        /// Return the identity of a file or folder, or null when we cannot read it.
        /// For a link, this is the identity of its target.
        /// </summary>
        FileIdentity Read(string path);
    }
}
