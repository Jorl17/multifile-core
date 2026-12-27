using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;

namespace NzbDrone.Core.Multifile.Copies
{
    public interface ICopyListService
    {
        CopyList Get();

        /// <summary>Return what a change does, without changing anything. A new copy has the id 0.</summary>
        CopyListChange Preview(List<MultifileCopy> copies);

        /// <summary>
        /// Store the list that a person confirmed. The token is from the preview. When
        /// the result is different by now, we refuse the change.
        /// </summary>
        CopyList Save(List<MultifileCopy> copies, string token);
    }

    public class CopyListService : ICopyListService
    {
        private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(3);

        private readonly ICopyRepository _repository;
        private readonly ICopyFiles _files;
        private readonly IOwnerLocks _ownerLocks;
        private readonly IDatabaseIdentity _databaseIdentity;
        private readonly Logger _logger;

        public CopyListService(ICopyRepository repository, ICopyFiles files, IOwnerLocks ownerLocks, IDatabaseIdentity databaseIdentity, Logger logger)
        {
            _repository = repository;
            _files = files;
            _ownerLocks = ownerLocks;
            _databaseIdentity = databaseIdentity;
            _logger = logger;
        }

        public CopyList Get()
        {
            return _repository.GetList();
        }

        public CopyListChange Preview(List<MultifileCopy> copies)
        {
            return CreateChange(copies);
        }

        public CopyList Save(List<MultifileCopy> copies, string token)
        {
            using (var allOwnersLock = _ownerLocks.TryEnterAll(LockTimeout))
            {
                if (allOwnersLock == null)
                {
                    throw new MultifileConflictException(DescribeRunningWork());
                }

                var change = CreateChange(copies);

                if (change.Token != token)
                {
                    throw new MultifileConflictException("The library or the list of copies has changed since the preview. Check the new preview");
                }

                _databaseIdentity.Replace();
                _repository.Apply(change);
                _logger.Info("Changed the copies to {0}. {1} files are kept now", string.Join(", ", change.NewList.Copies.Select(c => $"'{c.Name}' from {(int)c.Start}")), change.BecomesKept.Count);
            }

            _repository.PublishChange();

            return Get();
        }

        private CopyListChange CreateChange(List<MultifileCopy> copies)
        {
            var oldList = _repository.GetList();
            var newId = 0;

            var newList = new CopyList(copies.Select(c => new MultifileCopy
            {
                Id = c.Id <= 0 ? --newId : c.Id,
                Name = c.Name?.Trim(),
                Start = c.Start
            }));

            newList.Validate();

            if (newList.Copies.Select(c => c.Id).Distinct().Count() < newList.Copies.Count)
            {
                throw new InvalidCopyListException("The list contains the same copy twice");
            }

            if (newList.Copies.Any(c => !CopyListChange.IsNew(c) && oldList.Find(c.Id) == null))
            {
                throw new MultifileConflictException("One of the copies does not exist any more. Reload the page");
            }

            return new CopyListChange(oldList, newList, _files.GetAll());
        }

        private string DescribeRunningWork()
        {
            var titles = _ownerLocks.GetActiveOwners().Select(_files.GetTitle).Where(t => t != null).ToList();
            var files = titles.Any() ? $"Files of {string.Join(", ", titles.Take(3).Select(t => $"'{t}'"))}" : "Files";

            return $"{files} are being imported, scanned or changed. Try again when this is finished";
        }
    }
}
