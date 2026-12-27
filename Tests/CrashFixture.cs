using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>
    /// End the process before and after every change that an import makes, start the
    /// app again on the same folder, and check that no file is lost.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class CrashFixture : TestBase
    {
        private const int MaximumCalls = 200;
        private const string OwnCopy = TestRelease.DefaultName + ".My.own.copy.1080p.mkv";

        private TestRelease _hd;
        private TestRelease _uhd;
        private TestRelease _kept;
        private TestRelease _better;
        private Owner _owner;
        private string _appFolder;
        private string _copyFolder;
        private string _recycleBin;
        private SecondDisk _otherDisk;

        [SetUp]
        public void SetUp()
        {
            _hd = TestRelease.Create("1080p.WEB-DL");
            _uhd = TestRelease.Create("2160p.WEB-DL");
            _kept = TestRelease.Create("1080p.BluRay", "KEPT");
            _appFolder = Path.Combine(TempFolder, "app");
            _copyFolder = Path.Combine(TempFolder, "copy");
            _recycleBin = Path.Combine(_appFolder, "bin");
            _otherDisk = null;
        }

        [TearDown]
        public void TearDown()
        {
            _otherDisk?.Dispose();
        }

        [TestCase("1080p", FaultMoment.BeforeCall, true, false)]
        [TestCase("1080p", FaultMoment.AfterCall, true, false)]
        [TestCase("1080p", FaultMoment.BeforeCall, false, false)]
        [TestCase("1080p", FaultMoment.AfterCall, false, false)]
        [TestCase("2160p", FaultMoment.BeforeCall, true, false)]
        [TestCase("2160p", FaultMoment.AfterCall, true, false)]
        [TestCase("1080p", FaultMoment.BeforeCall, true, true)]
        [TestCase("1080p", FaultMoment.AfterCall, true, true)]
        public void should_not_lose_a_file_when_the_process_ends_during_a_replacement(string replacedCopy, FaultMoment moment, bool canMoveFiles, bool isBinOnOtherDisk)
        {
            if (isBinOnOtherDisk)
            {
                _otherDisk = new SecondDisk();
                _recycleBin = Path.Combine(_otherDisk.Folder, "bin");
            }

            Prepare();
            _better = TestRelease.Create(replacedCopy + ".BluRay", "NEW");

            for (var call = 1; call < MaximumCalls; call++)
            {
                var faults = ImportWithCrash(call, moment, canMoveFiles);

                CheckLibrary(replacedCopy, $"after a crash at {faults.FailedCall}");

                if (!faults.HasFailed)
                {
                    LibraryState.ReadVideos(_owner.Path).Should().Contain(_better.Content);
                    TestContext.Out.WriteLine($"Ended the process at {call - 1} moments");
                    call.Should().BeGreaterThan(10);
                    return;
                }
            }

            Assert.Fail("The import never finished");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_not_lose_a_file_when_the_process_ends_again_during_the_recovery(bool canMoveFiles)
        {
            const string replacedCopy = "1080p";
            var crashedFolder = _copyFolder + "-crashed";
            var crashes = 0;

            Prepare();
            _better = TestRelease.Create(replacedCopy + ".BluRay", "NEW");

            for (var importCall = 1; importCall < MaximumCalls; importCall++)
            {
                var importFaults = ImportWithCrash(importCall, FaultMoment.AfterCall, canMoveFiles);

                if (!importFaults.HasFailed)
                {
                    TestContext.Out.WriteLine($"Ended the process at {crashes} pairs of moments");
                    crashes.Should().BeGreaterThan(20);
                    return;
                }

                // Every recovery starts from the same state after the first crash.
                TestFolders.Restore(_appFolder, crashedFolder);

                for (var recoveryCall = 1; recoveryCall < MaximumCalls; recoveryCall++)
                {
                    TestFolders.Restore(crashedFolder, _appFolder);

                    var recoveryFaults = new FaultInjector(recoveryCall, FaultMoment.AfterCall) { IsActive = true };

                    using (new MultifileTestApp(_appFolder, recoveryFaults, _recycleBin))
                    {
                    }

                    CheckLibrary(replacedCopy, $"after a crash at {importFaults.FailedCall} and at {recoveryFaults.FailedCall}");

                    if (!recoveryFaults.HasFailed)
                    {
                        break;
                    }

                    crashes++;
                }
            }

            Assert.Fail("The import never finished");
        }

        private FaultInjector ImportWithCrash(int call, FaultMoment moment, bool canMoveFiles)
        {
            TestFolders.Restore(_copyFolder, _appFolder);

            if (_otherDisk != null)
            {
                Directory.GetDirectories(_recycleBin).ToList().ForEach(folder => Directory.Delete(folder, true));
            }

            var faults = new FaultInjector(call, moment);

            using var app = new MultifileTestApp(_appFolder, faults, _recycleBin);
            var downloadId = app.Grab(_owner, _better, ReleaseSourceType.InteractiveSearch);
            var path = _better.CreateIn(app.DownloadFolder);

            faults.IsActive = true;
            ImportUntilCrash(() => app.ImportExistingDownload(_owner, _better, path, downloadId, canMoveFiles));

            return faults;
        }

        private void CheckLibrary(string replacedCopy, string because)
        {
            using var app = new MultifileTestApp(_appFolder, null, _recycleBin);

            because = $"{because}, with the versions {string.Join(", ", app.GetVersions(_owner).Select(v => $"{v.RelativePath} (main {v.IsMain}, copy {v.CopyId}, replaceable {v.IsReplaceable})"))}";

            var library = LibraryState.ReadVideos(_owner.Path);
            var recycled = LibraryState.ReadVideos(app.RecycleBin);
            var downloads = LibraryState.ReadVideos(app.DownloadFolder);

            library.Should().Contain(_kept.Content, because);
            library.Should().Contain(replacedCopy == "1080p" ? _uhd.Content : _hd.Content, because);
            library.Should().HaveCount(3, because);
            library.Concat(recycled).Should().Contain(replacedCopy == "1080p" ? _hd.Content : _uhd.Content, because);
            library.Concat(downloads).Should().Contain(_better.Content, because);
            LibraryState.ShouldBeConsistent(app, _owner, because);
            app.GetVersions(_owner).Count(v => v.IsReplaceable).Should().Be(2, because);
        }

        private void Prepare()
        {
            Directory.CreateDirectory(_appFolder);

            using (var app = new MultifileTestApp(_appFolder, null, _recycleBin))
            {
                _owner = app.AddOwner(app.Configure());

                app.ImportDownload(_owner, _hd, ReleaseSourceType.Rss);
                app.ImportDownload(_owner, _uhd, ReleaseSourceType.InteractiveSearch);
                _kept.WriteTo(app.PathOf(_owner, OwnCopy));
                app.ManualImport(_owner, FileImportMode.Move, app.PathOf(_owner, OwnCopy));
                app.Get<IRecycleBinPaths>().Find().Should().NotBeNull();
                LibraryState.ShouldBeConsistent(app, _owner, "after the preparation");
                app.GetVersions(_owner).Should().HaveCount(3);
            }

            TestFolders.Copy(_appFolder, _copyFolder);
        }

        private static void ImportUntilCrash(Action import)
        {
            try
            {
                import();
            }
            catch (ProcessEndedException)
            {
            }
        }
    }
}
