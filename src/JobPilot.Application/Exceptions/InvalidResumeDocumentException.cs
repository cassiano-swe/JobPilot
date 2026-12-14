namespace JobPilot.Application.Exceptions;

public sealed class InvalidResumeDocumentException(string message = "The uploaded file is not a supported PDF document.") : Exception(message);
