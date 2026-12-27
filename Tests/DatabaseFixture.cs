using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Backup;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    [TestFixture]
    [NonParallelizable]
    public class DatabaseFixture : TestBase
    {
        private const string DatabaseName = MultifileTestApp.DatabaseName;

        private string MarkerPath => Path.Combine(TempFolder, "config", "multifile.id");
        private string DatabasePath => Path.Combine(TempFolder, "config", DatabaseName);
        private string RestorePath => Path.Combine(TempFolder, "config", MultifileTestApp.RestoreName);

        [TearDown]
        public void TearDown()
        {
            Environment.SetEnvironmentVariable(MultifileDatabaseSetup.AdoptVariable, null);
        }

        [Test]
        public void should_keep_the_marks_after_a_restart()
        {
            var owner = CreateLibrary();

            using var app = new MultifileTestApp(TempFolder);

            app.GetVersions(owner).Should().HaveCount(2).And.OnlyContain(v => v.IsReplaceable);
        }

        [Test]
        public void should_refuse_a_database_without_our_marker_file()
        {
            CreateLibrary();
            File.Delete(MarkerPath);
            var before = File.ReadAllBytes(DatabasePath);

            FindStartupException().Message.Should().Contain(MultifileDatabaseSetup.AdoptVariable);

            File.ReadAllBytes(DatabasePath).Should().Equal(before);
        }

        [Test]
        public void should_copy_an_adopted_database_and_keep_every_file()
        {
            var owner = CreateLibrary();
            File.Delete(MarkerPath);
            Environment.SetEnvironmentVariable(MultifileDatabaseSetup.AdoptVariable, "true");

            using var app = new MultifileTestApp(TempFolder);

            app.GetVersions(owner).Should().HaveCount(2).And.OnlyContain(v => !v.IsReplaceable);
            var copy = Directory.GetDirectories(app.DataFolder, "before-multifile-*").Single();
            File.Exists(Path.Combine(copy, DatabaseName)).Should().BeTrue();
        }

        [Test]
        public void should_keep_every_file_after_a_restore()
        {
            var savedFolder = Directory.CreateDirectory(Path.Combine(TempFolder, "saved")).FullName;
            Owner owner;

            using (var app = new MultifileTestApp(TempFolder))
            {
                owner = app.AddOwner(app.Configure());
                app.ImportDownload(owner, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss);
                app.Get<IMakeDatabaseBackup>().BackupDatabase(app.Get<IMainDatabase>(), savedFolder);
            }

            File.Copy(Path.Combine(savedFolder, DatabaseName), RestorePath);

            using (var app = new MultifileTestApp(TempFolder))
            {
                File.Exists(RestorePath).Should().BeFalse();
                app.GetVersions(owner).Should().ContainSingle().Which.IsReplaceable.Should().BeFalse();
                app.GetVideosOnDisk(owner).Should().HaveCount(1);
            }
        }

        [TestCase("keep")]
        [TestCase("keep all")]
        [TestCase("changed file")]
        [TestCase("missing file")]
        [TestCase("delete")]
        [TestCase("replaced")]
        [TestCase("owner removed")]
        public void should_keep_every_file_when_an_older_database_file_returns_after_a_mark_was_removed(string change)
        {
            var owner = CreateLibrary();
            var savedPath = Path.Combine(TempFolder, "saved.db");
            File.Copy(DatabasePath, savedPath);

            using (var app = new MultifileTestApp(TempFolder))
            {
                RemoveMark(app, owner, app.GetVersions(owner).Single(v => v.OfficialFile != null).RelativePath, change);
            }

            SQLiteConnection.ClearAllPools();
            File.Delete(DatabasePath + "-wal");
            File.Delete(DatabasePath + "-shm");
            File.Copy(savedPath, DatabasePath, true);

            using (var app = new MultifileTestApp(TempFolder))
            {
                app.GetVersions(owner).Should().HaveCount(2).And.OnlyContain(v => !v.IsReplaceable);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_keep_the_marks_when_the_process_ends_while_the_id_changes(bool isBeforeDatabase)
        {
            var owner = CreateLibrary();
            string oldId;
            string newId;

            using (var app = new MultifileTestApp(TempFolder))
            {
                oldId = app.Get<IDatabaseIdentity>().CurrentId;
                app.Get<IDatabaseIdentity>().Renew();
                newId = app.Get<IDatabaseIdentity>().CurrentId;
            }

            // The marker file has both ids between the first and the last step of Renew.
            File.WriteAllLines(MarkerPath, isBeforeDatabase ? new[] { "another", newId } : new[] { newId, oldId });

            using (var app = new MultifileTestApp(TempFolder))
            {
                app.GetVersions(owner).Should().HaveCount(2).And.OnlyContain(v => v.IsReplaceable);
            }
        }

        [Test]
        public void should_refuse_a_newer_restore_file()
        {
            CreateLibrary();
            File.Copy(DatabasePath, RestorePath);
            AddNewerMigration(RestorePath);

            FindStartupException().Message.Should().Contain("restore");

            File.Exists(RestorePath).Should().BeTrue();
        }

        [Test]
        public void should_refuse_a_newer_database()
        {
            CreateLibrary();
            AddNewerMigration(DatabasePath);

            FindStartupException().Message.Should().Contain("newer build");
        }

        [Test]
        public void should_refuse_older_tables_of_ours_before_changing_the_database()
        {
            CreateLibrary();
            Execute(DatabasePath, "UPDATE MultifileState SET Value = '1' WHERE Kind = 1; DROP TABLE MultifileCopies");

            FindStartupException().Message.Should().Contain("version 1");

            // This fails when the start created the table again.
            Execute(DatabasePath, "CREATE TABLE MultifileCopies (Id INTEGER)");
        }

        [Test]
        public void should_add_only_our_own_tables()
        {
            CreateLibrary();

            using var connection = Open(DatabasePath);

            connection.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table' AND name LIKE 'Multifile%'")
                .Should().BeEquivalentTo("MultifileFiles", "MultifileCopies", "MultifileProfileCopies", "MultifileState");
        }

        private Owner CreateLibrary()
        {
            using var app = new MultifileTestApp(TempFolder);
            var owner = app.AddOwner(app.Configure());

            app.ImportDownload(owner, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss);
            app.ImportDownload(owner, TestRelease.Create("2160p.WEB-DL"), ReleaseSourceType.InteractiveSearch);

            return owner;
        }

        private static void RemoveMark(MultifileTestApp app, Owner owner, string relativePath, string change)
        {
            var path = app.PathOf(owner, relativePath);

            switch (change)
            {
                case "keep":
                    app.Editor.SetKeep(owner.Id, relativePath, true);
                    break;
                case "keep all":
                    app.Editor.KeepAll();
                    break;
                case "changed file":
                    File.AppendAllText(path, "changed");
                    app.Scan(owner);
                    break;
                case "missing file":
                    File.Delete(path);
                    app.Scan(owner);
                    break;
                case "delete":
                    app.DeleteMainFile(owner);
                    break;
                case "replaced":
                    app.ImportDownload(owner, TestRelease.Create("1080p.BluRay"), ReleaseSourceType.Rss).Single().Errors.Should().BeEmpty();
                    break;
                case "owner removed":
                    app.RemoveOwner(owner, false);
                    break;
                default:
                    throw new ArgumentException($"Unknown change: {change}");
            }
        }

        private static void Execute(string path, string sql)
        {
            using var connection = new SQLiteConnection($"Data Source={path};Pooling=False");

            connection.Open();
            connection.Execute(sql);
        }

        private static void AddNewerMigration(string path)
        {
            using var connection = Open(path);

            connection.Execute("INSERT INTO VersionInfo (Version, AppliedOn, Description) VALUES (9999, '2030-01-01', 'newer')");
        }

        private static SQLiteConnection Open(string path)
        {
            var connection = new SQLiteConnection($"Data Source={path};Pooling=False");
            connection.Open();

            return connection;
        }

        private AppStartupException FindStartupException()
        {
            var exception = Assert.Catch(() => new MultifileTestApp(TempFolder).Dispose());
            var chain = new List<Exception>();

            for (var current = exception; current != null; current = current.InnerException)
            {
                chain.Add(current);
            }

            return chain.OfType<AppStartupException>().Last();
        }
    }
}
