using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Multifile;

namespace NzbDrone.Core.Multifile.Files
{
    public class VersionFiles : IVersionFiles
    {
        private const string PartialSuffix = ".multifile-partial";
        private const int BufferSize = 1024 * 1024;
        private static readonly TimeSpan MaximumDateDifference = TimeSpan.FromHours(1);

        private readonly IDiskProvider _diskProvider;
        private readonly IDiskFlush _diskFlush;
        private readonly IFileIdentityReader _identityReader;
        private readonly IExclusiveRename _exclusiveRename;
        private readonly Logger _logger;

        public VersionFiles(IDiskProvider diskProvider, IDiskFlush diskFlush, IFileIdentityReader identityReader, IExclusiveRename exclusiveRename, Logger logger)
        {
            _diskProvider = diskProvider;
            _diskFlush = diskFlush;
            _identityReader = identityReader;
            _exclusiveRename = exclusiveRename;
            _logger = logger;
        }

        public bool EntryExists(string path)
        {
            // Without the LinkTarget check, a link with a missing target looks like a free path.
            return File.Exists(path) || Directory.Exists(path) || IsLink(path);
        }

        public List<string> ReadFiles(string folder)
        {
            return Directory.EnumerateFiles(folder, "*", new EnumerationOptions
            {
                AttributesToSkip = 0,
                RecurseSubdirectories = true,
                IgnoreInaccessible = false
            }).ToList();
        }

        public bool HasSize(string path, long size)
        {
            return File.Exists(path) && _diskProvider.GetFileSize(path) == size;
        }

        public bool HaveSameContent(string first, string second)
        {
            using var firstStream = new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, BufferSize);
            using var secondStream = new FileStream(second, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, BufferSize);

            if (firstStream.Length != secondStream.Length)
            {
                return false;
            }

            var firstBuffer = new byte[BufferSize];
            var secondBuffer = new byte[BufferSize];

            while (true)
            {
                var count = Fill(firstStream, firstBuffer);
                var secondCount = Fill(secondStream, secondBuffer);

                if (!firstBuffer.AsSpan(0, count).SequenceEqual(secondBuffer.AsSpan(0, secondCount)))
                {
                    return false;
                }

                if (count == 0)
                {
                    return true;
                }
            }
        }

        public bool FolderExists(string path)
        {
            return Directory.Exists(path);
        }

        public bool IsLink(string path)
        {
            return FolderLinks.IsLink(path);
        }

        public void LinkOrCopy(string source, string destination, bool allowLink)
        {
            EnsureFree(destination);

            if (!allowLink || !_diskProvider.TryCreateHardLink(source, destination))
            {
                CopyAndFlush(source, destination);
            }

            Flush(destination);
        }

        public void Rename(string source, string destination)
        {
            if (!TryRename(source, destination))
            {
                throw new IOException($"Unable to rename '{source}' to '{destination}'. Check the permissions and that both are on the same disk");
            }
        }

        public bool TryRename(string source, string destination)
        {
            EnsureFree(destination);

            if (!RenameOnDisk(source, destination))
            {
                return false;
            }

            Flush(destination);

            return true;
        }

        public void CreateLink(string path, string target, bool isFolder)
        {
            EnsureFree(path);

            if (isFolder)
            {
                Directory.CreateSymbolicLink(path, target);
            }
            else
            {
                File.CreateSymbolicLink(path, target);
            }

            Flush(path);
        }

        public void Move(string source, string destination)
        {
            if (!EntryExists(source))
            {
                throw new FileNotFoundException($"'{source}' does not exist", source);
            }

            EnsureFree(destination);

            Directory.CreateDirectory(Path.GetDirectoryName(destination));

            // Creating a hard link fails when the destination exists, so this is a
            // move that cannot overwrite a file that appears at the last moment.
            if (_diskProvider.TryCreateHardLink(source, destination))
            {
                Flush(destination);
                _diskProvider.DeleteFile(source);
                return;
            }

            if (TryRename(source, destination))
            {
                return;
            }

            _logger.Debug("Copying '{0}' to '{1}', because they are on different disks", source, destination);

            var partial = destination + PartialSuffix;

            File.Delete(partial);
            var identity = CopyAndFlush(source, partial);

            try
            {
                Rename(partial, destination);
            }
            catch (DestinationAlreadyExistsException)
            {
                File.Delete(partial);
                throw;
            }

            if (_identityReader.Read(source) != identity)
            {
                throw new IOException($"'{source}' changed after we copied it, so we do not delete it");
            }

            _diskProvider.DeleteFile(source);
        }

        public void Delete(string path)
        {
            // On Windows, a link to a folder is deleted as a folder.
            if (OperatingSystem.IsWindows() && IsLink(path) && Directory.Exists(path))
            {
                Directory.Delete(path);
                return;
            }

            _diskProvider.DeleteFile(path);
        }

        public DateTime GetDate(string path)
        {
            return _diskProvider.FileGetLastWrite(path);
        }

        public void RefreshDate(string path)
        {
            _diskProvider.FileSetLastWriteTime(path, DateTime.UtcNow);

            if ((DateTime.UtcNow - _diskProvider.FileGetLastWrite(path)).Duration() > MaximumDateDifference)
            {
                throw new IOException($"Unable to set the date of '{path}'");
            }
        }

        public string ReadText(string path)
        {
            return File.ReadAllText(path);
        }

        public void WriteText(string path, string contents)
        {
            CreateLastFolder(Path.GetDirectoryName(path));

            var partial = path + PartialSuffix;

            try
            {
                using (var stream = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream))
                {
                    writer.Write(contents);
                    writer.Flush();
                    stream.Flush(true);
                }

                File.Move(partial, path, true);
            }
            catch
            {
                File.Delete(partial);
                throw;
            }

            Flush(path);
        }

        /// <summary>
        /// Create a folder only when the folder above it exists. Otherwise we would
        /// create the folder of an owner on another disk when its own is not mounted.
        /// </summary>
        private static void CreateLastFolder(string path)
        {
            var parent = Path.GetDirectoryName(path);

            if (!Directory.Exists(parent))
            {
                throw new DirectoryNotFoundException($"The folder '{parent}' does not exist. Check that its disk is mounted");
            }

            Directory.CreateDirectory(path);
        }

        /// <summary>
        /// Flush a file, its folder and every parent folder. A parent folder can be
        /// new, and then its own entry is not on the disk yet.
        /// </summary>
        private void Flush(string filePath)
        {
            for (var path = filePath; path != null; path = Path.GetDirectoryName(path))
            {
                if (!_diskFlush.TryFlush(path))
                {
                    _logger.Debug("Unable to flush '{0}'", path);
                }
            }
        }

        /// <summary>Read until the buffer is full or the stream ends, and return the number of bytes.</summary>
        private static int Fill(Stream stream, byte[] buffer)
        {
            var total = 0;

            while (total < buffer.Length)
            {
                var count = stream.Read(buffer, total, buffer.Length - total);

                if (count == 0)
                {
                    break;
                }

                total += count;
            }

            return total;
        }

        private void EnsureFree(string destination)
        {
            if (EntryExists(destination))
            {
                throw new DestinationAlreadyExistsException($"'{destination}' already exists");
            }
        }

        /// <summary>Return false when the paths are on different disks. File.Move would make a copy then.</summary>
        private bool RenameOnDisk(string source, string destination)
        {
            if (_exclusiveRename.TryRename(source, destination) is { } isRenamed)
            {
                return isRenamed;
            }

            if (!OperatingSystem.IsWindows())
            {
                // This rename replaces an existing file, so we check again directly before it.
                EnsureFree(destination);

                return _diskProvider.TryRenameFile(source, destination);
            }

            if (!IsOnSameDisk(source, destination))
            {
                return false;
            }

            Directory.Move(source, destination);

            return true;
        }

        /// <summary>
        /// Return whether a rename is possible. On Windows, a network path without a drive
        /// letter has no mount, so we compare the mounts only for different folders.
        /// </summary>
        public bool IsOnSameDisk(string source, string destination)
        {
            if (Path.GetDirectoryName(source) == Path.GetDirectoryName(destination))
            {
                return true;
            }

            var sourceMount = _diskProvider.GetMount(source)?.RootDirectory;

            return sourceMount != null && sourceMount == _diskProvider.GetMount(destination)?.RootDirectory;
        }

        private void CopyDetails(string source, string destination, DateTime modified)
        {
            _diskProvider.CopyPermissions(source, destination);

            try
            {
                File.SetLastWriteTimeUtc(destination, modified);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _logger.Debug(e, "The disk of '{0}' does not allow us to set the date", destination);
            }
        }

        /// <summary>Copy a file and return the identity of the source.</summary>
        private FileIdentity CopyAndFlush(string source, string destination)
        {
            var identity = _identityReader.Read(source) ?? throw new IOException($"Unable to read the details of '{source}'");
            var created = false;

            try
            {
                using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, BufferSize))
                using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize))
                {
                    created = true;
                    input.CopyTo(output, BufferSize);
                    output.Flush(true);
                }

                CopyDetails(source, destination, identity.Modified);

                if (_identityReader.Read(source) != identity || !HasSize(destination, identity.Size))
                {
                    throw new IOException($"'{source}' changed while we copied it");
                }

                return identity;
            }
            catch
            {
                if (created)
                {
                    File.Delete(destination);
                }

                throw;
            }
        }
    }
}
