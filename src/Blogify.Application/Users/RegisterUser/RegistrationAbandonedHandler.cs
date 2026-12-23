using Blogify.Application.Abstractions.Messaging;
using Blogify.Domain.Abstractions;
using Blogify.Domain.Users;
using Blogify.Domain.Users.Events;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Blogify.Application.Users.RegisterUser;

/// <summary>Moves a user whose provisioning ran out of retries to Failed, which allows them to register again.</summary>
internal sealed class RegistrationAbandonedHandler(
    IUserRepository userRepository,
    IUnitOfWork unitOfWork,
    ILogger<RegistrationAbandonedHandler> logger)
    : INotificationHandler<DomainEventAbandonedNotification>
{
    public async Task Handle(DomainEventAbandonedNotification notification, CancellationToken cancellationToken)
    {
        if (notification.DomainEvent is not UserPendingRegistrationDomainEvent registration) return;

        var user = await userRepository.GetByIdAsync(registration.UserId, cancellationToken);
        if (user is null || user.Status != UserStatus.Pending) return;

        user.MarkRegistrationFailed();
        await unitOfWork.SaveChangesAsync(cancellationToken);
        logger.LogError("Registration of user {UserId} was abandoned after exhausting its retries", user.Id);
    }
}
