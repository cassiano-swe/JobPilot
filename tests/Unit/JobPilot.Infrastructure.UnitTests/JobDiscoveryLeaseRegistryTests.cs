using JobPilot.Infrastructure.Jobs;
using Xunit;

namespace JobPilot.Infrastructure.UnitTests;

public sealed class JobDiscoveryLeaseRegistryTests
{
    [Fact]
    public void Remove_OldLeaseAfterHandoff_PreservesNewLease()
    {
        var registry = new JobDiscoveryLeaseRegistry();
        var previous = new object();
        var current = new object();
        registry.Register(42, previous);
        registry.Register(42, current);

        Assert.False(registry.Remove(42, previous));
        Assert.True(registry.Contains(42));
        Assert.True(registry.Remove(42, current));
        Assert.False(registry.Contains(42));
    }
}
