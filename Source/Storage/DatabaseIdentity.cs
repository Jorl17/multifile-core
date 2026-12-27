using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Serializer;

namespace NzbDrone.Core.Multifile.Storage
{
    public interface IDatabaseIdentity
    {
        string CurrentId { get; }

        /// <summary>
        /// Return whether this database has the id or had it before. A restore or
        /// Replace makes the earlier ids unknown.
        /// </summary>
        bool IsKnown(string id);

        /// <summary>
        /// Write a new id to the database and to the marker file. We do this before
        /// a file loses its replaceable mark. If someone later restores an older
        /// database, the ids differ and every file in it becomes kept.
        /// </summary>
        void Renew();

        /// <summary>
        /// Renew, and forget the earlier ids. When we recover an import that started
        /// before, its file is kept.
        /// </summary>
        void Replace();
    }

    public class DatabaseIdentity : IDatabaseIdentity
    {
        private const int MaximumEarlierIds = 200;

        private readonly IMultifileStateRepository _stateRepository;
        private readonly MarkerFile _markerFile;
        private readonly object _lock = new object();

        public DatabaseIdentity(IMultifileStateRepository stateRepository, MarkerFile markerFile)
        {
            _stateRepository = stateRepository;
            _markerFile = markerFile;
        }

        public string CurrentId => _stateRepository.GetValue(MultifileStateKind.DatabaseId);

        public bool IsKnown(string id)
        {
            return id != null && (id == CurrentId || GetEarlierIds().Contains(id));
        }

        public void Renew()
        {
            Change(oldId => GetEarlierIds().Prepend(oldId).Take(MaximumEarlierIds).ToList());
        }

        public void Replace()
        {
            Change(_ => new List<string>());
        }

        private void Change(Func<string, List<string>> getEarlierIds)
        {
            lock (_lock)
            {
                var oldId = CurrentId;
                var newId = Guid.NewGuid().ToString("N");

                // When the process ends between these steps, the database has one of the two
                // ids, and no mark was removed yet.
                _markerFile.Write(newId, oldId);
                _stateRepository.SetValue(MultifileStateKind.EarlierDatabaseIds, getEarlierIds(oldId).ToJson());
                _stateRepository.SetValue(MultifileStateKind.DatabaseId, newId);
                _markerFile.Write(newId);
            }
        }

        private List<string> GetEarlierIds()
        {
            var value = _stateRepository.GetValue(MultifileStateKind.EarlierDatabaseIds);

            return value.IsNullOrWhiteSpace() ? new List<string>() : Json.Deserialize<List<string>>(value);
        }
    }
}
