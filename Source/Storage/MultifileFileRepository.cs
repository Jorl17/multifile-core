using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Multifile.Files;

namespace NzbDrone.Core.Multifile.Storage
{
    /// <summary>
    /// The rows of the files. Every method that removes a mark first gives the
    /// database a new id, so an older copy of the database cannot bring the mark back.
    /// </summary>
    public interface IMultifileFileRepository : IBasicRepository<MultifileFile>
    {
        List<MultifileFile> GetByOwner(int ownerId);
        void DeleteForOwners(List<int> ownerIds);

        /// <summary>Remove the replaceable marks, so the files are kept.</summary>
        void RemoveMarks(params MultifileFile[] files);

        /// <summary>
        /// Insert the row of a file and then remove every older row of the owner with
        /// the same path. After a crash between the two, both rows are still there,
        /// and a path with two rows counts as kept.
        /// </summary>
        void Save(MultifileFile file);

        void DeleteByPath(int ownerId, string relativePath);
    }

    public class MultifileFileRepository : BasicRepository<MultifileFile>, IMultifileFileRepository
    {
        private readonly IDatabaseIdentity _databaseIdentity;

        public MultifileFileRepository(IMainDatabase database, IEventAggregator eventAggregator, IDatabaseIdentity databaseIdentity)
            : base(database, eventAggregator)
        {
            _databaseIdentity = databaseIdentity;
        }

        public List<MultifileFile> GetByOwner(int ownerId)
        {
            return Query(f => f.OwnerId == ownerId);
        }

        public void DeleteForOwners(List<int> ownerIds)
        {
            RenewBeforeRemoval(Query(f => ownerIds.Contains(f.OwnerId)));
            Delete(f => ownerIds.Contains(f.OwnerId));
        }

        public void RemoveMarks(params MultifileFile[] files)
        {
            RenewBeforeRemoval(files);

            foreach (var file in files.Where(f => f.Replaceable))
            {
                file.Replaceable = false;
                Update(file);
            }
        }

        public void Save(MultifileFile file)
        {
            var olderFiles = GetByPath(file.OwnerId, file.RelativePath);

            RenewBeforeRemoval(olderFiles.Where(f => !file.Replaceable || f.Size != file.Size));
            file.Id = 0;
            Insert(file);
            DeleteRows(file.OwnerId, olderFiles);
        }

        public void DeleteByPath(int ownerId, string relativePath)
        {
            var files = GetByPath(ownerId, relativePath);

            RenewBeforeRemoval(files);
            DeleteRows(ownerId, files);
        }

        protected override bool PublishModelEvents => true;

        private void RenewBeforeRemoval(IEnumerable<MultifileFile> files)
        {
            if (files.Any(f => f.Replaceable))
            {
                _databaseIdentity.Renew();
            }
        }

        private void DeleteRows(int ownerId, List<MultifileFile> files)
        {
            if (files.Empty())
            {
                return;
            }

            DeleteMany(files);
            ModelDeleted(new MultifileFile { OwnerId = ownerId });
        }

        private List<MultifileFile> GetByPath(int ownerId, string relativePath)
        {
            return GetByOwner(ownerId)
                .Where(f => RelativePaths.AreSame(f.RelativePath, relativePath))
                .ToList();
        }
    }
}
