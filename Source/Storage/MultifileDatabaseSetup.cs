using System;
using System.Data;
using System.Data.Common;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Reflection;
using Dapper;
using FluentMigrator;
using NLog;
using Npgsql;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Backup;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Multifile.Storage
{
    public interface IMultifileDatabaseSetup
    {
        /// <summary>
        /// Stop the start when the database was never used by this build, or when a
        /// waiting restore file comes from a newer version.
        /// </summary>
        void CheckBeforeRestore(string connectionString, DatabaseType databaseType);

        /// <summary>Stop the start when the database comes from a newer version.</summary>
        void CheckBeforeMigration(string connectionString, DatabaseType databaseType);

        /// <summary>
        /// Create our tables and compare the id in the database with the marker file.
        /// When they differ, every file becomes kept, and every folder is scanned.
        /// </summary>
        void PrepareTables(string connectionString, DatabaseType databaseType);
    }

    public class MultifileDatabaseSetup : IMultifileDatabaseSetup
    {
        public const string AdoptVariable = "MULTIFILE_ADOPT_DATABASE";

        private readonly IAppFolderInfo _appFolderInfo;
        private readonly IMakeDatabaseBackup _makeDatabaseBackup;
        private readonly MarkerFile _markerFile;
        private readonly Logger _logger;

        public MultifileDatabaseSetup(IAppFolderInfo appFolderInfo, IMakeDatabaseBackup makeDatabaseBackup, MarkerFile markerFile, Logger logger)
        {
            _appFolderInfo = appFolderInfo;
            _makeDatabaseBackup = makeDatabaseBackup;
            _markerFile = markerFile;
            _logger = logger;
        }

        private static long HighestMigration => typeof(NzbDroneMigrationBase).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(FluentMigrator.Migration)))
            .Select(t => t.GetCustomAttribute<MigrationAttribute>()?.Version ?? 0)
            .Max();

        public void CheckBeforeRestore(string connectionString, DatabaseType databaseType)
        {
            CheckMarker(connectionString, databaseType);

            var restorePath = _appFolderInfo.GetDatabaseRestore();

            if (File.Exists(restorePath))
            {
                var builder = new SQLiteConnectionStringBuilder { DataSource = restorePath, Pooling = false, FailIfMissing = true };

                CheckVersion(builder.ConnectionString, DatabaseType.SQLite, "The database to restore");

                // A restored database can contain old marks under the same id. With
                // another id in the marker file, every file in it becomes kept.
                _markerFile.Write(Guid.NewGuid().ToString("N"));
            }
        }

        public void CheckBeforeMigration(string connectionString, DatabaseType databaseType)
        {
            CheckVersion(connectionString, databaseType, "The database");
        }

        public void PrepareTables(string connectionString, DatabaseType databaseType)
        {
            using var connection = Open(connectionString, databaseType);

            CheckSchemaNumber(connection, databaseType);
            MultifileTables.Create(connection, databaseType);
            SetState(connection, MultifileStateKind.SchemaNumber, MultifileTables.SchemaNumber.ToString());

            var databaseId = GetState(connection, MultifileStateKind.DatabaseId);

            if (databaseId != null && _markerFile.Contains(databaseId))
            {
                return;
            }

            var changed = connection.Execute(@"UPDATE ""MultifileFiles"" SET ""Replaceable"" = @replaceable", new { replaceable = false });

            _logger.Info("The database is new, restored or adopted. Marked all {0} stored files as kept", changed);

            if (connection.ExecuteScalar<long>($@"SELECT COUNT(*) FROM ""{MultifileApp.OwnerTable}""") > 0)
            {
                SetState(connection, MultifileStateKind.FirstScan, new FirstScanState().ToJson());
            }

            databaseId = Guid.NewGuid().ToString("N");
            SetState(connection, MultifileStateKind.EarlierDatabaseIds, "[]");
            SetState(connection, MultifileStateKind.DatabaseId, databaseId);
            _markerFile.Write(databaseId);
        }

        private void CheckMarker(string connectionString, DatabaseType databaseType)
        {
            if (_markerFile.Exists || GetVersion(connectionString, databaseType) == null)
            {
                return;
            }

            if (Environment.GetEnvironmentVariable(AdoptVariable)?.ToLowerInvariant() != "true")
            {
                throw new AppStartupException($"The database was not made by this modified build. To use it here, set the environment variable {AdoptVariable}=true for the next start");
            }

            if (databaseType == DatabaseType.PostgreSQL)
            {
                _logger.Warn("Adopting a PostgreSQL database without a copy. Make a copy yourself if you want one");
                return;
            }

            var folder = Path.Combine(_appFolderInfo.GetAppDataPath(), "before-multifile-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));

            _logger.Info("Copying the database to {0} before adopting it", folder);
            Directory.CreateDirectory(folder);
            _makeDatabaseBackup.BackupDatabase(new Database("Main", () => Open(connectionString, databaseType)), folder);
        }

        private static void CheckVersion(string connectionString, DatabaseType databaseType, string description)
        {
            var version = GetVersion(connectionString, databaseType);

            if (version > HighestMigration)
            {
                throw new AppStartupException($"{description} has version {version}, and the highest version for this build is {HighestMigration}. Use a newer build or an older database");
            }

            if (version != null)
            {
                using var connection = Open(connectionString, databaseType);

                CheckSchemaNumber(connection, databaseType);
            }
        }

        /// <summary>Return the highest official migration in the database, or null when there is no database.</summary>
        private static long? GetVersion(string connectionString, DatabaseType databaseType)
        {
            if (databaseType == DatabaseType.SQLite && !File.Exists(new SQLiteConnectionStringBuilder(connectionString).DataSource))
            {
                return null;
            }

            using var connection = Open(connectionString, databaseType);

            return !TableExists(connection, databaseType, "VersionInfo") ? null : connection.ExecuteScalar<long?>(@"SELECT MAX(""Version"") FROM ""VersionInfo""") ?? 0;
        }

        /// <summary>Stop the start before we change tables that this build cannot use.</summary>
        private static void CheckSchemaNumber(IDbConnection connection, DatabaseType databaseType)
        {
            if (!TableExists(connection, databaseType, "MultifileState"))
            {
                return;
            }

            var stored = GetState(connection, MultifileStateKind.SchemaNumber);

            if (stored == null)
            {
                return;
            }

            var number = int.Parse(stored);

            if (number > MultifileTables.SchemaNumber)
            {
                throw new AppStartupException($"The Multifile tables have version {number}, and the highest version for this build is {MultifileTables.SchemaNumber}. Use a newer build");
            }

            if (number < MultifileTables.SchemaNumber)
            {
                throw new AppStartupException($"The Multifile tables have version {number} from a test build, and this build needs version {MultifileTables.SchemaNumber}. Use another database");
            }
        }

        private static bool TableExists(IDbConnection connection, DatabaseType databaseType, string table)
        {
            var count = databaseType switch
            {
                DatabaseType.SQLite => connection.ExecuteScalar<long>("SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = @table", new { table }),
                DatabaseType.PostgreSQL => connection.ExecuteScalar<long>("SELECT COUNT(*) FROM information_schema.tables WHERE table_name = @table", new { table }),
                _ => throw new NotImplementedException($"Unknown database type: {databaseType}")
            };

            return count > 0;
        }

        private static string GetState(IDbConnection connection, MultifileStateKind kind)
        {
            return connection.QuerySingleOrDefault<string>(@"SELECT ""Value"" FROM ""MultifileState"" WHERE ""Kind"" = @kind", new { kind = (int)kind });
        }

        private static void SetState(IDbConnection connection, MultifileStateKind kind, string value)
        {
            var parameters = new { kind = (int)kind, value };

            if (connection.Execute(@"UPDATE ""MultifileState"" SET ""Value"" = @value WHERE ""Kind"" = @kind", parameters) == 0)
            {
                connection.Execute(@"INSERT INTO ""MultifileState"" (""Kind"", ""OwnerId"", ""Value"") VALUES (@kind, 0, @value)", parameters);
            }
        }

        private static DbConnection Open(string connectionString, DatabaseType databaseType)
        {
            DbConnection connection = databaseType switch
            {
                DatabaseType.SQLite => new SQLiteConnection(connectionString),
                DatabaseType.PostgreSQL => new NpgsqlConnection(connectionString),
                _ => throw new NotImplementedException($"Unknown database type: {databaseType}")
            };

            connection.Open();

            return connection;
        }
    }
}
