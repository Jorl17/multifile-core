using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Multifile.Downloads;

namespace NzbDrone.Core.Download.Clients.QBittorrent
{
    public partial class QBittorrent : IReportDownloadDetails
    {
        public DownloadDetails GetDetails(DownloadClientItem item)
        {
            var hash = item.DownloadId.ToLower();
            var torrents = Proxy.GetTorrents(SettingsForCategory(null));
            var torrent = torrents.SingleOrDefault(t => t.Hash.EqualsIgnoreCase(hash));

            if (torrent == null)
            {
                return new DownloadDetails();
            }

            var savePath = new OsPath(torrent.SavePath);

            return new DownloadDetails
            {
                Files = Proxy.GetTorrentFiles(hash, Settings)
                    .Select(f => _remotePathMappingService.RemapRemoteToLocal(Settings.Host, savePath + new OsPath(f.Name)).FullPath)
                    .ToList(),
                CompletedAt = GetCompletedAt(torrent),
                Ratio = torrent.Ratio,
                SharesFiles = SharesFiles(torrent, torrents)
            };
        }

        public List<DownloadClientItem> GetImportedItems()
        {
            var category = ImportedCategory;

            return category.IsNullOrWhiteSpace() || category == GrabCategory
                ? new List<DownloadClientItem>()
                : GetItems(SettingsForCategory(category)).ToList();
        }

        /// <summary>
        /// In qBittorrent, the completion time is -1, 0 or the highest 32-bit number
        /// for a torrent that was added with complete files.
        /// </summary>
        private static DateTime? GetCompletedAt(QBittorrentTorrent torrent)
        {
            if (torrent.CompletionOn <= 0 || torrent.CompletionOn >= uint.MaxValue)
            {
                return null;
            }

            var completedAt = DateTimeOffset.FromUnixTimeSeconds(torrent.CompletionOn).UtcDateTime;

            return completedAt > DateTime.UtcNow.AddDays(1) ? null : completedAt;
        }

        private static bool? SharesFiles(QBittorrentTorrent torrent, List<QBittorrentTorrent> torrents)
        {
            var others = torrents.Where(t => t.Hash != torrent.Hash).ToList();

            if (torrent.ContentPath.IsNullOrWhiteSpace() || others.Any(t => t.ContentPath.IsNullOrWhiteSpace()))
            {
                return null;
            }

            var path = new OsPath(torrent.ContentPath);

            return others.Select(t => new OsPath(t.ContentPath)).Any(other => other.Equals(path, true) || other.Contains(path) || path.Contains(other));
        }

        private QBittorrentSettings SettingsForCategory(string category)
        {
            var settings = Settings.JsonClone();

            SetCategory(settings, category);

            return settings;
        }
    }
}
