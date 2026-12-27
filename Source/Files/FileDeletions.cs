using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Multifile;
using NzbDrone.Core.Configuration;

namespace NzbDrone.Core.Multifile.Files
{
    public interface IFileDeletions
    {
        /// <summary>
        /// Move a file that a person deletes to the recycle bin. Return false when no
        /// recycle bin is set. Throw when the recycle bin is not available or when the
        /// file has another size, and leave the file where it is.
        /// </summary>
        bool TryRecycle(string ownerFolder, string relativePath, long size);

        /// <summary>
        /// Give the backups in a list of files their names back, after a delete or a rename
        /// that did not finish. A backup that we cannot rename stays, with a warning.
        /// </summary>
        void RestoreNames(IEnumerable<string> files);
    }

    /// <summary>
    /// Deletes a file without taking one that another program puts at the same path in
    /// the meantime. We first give the file the name of a backup, so after a crash a
    /// scan gives it its name back.
    /// </summary>
    public class FileDeletions : IFileDeletions
    {
        private readonly IConfigService _configService;
        private readonly IRecycleBinPaths _recycleBinPaths;
        private readonly IVersionFiles _files;
        private readonly Logger _logger;

        public FileDeletions(IConfigService configService, IRecycleBinPaths recycleBinPaths, IVersionFiles files, Logger logger)
        {
            _configService = configService;
            _recycleBinPaths = recycleBinPaths;
            _files = files;
            _logger = logger;
        }

        public bool TryRecycle(string ownerFolder, string relativePath, long size)
        {
            if (_configService.RecycleBin.IsNullOrWhiteSpace())
            {
                return false;
            }

            var recycleBin = _recycleBinPaths.Find() ?? throw new MultifileConflictException("The recycle bin is not available. Check that its disk is mounted");
            var path = Path.Combine(ownerFolder, relativePath);
            var asidePath = path + BackupFiles.Suffix;
            var recyclePath = _recycleBinPaths.GetFreePath(recycleBin, ownerFolder, relativePath, Array.Empty<string>());

            _files.Rename(path, asidePath);

            try
            {
                if (!_files.HasSize(asidePath, size))
                {
                    throw new MultifileConflictException($"'{relativePath}' is not the same file any more. Reload the page");
                }

                // A cleanup of the recycle bin deletes files with an old date.
                _files.RefreshDate(asidePath);
                _files.Move(asidePath, recyclePath);
            }
            catch
            {
                RestoreName(asidePath);
                throw;
            }

            _logger.Debug("Moved '{0}' to the recycle bin: '{1}'", path, recyclePath);

            return true;
        }

        public void RestoreNames(IEnumerable<string> files)
        {
            foreach (var backupPath in files.Where(f => f.EndsWith(BackupFiles.Suffix, StringComparison.Ordinal)))
            {
                RestoreName(backupPath);
            }
        }

        private void RestoreName(string backupPath)
        {
            // Two links to one folder list the same file twice.
            if (!_files.EntryExists(backupPath))
            {
                return;
            }

            var path = backupPath.Substring(0, backupPath.Length - BackupFiles.Suffix.Length);

            try
            {
                _files.Rename(backupPath, path);
                _logger.Info("Gave '{0}' its name back", path);
            }
            catch (DestinationAlreadyExistsException)
            {
                _logger.Warn("'{0}' keeps this name, because there is another file at '{1}'", backupPath, path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _logger.Warn(e, "Unable to give '{0}' its name back", backupPath);
            }
        }
    }
}
