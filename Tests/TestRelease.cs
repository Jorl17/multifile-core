using System;
using System.IO;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>
    /// A release with one small video file. The file starts with the picture size,
    /// which TestVideoReader reads back, and its content is unique.
    /// </summary>
    public partial class TestRelease
    {
        public TestRelease(string title, int width, int height)
        {
            Title = title;
            Content = $"{width}x{height}|{title}|{Guid.NewGuid()}";
        }

        public string Title { get; }
        public string Content { get; }

        public static TestRelease Create(string quality, string group = "GROUP", string name = DefaultName)
        {
            var width = quality.Contains("2160p") ? 3840 : quality.Contains("1080p") ? 1920 : 1280;

            return new TestRelease($"{name}.{quality}.x264-{group}", width, width * 9 / 16);
        }

        /// <summary>Create a release whose picture size cannot be read.</summary>
        public static TestRelease CreateUnreadable(string quality, string name = DefaultName)
        {
            return new TestRelease($"{name}.{quality}.x264-GROUP", 0, 0);
        }

        /// <summary>Write the release to its own folder and return the path of the video.</summary>
        public string CreateIn(string folder)
        {
            var releaseFolder = Directory.CreateDirectory(Path.Combine(folder, Guid.NewGuid().ToString("N"), Title)).FullName;

            return WriteTo(Path.Combine(releaseFolder, Title + ".mkv"));
        }

        public string WriteTo(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, Content);

            return path;
        }
    }
}
