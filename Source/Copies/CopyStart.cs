namespace NzbDrone.Core.Multifile.Copies
{
    /// <summary>The picture sizes from which a copy can start. We also use them to classify a picture.</summary>
    public enum CopyStart
    {
        Lowest = 0,
        From720p = 720,
        From1080p = 1080,
        From2160p = 2160
    }
}
