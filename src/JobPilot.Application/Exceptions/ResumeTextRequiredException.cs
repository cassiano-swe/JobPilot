namespace JobPilot.Application.Exceptions;

public sealed class ResumeTextRequiredException(string message = "The resume must contain actionable text.") : Exception(message);
