using NzbDrone.Core.Datastore;

namespace NzbDrone.Core.Multifile.Copies
{
    /// <summary>
    /// A kind of file that an item can have once as a replaceable file, for example
    /// "4K". People edit the list of copies in the settings.
    /// </summary>
    public class MultifileCopy : ModelBase
    {
        public string Name { get; set; }
        public CopyStart Start { get; set; }
    }
}
