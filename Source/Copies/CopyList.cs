using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.Qualities;

namespace NzbDrone.Core.Multifile.Copies
{
    /// <summary>
    /// The copies at one moment, highest start first. One copy starts at the lowest
    /// size, so every known picture size is in exactly one copy.
    /// </summary>
    public class CopyList
    {
        public CopyList(IEnumerable<MultifileCopy> copies)
        {
            Copies = copies.OrderByDescending(c => c.Start).ToList();
        }

        public IReadOnlyList<MultifileCopy> Copies { get; }

        public MultifileCopy Find(int? copyId)
        {
            return Copies.FirstOrDefault(c => c.Id == copyId);
        }

        public MultifileCopy FindBySize(CopyStart size)
        {
            return Copies.First(c => c.Start <= size);
        }

        public CopyRange GetRange(MultifileCopy copy)
        {
            return new CopyRange(copy.Start, Copies.LastOrDefault(c => c.Start > copy.Start)?.Start);
        }

        /// <summary>
        /// Return the id of the copy of a file, or null when it is unknown. This is the
        /// copy that a person set, or the one for the picture size. When the copy that a
        /// person set does not exist any more, the copy is unknown.
        /// </summary>
        public int? GetCopyId(int? setCopyId, MediaInfoModel mediaInfo)
        {
            return setCopyId == null ? GetCopyId(mediaInfo) : Find(setCopyId)?.Id;
        }

        public int? GetCopyId(MediaInfoModel mediaInfo)
        {
            var size = mediaInfo == null ? null : PictureSizes.FromPicture(mediaInfo.Width, mediaInfo.Height);

            return size == null ? null : FindBySize(size.Value).Id;
        }

        /// <summary>
        /// Return the id of the copy for the quality in a release name, or null when the
        /// quality is unknown. Known qualities without a resolution are in the lowest copy.
        /// </summary>
        public int? GetCopyId(QualityModel quality)
        {
            if (quality?.Quality == null || quality.Quality == Quality.Unknown)
            {
                return null;
            }

            return FindBySize(PictureSizes.FromResolution(quality.Quality.Resolution)).Id;
        }

        /// <summary>Throw when a person entered a list that breaks one of the rules.</summary>
        public void Validate()
        {
            if (Copies.Any(c => string.IsNullOrWhiteSpace(c.Name)))
            {
                throw new InvalidCopyListException("Every copy must have a name");
            }

            if (Copies.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() < Copies.Count)
            {
                throw new InvalidCopyListException("Two copies have the same name");
            }

            if (Copies.Any(c => !Enum.IsDefined(typeof(CopyStart), c.Start)))
            {
                throw new InvalidCopyListException("A copy must start at 2160p, 1080p, 720p or the lowest size");
            }

            if (Copies.Select(c => c.Start).Distinct().Count() < Copies.Count)
            {
                throw new InvalidCopyListException("Two copies start at the same size");
            }

            if (Copies.All(c => c.Start != CopyStart.Lowest))
            {
                throw new InvalidCopyListException("One copy must start at the lowest size");
            }
        }
    }
}
