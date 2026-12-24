namespace JobPilot.Application.UseCases.Jobs;

public sealed class JobDiscoveryCapacityException() : Exception("Job discovery capacity is temporarily exhausted.") { }
