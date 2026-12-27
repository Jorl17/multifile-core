using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NzbDrone.Core.Multifile.Decisions
{
    public enum ExtraFileMatchKind
    {
        /// <summary>The name of the extra file does not start with the name of any video.</summary>
        None = 0,
        Video = 1,

        /// <summary>Two videos match equally well, for example when only their extensions differ.</summary>
        Ambiguous = 2
    }

    public class ExtraFileMatch
    {
        public ExtraFileMatchKind Kind { get; init; }

        /// <summary>The videos that match best. There is more than one for the kind Ambiguous.</summary>
        public List<string> VideoPaths { get; init; } = new List<string>();

        /// <summary>The video that the extra file belongs to, only for the kind Video.</summary>
        public string VideoPath => Kind == ExtraFileMatchKind.Video ? VideoPaths[0] : null;
    }

    /// <summary>
    /// Match an extra file, such as a subtitle, to the video whose name it starts
    /// with. For example, "Name [2].en.srt" belongs to "Name [2].mkv".
    /// </summary>
    public static class ExtraFileMatcher
    {
        public static ExtraFileMatch Match(string extraPath, IEnumerable<string> videoPaths)
        {
            var extraName = Path.GetFileName(extraPath);

            var best = videoPaths
                .Distinct()
                .Where(video => extraName.StartsWith(Path.GetFileNameWithoutExtension(video) + ".", StringComparison.OrdinalIgnoreCase))
                .GroupBy(video => Path.GetFileNameWithoutExtension(video).Length)
                .MaxBy(group => group.Key)?
                .ToList();

            if (best == null)
            {
                return new ExtraFileMatch { Kind = ExtraFileMatchKind.None };
            }

            return new ExtraFileMatch
            {
                Kind = best.Count == 1 ? ExtraFileMatchKind.Video : ExtraFileMatchKind.Ambiguous,
                VideoPaths = best
            };
        }
    }
}
