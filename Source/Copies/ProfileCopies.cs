using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Profiles.Qualities;

namespace NzbDrone.Core.Multifile.Copies
{
    public interface IProfileCopies
    {
        /// <summary>
        /// Return the profile with the upgrade switch and the stop quality of one copy.
        /// The rest of the profile stays the same.
        /// </summary>
        QualityProfile GetProfileFor(QualityProfile profile, int copyId);

        /// <summary>Return the settings of every copy, highest start first.</summary>
        List<ProfileCopySettings> GetSettings(QualityProfile profile);

        /// <summary>Store what a person entered. A copy that is not in the settings goes back to the default.</summary>
        void Save(QualityProfile profile, List<ProfileCopySettings> settings);
    }

    public class ProfileCopies : IProfileCopies
    {
        private readonly ICopyRepository _copyRepository;
        private readonly IMultifileProfileCopyRepository _repository;
        private readonly IOwnerLocks _ownerLocks;

        public ProfileCopies(ICopyRepository copyRepository, IMultifileProfileCopyRepository repository, IOwnerLocks ownerLocks)
        {
            _copyRepository = copyRepository;
            _repository = repository;
            _ownerLocks = ownerLocks;
        }

        public QualityProfile GetProfileFor(QualityProfile profile, int copyId)
        {
            var settings = GetSettings(profile).Single(s => s.CopyId == copyId);
            var result = MultifileApp.CloneProfile(profile);

            // With the lowest quality as the cutoff, every file has reached it.
            result.Cutoff = settings.EffectiveStopQuality ?? GetId(profile.Items.First());
            result.UpgradeAllowed = profile.UpgradeAllowed && settings.UpgradesOn;

            return result;
        }

        public List<ProfileCopySettings> GetSettings(QualityProfile profile)
        {
            var list = _copyRepository.GetList();
            var stored = _repository.GetByProfile(profile.Id);

            return list.Copies.Select(copy => GetSettings(profile, copy, list.GetRange(copy), stored.FirstOrDefault(s => s.CopyId == copy.Id))).ToList();
        }

        public void Save(QualityProfile profile, List<ProfileCopySettings> settings)
        {
            using var sharedLock = _ownerLocks.EnterShared();
            var list = _copyRepository.GetList();
            var stored = _repository.GetByProfile(profile.Id);

            if (settings.Any(s => list.Find(s.CopyId) == null))
            {
                throw new MultifileConflictException("One of the copies does not exist any more. Reload the page");
            }

            foreach (var setting in settings.Where(s => s.StopQuality != null))
            {
                Validate(profile, setting, list, stored);
            }

            foreach (var copy in list.Copies)
            {
                Save(profile, copy, settings.FirstOrDefault(s => s.CopyId == copy.Id), stored.FirstOrDefault(s => s.CopyId == copy.Id));
            }
        }

        private static ProfileCopySettings GetSettings(QualityProfile profile, MultifileCopy copy, CopyRange range, MultifileProfileCopy stored)
        {
            // A stored quality can be missing after a person changed the groups of the profile.
            var stopQuality = profile.Items.Any(i => GetId(i) == stored?.StopQuality) ? stored.StopQuality : null;

            return new ProfileCopySettings
            {
                CopyId = copy.Id,
                IsAvailable = profile.Items.Any(i => i.Allowed && BelongsTo(i, range)),
                UpgradesOn = stored?.UpgradesOn != false,
                StopQuality = stopQuality,
                EffectiveStopQuality = GetEffectiveStopQuality(profile, range, stopQuality ?? profile.Cutoff)
            };
        }

        private static int? GetEffectiveStopQuality(QualityProfile profile, CopyRange range, int stopQuality)
        {
            var index = profile.GetIndex(stopQuality).Index;
            var stopItem = profile.Items[index];

            if (BelongsTo(stopItem, range))
            {
                return stopQuality;
            }

            if (!range.IsBelow(GetHighestSize(stopItem)))
            {
                return null;
            }

            // A person can change the order of the qualities, so we never go higher in
            // the profile than the stop quality.
            var best = profile.Items.Take(index).LastOrDefault(i => i.Allowed && BelongsTo(i, range));

            return best == null ? null : GetId(best);
        }

        private static void Validate(QualityProfile profile, ProfileCopySettings setting, CopyList list, List<MultifileProfileCopy> stored)
        {
            // After a change of the list, the stored quality can be outside the copy.
            // Saving the profile again must not change it.
            if (stored.Any(s => s.CopyId == setting.CopyId && s.StopQuality == setting.StopQuality))
            {
                return;
            }

            var range = list.GetRange(list.Find(setting.CopyId));

            if (!profile.Items.Any(i => i.Allowed && GetId(i) == setting.StopQuality && BelongsTo(i, range)))
            {
                throw new InvalidCopyListException("The stop quality must be an allowed quality of the profile in the same copy");
            }
        }

        private void Save(QualityProfile profile, MultifileCopy copy, ProfileCopySettings setting, MultifileProfileCopy stored)
        {
            var row = stored ?? new MultifileProfileCopy { ProfileId = profile.Id, CopyId = copy.Id };

            row.UpgradesOn = setting is { UpgradesOn: false } ? false : null;
            row.StopQuality = setting?.StopQuality;

            if (row.UpgradesOn != null || row.StopQuality != null)
            {
                _repository.Upsert(row);
            }
            else if (stored != null)
            {
                _repository.Delete(stored.Id);
            }
        }

        /// <summary>Return whether one of the qualities of the item is in the range. A group can belong to several copies.</summary>
        private static bool BelongsTo(QualityProfileQualityItem item, CopyRange range)
        {
            return item.GetQualities().Any(q => range.Contains(PictureSizes.FromResolution(q.Resolution)));
        }

        private static CopyStart GetHighestSize(QualityProfileQualityItem item)
        {
            return item.GetQualities().Max(q => PictureSizes.FromResolution(q.Resolution));
        }

        private static int GetId(QualityProfileQualityItem item)
        {
            return item.Quality?.Id ?? item.Id;
        }
    }
}
