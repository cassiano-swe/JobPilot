using System.Data;
using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;
using Npgsql;

namespace JobPilot.Infrastructure.Jobs;

public sealed class PostgresJobDiscoveryLock(NpgsqlDataSource source) : IJobDiscoveryLock, IAsyncDisposable
{
    private readonly JobDiscoveryAdmission admission = new();
    private readonly JobDiscoveryLeaseRegistry localKeys = new();

    public async ValueTask DisposeAsync()
    {
        await source.DisposeAsync();
    }

    public Task<IJobDiscoveryLease?> TryAcquireAsync(
        Guid owner,
        string provider,
        string sourceIdentity,
        CancellationToken cancellationToken) => AcquireAsync(owner, provider, sourceIdentity, false, cancellationToken);

    public Task<IJobDiscoveryLease?> TryAcquireScheduledAsync(Guid owner, string provider, string sourceIdentity, CancellationToken cancellationToken) =>
        AcquireAsync(owner, provider, sourceIdentity, true, cancellationToken);

    private async Task<IJobDiscoveryLease?> AcquireAsync(Guid owner, string provider, string sourceIdentity, bool scheduled, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = JobDiscoveryLockKey.Create(owner, provider, sourceIdentity);
        if (localKeys.Contains(key)) return null;
        var acquired = false;
        var registered = false;
        var lockAttempted = false;
        var identity = new object();
        NpgsqlConnection? connection = null;
        try
        {
            await admission.AcquireAsync(scheduled, cancellationToken);
            acquired = true;
            connection = await source.OpenConnectionAsync(cancellationToken);
            await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(@key)", connection);
            command.Parameters.AddWithValue("key", key);
            lockAttempted = true;
            if (await command.ExecuteScalarAsync(cancellationToken) is not true)
            {
                await connection.DisposeAsync();
                admission.Release();
                return null;
            }
            localKeys.Register(key, identity);
            registered = true;
            return new Lease(connection, key, identity, admission, localKeys);
        }
        catch
        {
            try
            {
                if (connection is not null)
                {
                    try { if (lockAttempted) NpgsqlConnection.ClearPool(connection); }
                    finally { await connection.DisposeAsync(); }
                }
            }
            finally
            {
                if (registered) localKeys.Remove(key, identity);
                if (acquired) admission.Release();
            }
            throw;
        }
    }

    private sealed class Lease : IJobDiscoveryLease
    {
        private readonly NpgsqlConnection connection;
        private readonly long key;
        private readonly JobDiscoveryAdmission admission;
        private readonly JobDiscoveryLeaseRegistry localKeys;
        private readonly object identity;
        private readonly CancellationTokenSource monitorCancellation = new();
        private readonly CancellationTokenSource connectionLost = new();
        private readonly Task monitor;
        private bool disposed;

        public Lease(NpgsqlConnection connection, long key, object identity, JobDiscoveryAdmission admission, JobDiscoveryLeaseRegistry localKeys)
        {
            this.connection = connection;
            this.key = key;
            this.identity = identity;
            this.admission = admission;
            this.localKeys = localKeys;
            connection.StateChange += ConnectionStateChanged;
            monitor = MonitorAsync();
        }

        public CancellationToken ConnectionLost => connectionLost.Token;

        public async ValueTask DisposeAsync()
        {
            if (disposed) return;
            disposed = true;
            connection.StateChange -= ConnectionStateChanged;
            var unlocked = false;
            try
            {
                await monitorCancellation.CancelAsync();
                try { await monitor; }
                catch (OperationCanceledException) when (monitorCancellation.IsCancellationRequested) { }

                if (connection.State == ConnectionState.Open)
                {
                    using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    try
                    {
                        await using var command = new NpgsqlCommand("SELECT pg_advisory_unlock(@key)", connection);
                        command.Parameters.AddWithValue("key", key);
                        unlocked = await command.ExecuteScalarAsync(cleanup.Token) is true;
                    }
                    catch (Exception exception) when (exception is NpgsqlException or OperationCanceledException or IOException)
                    {
                        unlocked = false;
                    }
                }
            }
            finally
            {
                try
                {
                    try { if (!unlocked) NpgsqlConnection.ClearPool(connection); }
                    finally { await connection.DisposeAsync(); }
                }
                finally
                {
                    localKeys.Remove(key, identity);
                    admission.Release();
                    monitorCancellation.Dispose();
                    connectionLost.Dispose();
                }
            }
        }

        private async Task MonitorAsync()
        {
            try
            {
                while (true)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), monitorCancellation.Token);
                    await using var command = new NpgsqlCommand("SELECT 1", connection);
                    await command.ExecuteScalarAsync(monitorCancellation.Token);
                }
            }
            catch (OperationCanceledException) when (monitorCancellation.IsCancellationRequested) { }
            catch (Exception exception) when (exception is NpgsqlException or IOException or InvalidOperationException)
            {
                await connectionLost.CancelAsync();
            }
        }

        private void ConnectionStateChanged(object sender, StateChangeEventArgs args)
        {
            if (args.CurrentState is ConnectionState.Broken or ConnectionState.Closed && !disposed)
                connectionLost.Cancel();
        }
    }
}
