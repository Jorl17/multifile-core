using System.Collections.Generic;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Multifile.Copies
{
    public interface IMultifileProfileCopyRepository : IBasicRepository<MultifileProfileCopy>
    {
        List<MultifileProfileCopy> GetByProfile(int profileId);
    }

    public class MultifileProfileCopyRepository : BasicRepository<MultifileProfileCopy>, IMultifileProfileCopyRepository
    {
        public MultifileProfileCopyRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public List<MultifileProfileCopy> GetByProfile(int profileId)
        {
            return Query(p => p.ProfileId == profileId);
        }
    }
}
