namespace JobPilot.Application.Exceptions;

public sealed class LinkedInAlertNoJobsException() : Exception("The supplied alert contains no supported LinkedIn job links.");
