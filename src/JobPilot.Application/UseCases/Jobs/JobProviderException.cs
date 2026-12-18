namespace JobPilot.Application.UseCases.Jobs;

public sealed class JobProviderException : Exception
{
    public JobProviderException() : base("The job provider could not complete the request.") { }
}
