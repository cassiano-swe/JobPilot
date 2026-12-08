using SuperApp.Application.Abstractions.Persistence;
using SuperApp.Application.Abstractions.Security;
using SuperApp.Application.Exceptions;
using SuperApp.Domain.Entities;
using FluentValidation;

namespace SuperApp.Application.UseCases.Users.LoginUser;

public sealed class LoginUserHandler(
    LoginUserValidator validator, IUserRepository repository, IUserPasswordHasher passwordHasher, IAccessTokenIssuer tokenIssuer)
{
    public async Task<LoginUserOutput> HandleAsync(LoginUserInput input, CancellationToken cancellationToken)
    {
        var normalized = new LoginUserInput(input.Email is null ? null : User.NormalizeEmail(input.Email), input.Password);
        await validator.ValidateAndThrowAsync(normalized, cancellationToken);

        var user = await repository.GetByEmailAsync(normalized.Email!, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (user is null)
        {
            passwordHasher.VerifyDummy(normalized.Password!);
            throw new InvalidCredentialsException();
        }

        if (!passwordHasher.Verify(user, normalized.Password!) || !user.Active)
            throw new InvalidCredentialsException();

        cancellationToken.ThrowIfCancellationRequested();
        var token = tokenIssuer.Issue(user.Id);
        return new LoginUserOutput(token.Value, token.ExpiresIn);
    }
}
