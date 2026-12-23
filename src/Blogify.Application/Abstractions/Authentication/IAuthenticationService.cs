using Blogify.Domain.Users;

namespace Blogify.Application.Abstractions.Authentication;

public interface IAuthenticationService
{
    Task<string> RegisterAsync(
        User user,
        string password,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Returns the id of an existing identity only when the given credentials open it, which proves it belongs to
    ///     the person registering. Returns null when they do not; throws when the provider cannot be reached.
    /// </summary>
    Task<string?> FindIdentityByCredentialsAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default);

    Task DeleteIdentityAsync(
        string identityId,
        CancellationToken cancellationToken = default);
}