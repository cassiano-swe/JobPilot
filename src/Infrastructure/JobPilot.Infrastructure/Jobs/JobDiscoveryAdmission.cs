using JobPilot.Application.UseCases.Jobs;

namespace JobPilot.Infrastructure.Jobs;

internal sealed class JobDiscoveryAdmission
{
    private readonly object sync = new();
    private readonly LinkedList<TaskCompletionSource> manual = new();
    private readonly LinkedList<TaskCompletionSource> scheduled = new();
    private int active;

    public async Task AcquireAsync(bool isScheduled, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TaskCompletionSource waiter;
        var queue = isScheduled ? scheduled : manual;
        lock (sync)
        {
            if (active < 2 && scheduled.Count == 0 && manual.Count == 0)
            {
                active++;
                return;
            }
            if (!isScheduled && manual.Count >= 32) throw new JobDiscoveryCapacityException();
            waiter = new(TaskCreationOptions.RunContinuationsAsynchronously);
            queue.AddLast(waiter);
        }

        try { await waiter.Task.WaitAsync(cancellationToken); }
        catch (OperationCanceledException)
        {
            bool granted;
            lock (sync) granted = !queue.Remove(waiter);
            if (granted) Release();
            throw;
        }
    }

    public void Release()
    {
        lock (sync)
        {
            var queue = scheduled.Count > 0 ? scheduled : manual;
            if (queue.First is { } first)
            {
                queue.RemoveFirst();
                first.Value.SetResult();
            }
            else active--;
        }
    }
}
