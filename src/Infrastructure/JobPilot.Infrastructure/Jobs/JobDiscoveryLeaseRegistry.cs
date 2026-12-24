using System.Collections.Concurrent;

namespace JobPilot.Infrastructure.Jobs;

internal sealed class JobDiscoveryLeaseRegistry
{
    private readonly ConcurrentDictionary<long, object> entries = new();

    public bool Contains(long key) => entries.ContainsKey(key);

    public void Register(long key, object identity) => entries[key] = identity;

    public bool Remove(long key, object identity) =>
        ((ICollection<KeyValuePair<long, object>>)entries).Remove(new(key, identity));
}
