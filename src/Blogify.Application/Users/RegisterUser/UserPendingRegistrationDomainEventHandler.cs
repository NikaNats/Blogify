using Blogify.Application.Abstractions.Authentication;
using Blogify.Application.Abstractions.Cryptography;
using Blogify.Domain.Abstractions;
using Blogify.Domain.Users;
using Blogify.Domain.Users.Events;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Blogify.Application.Users.RegisterUser;

internal sealed class UserPendingRegistrationDomainEventHandler(
    IAuthenticationService authenticationService,
    IUserRepository userRepository,
    IUnitOfWork unitOfWork,
    ISecretProtector secretProtector,
    ILogger<UserPendingRegistrationDomainEventHandler> logger)
    : INotificationHandler<UserPendingRegistrationDomainEvent>
{
    public async Task Handle(UserPendingRegistrationDomainEvent notification, CancellationToken cancellationToken)
    {
        // Load tracked user entity
        var user = await userRepository.GetByIdAsync(notification.UserId, cancellationToken);
        if (user is null)
        {
            logger.LogWarning("Pending registration user {UserId} not found", notification.UserId);
            return; // swallow - message marked success to avoid endless retries on missing user
        }

        if (user.Status == UserStatus.Active)
        {
            logger.LogDebug("User {UserId} already active. Skipping external provisioning.", user.Id);
            return;
        }

        try
        {
            var password = secretProtector.Unprotect(notification.Password);

            var identityId = await RegisterOrAdoptAsync(user, password, cancellationToken);
            user.Activate(identityId);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            logger.LogInformation("User {UserId} external identity provisioned and activated", user.Id);
        }
        catch (Exception ex) when (ex is IdentityAlreadyExistsException or IdentityRejectedException)
        {
            // Permanent failure: retrying cannot succeed and would leave the user stranded as Pending.
            logger.LogError(ex, "Identity provider permanently refused user {UserId}. Marking registration as failed.", user.Id);
            user.MarkRegistrationFailed();
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // Rethrow with additional context so the outbox processor can log & retry.
            logger.LogError(ex, "Failed external provisioning for user {UserId}. Will retry.", user.Id);
            throw new InvalidOperationException($"Failed to provision external identity for user {user.Id}", ex);
        }
    }

    // The outbox delivers at least once: an earlier attempt may have created the identity and then crashed before the
    // user was activated. That retry sees a conflict with its own identity, which must be adopted, not treated as failure.
    private async Task<string> RegisterOrAdoptAsync(User user, string password, CancellationToken cancellationToken)
    {
        try
        {
            return await authenticationService.RegisterAsync(user, password, cancellationToken);
        }
        catch (IdentityAlreadyExistsException)
        {
            var identityId = await authenticationService.FindIdentityByCredentialsAsync(
                user.Email.Address, password, cancellationToken);
            if (identityId is null) throw;

            logger.LogWarning("Adopted the identity a previous attempt created for user {UserId}", user.Id);
            return identityId;
        }
    }
}
