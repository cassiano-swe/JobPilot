namespace JobPilot.Application.Exceptions;

public sealed class InvalidLinkedInAlertException(string message = "The supplied LinkedIn alert is invalid or unsupported.") : Exception(message);
