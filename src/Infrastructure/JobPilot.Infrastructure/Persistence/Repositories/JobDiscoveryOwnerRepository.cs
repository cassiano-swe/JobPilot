using JobPilot.Application.Abstractions.Jobs;
using Npgsql;
using NpgsqlTypes;

namespace JobPilot.Infrastructure.Persistence.Repositories;

public sealed class JobDiscoveryOwnerRepository(NpgsqlDataSource source) : IJobDiscoveryOwnerRepository
{
    public async Task<IReadOnlyList<Guid>> ListActiveAsync(
        Guid? after,
        int limit,
        CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(limit));
        const string sql = "SELECT id FROM users WHERE active AND (@after IS NULL OR id > @after) ORDER BY id LIMIT @limit";
        await using var command = source.CreateCommand(sql);
        command.Parameters.Add("after", NpgsqlDbType.Uuid).Value = (object?)after ?? DBNull.Value;
        command.Parameters.AddWithValue("limit", limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var owners = new List<Guid>();
        while (await reader.ReadAsync(cancellationToken)) owners.Add(reader.GetGuid(0));
        return owners;
    }
}
