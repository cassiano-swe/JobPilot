namespace JobPilot.Application.Abstractions.Security;

public interface IAccessTokenIssuer
{
    AccessToken Issue(Guid userId);
}
