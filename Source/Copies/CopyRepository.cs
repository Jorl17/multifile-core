using System.Linq;
using Dapper;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Datastore.Events;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Multifile.Copies
{
    public interface ICopyRepository : IBasicRepository<MultifileCopy>
    {
        CopyList GetList();

        /// <summary>
        /// Store the new list, the files that become kept, and the profile settings in
        /// one transaction. The caller has the lock for all owners.
        /// </summary>
        void Apply(CopyListChange change);

        /// <summary>Send one message to the open pages after a change.</summary>
        void PublishChange();
    }

    public class CopyRepository : BasicRepository<MultifileCopy>, ICopyRepository
    {
        private readonly IEventAggregator _eventAggregator;

        public CopyRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
            _eventAggregator = eventAggregator;
        }

        public CopyList GetList()
        {
            return new CopyList(All());
        }

        public void Apply(CopyListChange change)
        {
            using var connection = _database.OpenConnection();
            using var transaction = connection.BeginTransaction();

            void Execute(string sql, object parameters)
            {
                connection.Execute(sql, parameters, transaction);
            }

            Execute(@"UPDATE ""MultifileFiles"" SET ""Replaceable"" = @replaceable WHERE ""Id"" = @id", change.BecomesKept.Select(f => new { id = f.RowId, replaceable = false }).ToList());

            foreach (var copy in change.NewList.Copies.Where(c => !CopyListChange.IsNew(c)))
            {
                Execute(@"UPDATE ""MultifileCopies"" SET ""Name"" = @name, ""Start"" = @start WHERE ""Id"" = @id", new { id = copy.Id, name = copy.Name, start = (int)copy.Start });
            }

            foreach (var copy in change.NewList.Copies.Where(CopyListChange.IsNew))
            {
                var newId = connection.ExecuteScalar<int>(GetInsertSql(), new { name = copy.Name, start = (int)copy.Start }, transaction);

                // The settings of a removed copy are still there, because we delete them last.
                Execute(@"INSERT INTO ""MultifileProfileCopies"" (""ProfileId"", ""CopyId"", ""UpgradesOn"", ""StopQuality"")
                          SELECT ""ProfileId"", @newId, ""UpgradesOn"", ""StopQuality"" FROM ""MultifileProfileCopies"" WHERE ""CopyId"" = @originId",
                    new { newId, originId = change.GetOrigin(copy).Id });
            }

            foreach (var copy in change.RemovedCopies)
            {
                Execute(@"UPDATE ""MultifileFiles"" SET ""CopyId"" = NULL WHERE ""CopyId"" = @id", new { id = copy.Id });
                Execute(@"DELETE FROM ""MultifileProfileCopies"" WHERE ""CopyId"" = @id", new { id = copy.Id });
                Execute(@"DELETE FROM ""MultifileCopies"" WHERE ""Id"" = @id", new { id = copy.Id });
            }

            transaction.Commit();
        }

        public void PublishChange()
        {
            _eventAggregator.PublishEvent(new ModelEvent<MultifileCopy>(new MultifileCopy(), ModelAction.Sync));
        }

        private string GetInsertSql()
        {
            const string insert = @"INSERT INTO ""MultifileCopies"" (""Name"", ""Start"") VALUES (@name, @start)";

            return _database.DatabaseType == DatabaseType.PostgreSQL
                ? insert + @" RETURNING ""Id"""
                : insert + "; SELECT last_insert_rowid()";
        }
    }
}
