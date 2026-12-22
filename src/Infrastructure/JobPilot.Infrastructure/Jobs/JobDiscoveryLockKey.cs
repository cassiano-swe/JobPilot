using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace JobPilot.Infrastructure.Jobs;

public static class JobDiscoveryLockKey
{
    public static long Create(Guid owner, string provider, string source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        var identity = string.Join('\0',
            "jobpilot:job-discovery:v1",
            owner.ToString("D"),
            provider.ToLowerInvariant(),
            source.ToLowerInvariant());
        return BinaryPrimitives.ReadInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }
}
