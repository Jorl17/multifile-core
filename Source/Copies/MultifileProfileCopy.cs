using NzbDrone.Core.Datastore;

namespace NzbDrone.Core.Multifile.Copies
{
    /// <summary>
    /// The upgrade settings that a person changed for one copy in a quality profile.
    /// Null means the default value.
    /// </summary>
    public class MultifileProfileCopy : ModelBase
    {
        public int ProfileId { get; set; }
        public int CopyId { get; set; }
        public bool? UpgradesOn { get; set; }

        /// <summary>The id of a quality or of a quality group in the profile.</summary>
        public int? StopQuality { get; set; }
    }
}
