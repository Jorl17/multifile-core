namespace NzbDrone.Core.Multifile.Copies
{
    /// <summary>The upgrade settings of one copy in a quality profile.</summary>
    public class ProfileCopySettings
    {
        public int CopyId { get; set; }

        /// <summary>False when the profile has no allowed quality in this copy.</summary>
        public bool IsAvailable { get; set; }

        public bool UpgradesOn { get; set; }

        /// <summary>The quality or group that a person chose, or null to follow the cutoff of the profile.</summary>
        public int? StopQuality { get; set; }

        /// <summary>The stop quality in use, or null when upgrades stop with any file of this copy.</summary>
        public int? EffectiveStopQuality { get; set; }
    }
}
