using System;
using System.Collections.Generic;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;

namespace NzbDrone.Core.Multifile.Storage
{
    /// <summary>
    /// What we store about one video file next to the official tables. A row with
    /// the same owner, path and size as an official row belongs to a main file, and
    /// any other row is an extra version. A main file has a row only when it is
    /// replaceable, when a person set its copy, or when the app stores more about
    /// it. Without a row it is kept. The app adds its own columns in another part of
    /// this class.
    /// </summary>
    public partial class MultifileFile : ModelBase
    {
        public int OwnerId { get; set; }

        public string RelativePath { get; set; }
        public long Size { get; set; }

        /// <summary>Whether an import may replace this file.</summary>
        public bool Replaceable { get; set; }

        /// <summary>The id of the copy that a person set, or null to use the picture size.</summary>
        public int? CopyId { get; set; }

        public QualityModel Quality { get; set; }
        public MediaInfoModel MediaInfo { get; set; }
        public List<Language> Languages { get; set; } = new List<Language>();
        public string ReleaseGroup { get; set; }
        public string SceneName { get; set; }
        public IndexerFlags IndexerFlags { get; set; }
        public string OriginalFilePath { get; set; }
        public DateTime DateAdded { get; set; }
    }
}
