namespace JobPilot.Application.Exceptions;

public sealed class ResourceNotFoundException : Exception
{
    public ResourceNotFoundException() : base("The resource was not found.") { }
}
