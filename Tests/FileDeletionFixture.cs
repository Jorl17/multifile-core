using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>A person deletes a main file or an extra version into a recycle bin on another disk.</summary>
    [TestFixture]
    [NonParallelizable]
    public class FileDeletionFixture : TestBase
    {
        private SecondDisk _otherDisk;
        private TestRelease _deleted;
        private TestRelease _other;
        private Owner _owner;

        private string RecycleBin => Path.Combine(_otherDisk.Folder, "bin");

        [SetUp]
        public void SetUp()
        {
            _otherDisk = new SecondDisk();
        }

        [TearDown]
        public void TearDown()
        {
            _otherDisk.Dispose();
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_keep_a_new_file_of_another_program(bool isMain)
        {
            var foreign = TestRelease.Create("1080p.HDTV", "FOREIGN");
            var faults = new FaultInjector();

            using var app = new MultifileTestApp(TempFolder, faults, RecycleBin);
            var version = ImportBoth(app, isMain);

            faults.RunBeforeCopyGetsName(() => foreign.WriteTo(app.PathOf(_owner, version.RelativePath)));
            faults.IsActive = true;
            Delete(app, version);
            faults.IsActive = false;

            LibraryState.ReadVideos(_owner.Path).Should().BeEquivalentTo(foreign.Content, _other.Content);
            LibraryState.ReadVideos(RecycleBin).Should().BeEquivalentTo(_deleted.Content);

            app.Scan(_owner);
            LibraryState.ShouldBeConsistent(app, _owner, "after the next scan");
        }

        [Test]
        public void should_find_every_file_when_the_process_ends_at_any_step([Values] bool isMain, [Values(FaultMoment.DuringCall, FaultMoment.AfterCall)] FaultMoment moment)
        {
            for (var call = 1; call < 100; call++)
            {
                var folder = Directory.CreateDirectory(Path.Combine(TempFolder, call.ToString())).FullName;
                var bin = Path.Combine(_otherDisk.Folder, call.ToString());
                var faults = new FaultInjector(call, moment);

                using (var app = new MultifileTestApp(folder, faults, bin))
                {
                    var version = ImportBoth(app, isMain);

                    faults.IsActive = true;

                    try
                    {
                        Delete(app, version);
                    }
                    catch (Exception) when (faults.HasFailed)
                    {
                    }

                    faults.IsActive = false;
                }

                using (var app = new MultifileTestApp(folder, null, bin))
                {
                    app.Scan(_owner);
                    LibraryState.ShouldBeConsistent(app, _owner, $"after the end at {faults.FailedCall}");
                }

                LibraryState.ReadVideos(_owner.Path).Should().Contain(_other.Content);
                LibraryState.ReadVideos(_owner.Path).Concat(LibraryState.ReadVideos(bin)).Should().Contain(_deleted.Content, "nothing is lost after the end at {0}", faults.FailedCall);

                if (!faults.HasFailed)
                {
                    LibraryState.ReadVideos(_owner.Path).Should().BeEquivalentTo(_other.Content);
                    call.Should().BeGreaterThan(4);
                    return;
                }
            }

            Assert.Fail("The delete never finished");
        }

        /// <summary>Import two versions and return the one that the person deletes.</summary>
        private OwnerVersion ImportBoth(MultifileTestApp app, bool isMain)
        {
            var main = TestRelease.Create("1080p.WEB-DL");
            var extra = TestRelease.Create("2160p.WEB-DL");

            _deleted = isMain ? main : extra;
            _other = isMain ? extra : main;
            _owner = app.AddOwner(app.Configure());
            app.ImportDownload(_owner, main, ReleaseSourceType.Rss);
            app.ImportDownload(_owner, extra, ReleaseSourceType.InteractiveSearch);

            return app.GetVersions(_owner).Single(v => v.IsMain == isMain);
        }

        private void Delete(MultifileTestApp app, OwnerVersion version)
        {
            if (version.IsMain)
            {
                app.DeleteMainFile(_owner, version);
            }
            else
            {
                app.Editor.Delete(_owner.Id, version);
            }
        }
    }
}
