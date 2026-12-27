using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Multifile.Files;

namespace NzbDrone.Core.Multifile.Storage
{
    public interface IMultifileStateRepository : IBasicRepository<MultifileState>
    {
        string GetValue(MultifileStateKind kind);
        void SetValue(MultifileStateKind kind, string value);
        Dictionary<int, VanishedFile> GetVanishedFiles(int ownerId);
        List<(int OwnerId, VanishedFile File)> GetAllVanishedFiles();
        List<MultifileState> GetWarnings();
        void AddWarning(int ownerId, string message);
        void DeleteWarning(int id);
        List<(int OwnerId, FolderMove Move)> GetFolderMoves();
        void SaveFolderMove(int ownerId, FolderMove move);
        void DeleteFolderMove(int ownerId);
        List<OpenImport> GetOpenImports();
        void SaveOpenImport(int ownerId, OpenImport openImport);
        void DeleteOpenImport(string recordId);
        void AddVanishedFile(int ownerId, VanishedFile file);
        void UpdateVanishedFile(int id, VanishedFile file);
        void DeleteVanishedFile(int ownerId, int id);

        /// <summary>Forget the vanished files and open imports of removed owners.</summary>
        void DeleteForOwners(List<int> ownerIds);
    }

    public class MultifileStateRepository : BasicRepository<MultifileState>, IMultifileStateRepository
    {
        public MultifileStateRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public string GetValue(MultifileStateKind kind)
        {
            return Find(kind)?.Value;
        }

        public void SetValue(MultifileStateKind kind, string value)
        {
            var state = Find(kind) ?? new MultifileState { Kind = kind };

            state.Value = value;
            Upsert(state);
        }

        /// <summary>Return the vanished files of one owner by the id of their row.</summary>
        public Dictionary<int, VanishedFile> GetVanishedFiles(int ownerId)
        {
            return Query(s => s.Kind == MultifileStateKind.VanishedFile && s.OwnerId == ownerId)
                .ToDictionary(s => s.Id, s => Json.Deserialize<VanishedFile>(s.Value));
        }

        public List<(int OwnerId, VanishedFile File)> GetAllVanishedFiles()
        {
            return Query(s => s.Kind == MultifileStateKind.VanishedFile)
                .Select(s => (s.OwnerId, Json.Deserialize<VanishedFile>(s.Value)))
                .ToList();
        }

        public List<MultifileState> GetWarnings()
        {
            return Query(s => s.Kind == MultifileStateKind.Warning);
        }

        public void AddWarning(int ownerId, string message)
        {
            Insert(new MultifileState { Kind = MultifileStateKind.Warning, OwnerId = ownerId, Value = message });
        }

        public void DeleteWarning(int id)
        {
            Delete(s => s.Kind == MultifileStateKind.Warning && s.Id == id);
        }

        public List<(int OwnerId, FolderMove Move)> GetFolderMoves()
        {
            return Query(s => s.Kind == MultifileStateKind.FolderMove)
                .Select(s => (s.OwnerId, Json.Deserialize<FolderMove>(s.Value)))
                .ToList();
        }

        public void SaveFolderMove(int ownerId, FolderMove move)
        {
            DeleteFolderMove(ownerId);
            Insert(new MultifileState { Kind = MultifileStateKind.FolderMove, OwnerId = ownerId, Value = move.ToJson() });
        }

        public void DeleteFolderMove(int ownerId)
        {
            Delete(s => s.Kind == MultifileStateKind.FolderMove && s.OwnerId == ownerId);
        }

        public List<OpenImport> GetOpenImports()
        {
            return Query(s => s.Kind == MultifileStateKind.OpenImport).Select(s => Json.Deserialize<OpenImport>(s.Value)).ToList();
        }

        public void SaveOpenImport(int ownerId, OpenImport openImport)
        {
            DeleteOpenImport(openImport.RecordId);
            Insert(new MultifileState { Kind = MultifileStateKind.OpenImport, OwnerId = ownerId, Value = openImport.ToJson() });
        }

        public void DeleteOpenImport(string recordId)
        {
            foreach (var state in Query(s => s.Kind == MultifileStateKind.OpenImport).Where(s => Json.Deserialize<OpenImport>(s.Value).RecordId == recordId))
            {
                Delete(state.Id);
            }
        }

        public void AddVanishedFile(int ownerId, VanishedFile file)
        {
            Insert(new MultifileState { Kind = MultifileStateKind.VanishedFile, OwnerId = ownerId, Value = file.ToJson() });
        }

        public void UpdateVanishedFile(int id, VanishedFile file)
        {
            var state = Get(id);

            state.Value = file.ToJson();
            Update(state);
        }

        public void DeleteVanishedFile(int ownerId, int id)
        {
            Delete(id);
            ModelDeleted(new MultifileState { Kind = MultifileStateKind.VanishedFile, OwnerId = ownerId });
        }

        public void DeleteForOwners(List<int> ownerIds)
        {
            Delete(s => ownerIds.Contains(s.OwnerId) && (s.Kind == MultifileStateKind.VanishedFile || s.Kind == MultifileStateKind.OpenImport || s.Kind == MultifileStateKind.FolderMove));
        }

        protected override bool PublishModelEvents => true;

        private MultifileState Find(MultifileStateKind kind)
        {
            return Query(s => s.Kind == kind).SingleOrDefault();
        }
    }
}
