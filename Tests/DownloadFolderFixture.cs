using System.IO;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Multifile.Downloads;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    [TestFixture]
    public class DownloadFolderFixture : TestBase
    {
        private string _folder;

        [SetUp]
        public void SetUp()
        {
            _folder = Directory.CreateDirectory(Path.Combine(TempFolder, "Sample")).FullName;
        }

        [TestCase("Video.mkv", false)]
        [TestCase("Extras/Video.MKV", false)]
        [TestCase("Sample 1/Video.mkv", false)]
        [TestCase("sample/Video.mkv", true)]
        [TestCase("Disc 1/SAMPLES/More/Video.mkv", true)]
        [TestCase("Info.nfo", true)]
        public void should_find_a_video_without_a_result(string path, bool hasOnlySamples)
        {
            Write(path);

            HasOnlySamples().Should().Be(hasOnlySamples);
        }

        [Test]
        public void should_accept_only_the_refused_path()
        {
            Write("Video.mkv");

            HasOnlySamples("Video.mkv").Should().BeTrue();
            HasOnlySamples("Extras/../Video.mkv").Should().BeTrue();
            HasOnlySamples("video.mkv").Should().BeFalse();
            HasOnlySamples("../Other/Video.mkv").Should().BeFalse();

            Write("Other.mkv");
            HasOnlySamples("Video.mkv").Should().BeFalse();
        }

        [Test]
        public void should_count_a_link_to_a_video_but_not_enter_a_link_to_a_folder()
        {
            var other = Path.Combine(TempFolder, "Other");
            Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(other, "Video.mkv"), "video");

            Directory.CreateSymbolicLink(Path.Combine(_folder, "Folder"), other);
            HasOnlySamples().Should().BeTrue();

            File.CreateSymbolicLink(Path.Combine(_folder, "Link.mkv"), Path.Combine(other, "Video.mkv"));
            HasOnlySamples().Should().BeFalse();
        }

        [Test]
        public void should_return_false_when_a_subfolder_cannot_be_read()
        {
            var locked = Path.Combine(_folder, "Locked");
            Directory.CreateDirectory(locked);
            HasOnlySamples().Should().BeTrue();

            using (new LockedFolder(locked))
            {
                HasOnlySamples().Should().BeFalse();
            }
        }

        [Test]
        public void should_accept_a_folder_only_when_it_is_certainly_gone()
        {
            Write("Video.mkv");

            using (new LockedFolder(TempFolder))
            {
                HasOnlySamples().Should().BeFalse("we cannot enter the folder above it");
            }

            Directory.Delete(_folder, true);
            HasOnlySamples().Should().BeFalse("an empty folder can be a disk that is not mounted");

            Directory.CreateDirectory(Path.Combine(TempFolder, "Other"));
            HasOnlySamples().Should().BeTrue("the folder above it can be read and does not contain it");
        }

        private bool HasOnlySamples(params string[] refusedSamples)
        {
            return DownloadFolder.HasOnlySamples(_folder, refusedSamples.Select(path => Path.Combine(_folder, path)));
        }

        private void Write(string path)
        {
            var fullPath = Path.Combine(_folder, path);

            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            File.WriteAllText(fullPath, "video");
        }
    }
}
