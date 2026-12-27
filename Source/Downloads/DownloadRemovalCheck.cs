using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Multifile;
using NzbDrone.Core.Download;
using NzbDrone.Core.History;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Multifile.Files;

namespace NzbDrone.Core.Multifile.Downloads
{
    public interface IDownloadRemovalCheck
    {
        /// <summary>
        /// Return whether every video of a finished download is safe in the library, so
        /// the download can be removed together with its files. Return false when
        /// something is unknown.
        /// </summary>
        bool CanRemove(DownloadClientItem item, IDownloadClient client);

        bool CanRemove(DownloadClientItem item, DownloadDetails details);
        DownloadDetails GetDetails(DownloadClientItem item, IDownloadClient client);

        /// <summary>Return the import records after the last grab, or an empty list when the download failed after them.</summary>
        List<OwnerHistory> GetImports(DownloadClientItem item);
    }

    public class DownloadRemovalCheck : IDownloadRemovalCheck
    {
        // The keys of the history data are in camel case after we read them from the database.
        private const string DroppedPathKey = "droppedPath";
        private const string ImportedPathKey = "importedPath";
        private const string SizeKey = "size";

        private static readonly HashSet<string> OtherArchiveExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".001", ".tar", ".xz" };

        private readonly IHistoryRepository _historyRepository;
        private readonly IDownloadOwners _owners;
        private readonly IVersionFiles _versionFiles;
        private readonly IFileIdentities _identities;
        private readonly IDiskProvider _diskProvider;
        private readonly Logger _logger;

        public DownloadRemovalCheck(IHistoryRepository historyRepository,
                                    IDownloadOwners owners,
                                    IVersionFiles versionFiles,
                                    IFileIdentities identities,
                                    IDiskProvider diskProvider,
                                    Logger logger)
        {
            _historyRepository = historyRepository;
            _owners = owners;
            _versionFiles = versionFiles;
            _identities = identities;
            _diskProvider = diskProvider;
            _logger = logger;
        }

        public bool CanRemove(DownloadClientItem item, IDownloadClient client)
        {
            try
            {
                return CanRemove(item, GetDetails(item, client));
            }
            catch (Exception e)
            {
                _logger.Error(e, "Not removing the download '{0}', because we could not check it", item.Title);
                return false;
            }
        }

        public bool CanRemove(DownloadClientItem item, DownloadDetails details)
        {
            var reason = GetReasonToKeep(item, details);

            if (reason != null)
            {
                _logger.Info("Not removing the download '{0}': {1}", item.Title, reason);
            }

            return reason == null;
        }

        public DownloadDetails GetDetails(DownloadClientItem item, IDownloadClient client)
        {
            if (client is IReportDownloadDetails reporter)
            {
                return reporter.GetDetails(item);
            }

            return new DownloadDetails
            {
                Files = GetLocalFiles(item),
                Ratio = item.SeedRatio,
                SharesFiles = client.GetItems().Any(i => i.DownloadId != item.DownloadId && !i.OutputPath.IsEmpty && i.OutputPath.Equals(item.OutputPath, true))
            };
        }

        public List<OwnerHistory> GetImports(DownloadClientItem item)
        {
            if (item.DownloadId.IsNullOrWhiteSpace())
            {
                return new List<OwnerHistory>();
            }

            return _historyRepository.FindByDownloadId(item.DownloadId)
                .Where(h => h.EventType is OwnerHistoryEventType.Grabbed or OwnerHistoryEventType.DownloadFolderImported or OwnerHistoryEventType.DownloadFailed or OwnerHistoryEventType.DownloadIgnored)
                .OrderByDescending(h => h.Date)
                .TakeWhile(h => h.EventType == OwnerHistoryEventType.DownloadFolderImported)
                .ToList();
        }

        private string GetReasonToKeep(DownloadClientItem item, DownloadDetails details)
        {
            var imports = GetImports(item);

            if (imports.Count == 0)
            {
                return "the last thing in its history is not an import";
            }

            if (item.OutputPath.IsEmpty)
            {
                return "its folder is unknown";
            }

            if (details.SharesFiles != false)
            {
                return "another download may use the same files";
            }

            if (details.Files == null)
            {
                return "its list of files is unknown";
            }

            if (details.Files.Any(IsArchive))
            {
                return "it contains an archive";
            }

            foreach (var video in details.Files.Where(f => MediaFileExtensions.Extensions.Contains(Path.GetExtension(f))))
            {
                var import = imports.FirstOrDefault(h => IsSamePath(h.Data.GetValueOrDefault(DroppedPathKey), video));

                if (import == null && !IsSample(imports.First(), video))
                {
                    return $"'{video}' was not imported";
                }
            }

            var missing = imports.DistinctBy(h => h.Data.GetValueOrDefault(DroppedPathKey)).FirstOrDefault(h => !IsInLibrary(h, item.OutputPath.FullPath, details.Files));

            return missing == null ? null : $"the imported file of '{missing.SourceTitle}' is not in the library";
        }

        /// <summary>
        /// Return the files in the local folder of the download. Return an empty list
        /// when the import moved them away, and null when the folder is missing for
        /// another reason, such as a wrong path mapping.
        /// </summary>
        private List<string> GetLocalFiles(DownloadClientItem item)
        {
            if (item.OutputPath.IsEmpty)
            {
                return null;
            }

            var path = item.OutputPath.FullPath;

            if (_diskProvider.FolderExists(path))
            {
                return ReadFiles(path);
            }

            if (_diskProvider.FileExists(path))
            {
                return new List<string> { path };
            }

            var wasImported = GetImports(item).Select(h => h.Data.GetValueOrDefault(DroppedPathKey))
                .Any(p => p.IsNotNullOrWhiteSpace() && (path.PathEquals(p) || path.IsParentPath(p)));

            return wasImported && DiskPaths.GetState(path) == PathState.Gone ? new List<string>() : null;
        }

        private List<string> ReadFiles(string folder)
        {
            try
            {
                return DiskPaths.GetFiles(folder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _logger.Warn(e, "Unable to read every file in '{0}'", folder);
                return null;
            }
        }

        private bool IsInLibrary(OwnerHistory import, string downloadPath, List<string> downloadFiles)
        {
            var importedPath = import.Data.GetValueOrDefault(ImportedPathKey);

            if (importedPath.IsNullOrWhiteSpace() || !long.TryParse(import.Data.GetValueOrDefault(SizeKey), out var size))
            {
                return false;
            }

            return GetLibraryPaths(import, importedPath, size).Any(path => IsOutside(downloadPath, path) && downloadFiles.All(file => IsOtherEntry(file, path)));
        }

        /// <summary>Return the files that can be the imported one. After a rename, we recognise it by its size.</summary>
        private IEnumerable<string> GetLibraryPaths(OwnerHistory import, string importedPath, long size)
        {
            return _owners.GetPaths(import, size)
                .OrderByDescending(path => path.PathEquals(importedPath))
                .Where(path => _versionFiles.HasSize(path, size));
        }

        private bool IsOtherEntry(string downloadFile, string libraryPath)
        {
            return DiskPaths.GetState(downloadFile) == PathState.Gone || _identities.IsSameEntry(downloadFile, libraryPath) == false;
        }

        /// <summary>
        /// Return whether a delete of the download leaves the file in the library. A
        /// download folder that does not exist any more cannot contain it.
        /// </summary>
        private bool IsOutside(string downloadPath, string libraryPath)
        {
            var realDownloadPath = LinkResolver.Resolve(downloadPath);
            var realLibraryPath = LinkResolver.Resolve(libraryPath);

            return realDownloadPath != null &&
                   realLibraryPath != null &&
                   !realDownloadPath.PathEquals(realLibraryPath) &&
                   !realDownloadPath.IsParentPath(realLibraryPath) &&
                   (DiskPaths.GetState(downloadPath) == PathState.Gone || _identities.IsInside(downloadPath, libraryPath) == false);
        }

        private static bool IsSamePath(string droppedPath, string path)
        {
            return droppedPath.IsNotNullOrWhiteSpace() && droppedPath.PathEquals(path);
        }

        private static bool IsArchive(string path)
        {
            var extension = Path.GetExtension(path);

            return FileExtensions.ArchiveExtensions.Contains(extension) ||
                   OtherArchiveExtensions.Contains(extension) ||
                   (extension.Length == 4 && extension.StartsWith(".r", StringComparison.OrdinalIgnoreCase) && extension.Skip(2).All(char.IsDigit));
        }

        private bool IsSample(OwnerHistory import, string path)
        {
            return _diskProvider.FileExists(path) && _owners.IsSample(import, path);
        }
    }
}
