using NzbDrone.Core.MediaFiles.MediaInfo;

namespace NzbDrone.Core.Multifile.Copies
{
    /// <summary>Classify pictures with the same limits as the official code that detects the quality of a file.</summary>
    public static class PictureSizes
    {
        /// <summary>Return the class of a picture, or null when its size is unknown.</summary>
        public static CopyStart? FromPicture(int width, int height)
        {
            if (width <= 0 || height <= 0)
            {
                return null;
            }

            if (width >= 3200 || height >= 2100)
            {
                return CopyStart.From2160p;
            }

            if (width >= 1800 || height >= 1000)
            {
                return CopyStart.From1080p;
            }

            return width >= 1200 || height >= 700 ? CopyStart.From720p : CopyStart.Lowest;
        }

        /// <summary>Return the number of pixels, to sort files. An unknown size is 0.</summary>
        public static long GetPixels(MediaInfoModel mediaInfo)
        {
            return mediaInfo == null ? 0 : (long)mediaInfo.Width * mediaInfo.Height;
        }

        /// <summary>Return the class for the resolution of a known quality, which is 0 for example for CAM.</summary>
        public static CopyStart FromResolution(int resolution)
        {
            return resolution switch
            {
                >= (int)CopyStart.From2160p => CopyStart.From2160p,
                >= (int)CopyStart.From1080p => CopyStart.From1080p,
                >= (int)CopyStart.From720p => CopyStart.From720p,
                _ => CopyStart.Lowest
            };
        }
    }
}
