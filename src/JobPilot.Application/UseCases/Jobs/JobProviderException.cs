namespace JobPilot.Application.UseCases.Jobs;

public sealed class JobProviderException : Exception
{
    public JobProviderException(bool isTransient = false, TimeSpan? retryAfter = null)
        : base("The job provider could not complete the request.")
    {
        IsTransient = isTransient;
        RetryAfter = retryAfter;
    }

    public bool IsTransient { get; }
    public TimeSpan? RetryAfter { get; }
}
