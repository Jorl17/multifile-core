using NzbDrone.Common.Multifile;

namespace NzbDrone.Windows.Multifile
{
    /// <summary>On Windows, the normal rename already fails when the new name exists.</summary>
    public class WindowsExclusiveRename : IExclusiveRename
    {
        public bool? TryRename(string source, string destination)
        {
            return null;
        }
    }
}
