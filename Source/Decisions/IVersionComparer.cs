namespace NzbDrone.Core.Multifile.Decisions
{
    /// <summary>
    /// Compares the new file with an existing one by the official rules of the app.
    /// </summary>
    public interface IVersionComparer
    {
        /// <summary>
        /// Return null when the new file is an upgrade that the profile allows for
        /// the copy of the existing file, and otherwise the reason why it is not.
        /// </summary>
        string GetUpgradeRejection(ExistingVersion existing);

        /// <summary>
        /// Return null when the new file is equal to the existing one or better, and
        /// otherwise the reason why it is lower.
        /// </summary>
        string GetLowerReason(ExistingVersion existing);
    }
}
