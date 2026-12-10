namespace JobPilot.Application.Exceptions;

public sealed class OptimisticConcurrencyException : Exception
{
    public OptimisticConcurrencyException()
        : base("The resource has been modified by another operation.")
    {
    }
}
