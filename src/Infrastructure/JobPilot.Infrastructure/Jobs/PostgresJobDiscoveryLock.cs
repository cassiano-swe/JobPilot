using System.Data;
using System.Collections.Concurrent;
using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;
using Npgsql;

namespace JobPilot.Infrastructure.Jobs;

public sealed class PostgresJobDiscoveryLock(NpgsqlDataSource source) : IJobDiscoveryLock, IAsyncDisposable
{
    private readonly SemaphoreSlim admission = new(2, 2);
    private readonly ConcurrentDictionary<long, byte> localKeys = new();
    private int waiting;

    public async ValueTask DisposeAsync()
    {
        admission.Dispose();
        await source.DisposeAsync();
    }

    public async Task<IJobDiscoveryLease?> TryAcquireAsync(
        Guid owner,
        string provider,
        string sourceIdentity,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = JobDiscoveryLockKey.Create(owner, provider, sourceIdentity);
        if (!localKeys.TryAdd(key, 0)) return null;
        var acquired = false;
        NpgsqlConnection? connection = null;
        try
        {
            if (!await admission.WaitAsync(0, cancellationToken))
            {
                if (Interlocked.Increment(ref waiting) > 32)
                {
                    Interlocked.Decrement(ref waiting);
                    throw new JobDiscoveryCapacityException();
                }
                try { await admission.WaitAsync(cancellationToken); }
                finally { Interlocked.Decrement(ref waiting); }
            }
            acquired = true;
            connection = await source.OpenConnectionAsync(cancellationToken);
            await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(@key)", connection);
            command.Parameters.AddWithValue("key", key);
            if (await command.ExecuteScalarAsync(cancellationToken) is not true)
            {
                await connection.DisposeAsync();
                admission.Release();
                localKeys.TryRemove(key, out _);
                return null;
            }
            return new Lease(connection, key, admission, localKeys);
        }
        catch
        {
            if (connection is not null) await connection.DisposeAsync();
            if (acquired) admission.Release();
            localKeys.TryRemove(key, out _);
            throw;
        }
    }

    private sealed class Lease : IJobDiscoveryLease
    {
        private readonly NpgsqlConnection connection;
        private readonly long key;
        private readonly SemaphoreSlim admission;
        private readonly ConcurrentDictionary<long, byte> localKeys;
        private readonly CancellationTokenSource monitorCancellation = new();
        private readonly CancellationTokenSource connectionLost = new();
        private readonly Task monitor;
        private bool disposed;

        public Lease(NpgsqlConnection connection, long key, SemaphoreSlim admission, ConcurrentDictionary<long, byte> localKeys)
        {
            this.connection = connection;
            this.key = key;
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
            await monitorCancellation.CancelAsync();
            try { await monitor; }
            catch (OperationCanceledException) when (monitorCancellation.IsCancellationRequested) { }

            var unlocked = false;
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

            if (!unlocked) NpgsqlConnection.ClearPool(connection);
            try { await connection.DisposeAsync(); }
            finally
            {
                admission.Release();
                localKeys.TryRemove(key, out _);
                monitorCancellation.Dispose();
                connectionLost.Dispose();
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
