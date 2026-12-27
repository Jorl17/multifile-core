using System.Data;
using Dapper;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Multifile.Copies;

namespace NzbDrone.Core.Multifile.Storage
{
    /// <summary>
    /// Our own tables. We create them outside the official migrations, so the
    /// official build of the same version can still open the database.
    /// </summary>
    public static class MultifileTables
    {
        public const int SchemaNumber = 2;

        private static readonly object[] FirstCopies =
        {
            new { Name = "4K", Start = (int)CopyStart.From2160p },
            new { Name = "1080p and lower", Start = (int)CopyStart.Lowest }
        };

        public static void Map()
        {
            TableMapping.Mapper.Entity<MultifileFile>("MultifileFiles").RegisterModel();
            TableMapping.Mapper.Entity<MultifileProfileCopy>("MultifileProfileCopies").RegisterModel();
            TableMapping.Mapper.Entity<MultifileCopy>("MultifileCopies").RegisterModel();
            TableMapping.Mapper.Entity<MultifileState>("MultifileState").RegisterModel();

            MultifileApp.MapTypes();
        }

        public static void Create(IDbConnection connection, DatabaseType databaseType)
        {
            var id = databaseType == DatabaseType.PostgreSQL ? "SERIAL PRIMARY KEY" : "INTEGER PRIMARY KEY AUTOINCREMENT";
            var date = databaseType == DatabaseType.PostgreSQL ? "TIMESTAMP WITH TIME ZONE" : "DATETIME";

            using var transaction = connection.BeginTransaction();

            connection.Execute(
                $@"CREATE TABLE IF NOT EXISTS ""MultifileFiles"" (
                    ""Id"" {id},
                    ""OwnerId"" INTEGER NOT NULL,
                    ""RelativePath"" TEXT NOT NULL,
                    ""Size"" BIGINT NOT NULL,
                    ""Replaceable"" BOOLEAN NOT NULL,
                    ""CopyId"" INTEGER,
                    ""Quality"" TEXT,
                    ""MediaInfo"" TEXT,
                    ""Languages"" TEXT,
                    ""ReleaseGroup"" TEXT,
                    ""SceneName"" TEXT,
                    ""IndexerFlags"" INTEGER NOT NULL,
                    ""OriginalFilePath"" TEXT,
                    ""DateAdded"" {date} NOT NULL,
                    {MultifileApp.FileColumns})",
                transaction: transaction);

            connection.Execute(@"CREATE INDEX IF NOT EXISTS ""IX_MultifileFiles_OwnerId"" ON ""MultifileFiles"" (""OwnerId"")", transaction: transaction);

            connection.Execute(
                $@"CREATE TABLE IF NOT EXISTS ""MultifileProfileCopies"" (
                    ""Id"" {id},
                    ""ProfileId"" INTEGER NOT NULL,
                    ""CopyId"" INTEGER NOT NULL,
                    ""UpgradesOn"" BOOLEAN,
                    ""StopQuality"" INTEGER)",
                transaction: transaction);

            connection.Execute(
                $@"CREATE TABLE IF NOT EXISTS ""MultifileState"" (
                    ""Id"" {id},
                    ""Kind"" INTEGER NOT NULL,
                    ""OwnerId"" INTEGER NOT NULL,
                    ""Value"" TEXT)",
                transaction: transaction);

            connection.Execute(
                $@"CREATE TABLE IF NOT EXISTS ""MultifileCopies"" (
                    ""Id"" {id},
                    ""Name"" TEXT NOT NULL,
                    ""Start"" INTEGER NOT NULL)",
                transaction: transaction);

            if (connection.ExecuteScalar<long>(@"SELECT COUNT(*) FROM ""MultifileCopies""", transaction: transaction) == 0)
            {
                connection.Execute(@"INSERT INTO ""MultifileCopies"" (""Name"", ""Start"") VALUES (@Name, @Start)", FirstCopies, transaction);
            }

            transaction.Commit();
        }
    }
}
