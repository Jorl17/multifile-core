using System;
using System.Collections.Concurrent;
using System.Data.SQLite;
using System.IO;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>
    /// Run the official migrations once for each type of database and copy the result
    /// for every other new database. Our own tables are not in the copy, and a database
    /// that exists goes through the real migrations.
    /// </summary>
    public class MigratedDatabases : IMigrationController
    {
        private static readonly ConcurrentDictionary<MigrationType, Lazy<byte[]>> Databases = new ConcurrentDictionary<MigrationType, Lazy<byte[]>>();

        private readonly IMigrationController _migrationController;

        public MigratedDatabases(IMigrationController migrationController)
        {
            _migrationController = migrationController;
        }

        public void Migrate(string connectionString, MigrationContext migrationContext, DatabaseType databaseType)
        {
            var path = new SQLiteConnectionStringBuilder(connectionString).DataSource;

            if (File.Exists(path) && new FileInfo(path).Length > 0)
            {
                _migrationController.Migrate(connectionString, migrationContext, databaseType);
                return;
            }

            var database = Databases.GetOrAdd(migrationContext.MigrationType, _ => new Lazy<byte[]>(() => CreateNew(migrationContext, databaseType)));

            File.WriteAllBytes(path, database.Value);
        }

        private byte[] CreateNew(MigrationContext migrationContext, DatabaseType databaseType)
        {
            var path = Path.GetTempFileName();

            try
            {
                var builder = new SQLiteConnectionStringBuilder { DataSource = path, Pooling = false, JournalMode = SQLiteJournalModeEnum.Truncate };

                _migrationController.Migrate(builder.ConnectionString, migrationContext, databaseType);

                return File.ReadAllBytes(path);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
