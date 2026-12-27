using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Download;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Multifile.Storage;

namespace NzbDrone.Core.Multifile.Downloads
{
    public interface IRemovalRuleService
    {
        /// <summary>Return the stored rule, or one that is turned off.</summary>
        RemovalRule Get();

        void Save(RemovalRule rule);
    }

    public class RemovalRuleService : IRemovalRuleService, IExecute<RemoveFinishedDownloadsCommand>
    {
        private const int DefaultDays = 7;

        private readonly IMultifileStateRepository _stateRepository;
        private readonly IProvideDownloadClient _downloadClientProvider;
        private readonly IDownloadRemovalCheck _removalCheck;
        private readonly Logger _logger;

        public RemovalRuleService(IMultifileStateRepository stateRepository,
                                  IProvideDownloadClient downloadClientProvider,
                                  IDownloadRemovalCheck removalCheck,
                                  Logger logger)
        {
            _stateRepository = stateRepository;
            _downloadClientProvider = downloadClientProvider;
            _removalCheck = removalCheck;
            _logger = logger;
        }

        public RemovalRule Get()
        {
            var value = _stateRepository.GetValue(MultifileStateKind.RemovalRule);

            return value.IsNullOrWhiteSpace() ? new RemovalRule { Days = DefaultDays } : Json.Deserialize<RemovalRule>(value);
        }

        public void Save(RemovalRule rule)
        {
            _stateRepository.SetValue(MultifileStateKind.RemovalRule, rule.ToJson());
        }

        public void Execute(RemoveFinishedDownloadsCommand message)
        {
            var rule = Get();

            if (!rule.IsOn)
            {
                return;
            }

            foreach (var client in _downloadClientProvider.GetDownloadClients(true))
            {
                try
                {
                    RemoveDueDownloads(client, rule);
                }
                catch (Exception e)
                {
                    _logger.Error(e, "Unable to check the finished downloads of {0}", client.Definition.Name);
                }
            }
        }

        private void RemoveDueDownloads(IDownloadClient client, RemovalRule rule)
        {
            var importedItems = client is IReportDownloadDetails reporter ? reporter.GetImportedItems() : new List<DownloadClientItem>();

            var finishedItems = client.GetItems().Concat(importedItems)
                .Where(i => i.Status == DownloadItemStatus.Completed)
                .DistinctBy(i => i.DownloadId)
                .ToList();

            foreach (var item in finishedItems)
            {
                var imports = _removalCheck.GetImports(item);

                if (imports.Count == 0)
                {
                    continue;
                }

                var details = _removalCheck.GetDetails(item, client);

                if (!rule.IsDue(details.CompletedAt, imports.Max(i => i.Date), details.Ratio, DateTime.UtcNow) || !_removalCheck.CanRemove(item, details))
                {
                    continue;
                }

                _logger.Info("Removing the finished download '{0}' from {1}", item.Title, client.Definition.Name);
                client.RemoveItem(item, true);
            }
        }
    }
}
