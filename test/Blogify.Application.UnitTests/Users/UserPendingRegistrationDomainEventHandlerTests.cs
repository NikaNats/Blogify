using Blogify.Application.Abstractions.Authentication;
using Blogify.Application.Abstractions.Cryptography;
using Blogify.Application.Abstractions.Messaging;
using Blogify.Application.Users.RegisterUser;
using Blogify.Domain.Abstractions;
using Blogify.Domain.Users;
using Blogify.Domain.Users.Events;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace Blogify.Application.UnitTests.Users;

public class UserPendingRegistrationDomainEventHandlerTests
{
    private const string Password = "password123";
    private readonly IAuthenticationService _authentication = Substitute.For<IAuthenticationService>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly User _user = User.Create(
        FirstName.Create("John").Value, LastName.Create("Doe").Value, Email.Create("john@example.com").Value).Value;
    private readonly UserPendingRegistrationDomainEvent _event;
    private readonly UserPendingRegistrationDomainEventHandler _handler;

    public UserPendingRegistrationDomainEventHandlerTests()
    {
        var protector = Substitute.For<ISecretProtector>();
        protector.Unprotect(Arg.Any<string>()).Returns(Password);
        _users.GetByIdAsync(_user.Id, Arg.Any<CancellationToken>()).Returns(_user);
        _event = new UserPendingRegistrationDomainEvent(_user.Id, "john@example.com", "John", "Doe", "protected");
        _handler = new UserPendingRegistrationDomainEventHandler(_authentication, _users, _unitOfWork, protector,
            NullLogger<UserPendingRegistrationDomainEventHandler>.Instance);
    }

    private void RegisterThrows(Exception exception) =>
        _authentication.RegisterAsync(_user, Password, Arg.Any<CancellationToken>()).ThrowsAsync(exception);

    [Fact]
    public async Task Redelivery_after_a_crash_adopts_the_identity_it_already_created()
    {
        RegisterThrows(new IdentityAlreadyExistsException("exists"));
        _authentication.FindIdentityByCredentialsAsync("john@example.com", Password, Arg.Any<CancellationToken>())
            .Returns("identity-1");

        await _handler.Handle(_event, CancellationToken.None);

        _user.Status.ShouldBe(UserStatus.Active);
        _user.IdentityId.ShouldBe("identity-1");
    }

    [Fact]
    public async Task Identity_owned_by_someone_else_fails_the_registration()
    {
        RegisterThrows(new IdentityAlreadyExistsException("exists"));
        _authentication.FindIdentityByCredentialsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((string?)null);

        await _handler.Handle(_event, CancellationToken.None);

        _user.Status.ShouldBe(UserStatus.Failed);
        _user.IdentityId.ShouldBeNull();
    }

    [Fact]
    public async Task Rejected_registration_data_fails_without_retrying()
    {
        RegisterThrows(new IdentityRejectedException("policy"));

        await _handler.Handle(_event, CancellationToken.None);

        _user.Status.ShouldBe(UserStatus.Failed);
    }

    [Fact]
    public async Task Outage_is_rethrown_so_the_outbox_retries()
    {
        RegisterThrows(new HttpRequestException("down"));

        await Should.ThrowAsync<InvalidOperationException>(() => _handler.Handle(_event, CancellationToken.None));

        _user.Status.ShouldBe(UserStatus.Pending);
    }

    [Fact]
    public async Task Abandoned_registration_releases_the_email()
    {
        var handler = new RegistrationAbandonedHandler(_users, _unitOfWork,
            NullLogger<RegistrationAbandonedHandler>.Instance);

        await handler.Handle(new DomainEventAbandonedNotification(_event), CancellationToken.None);

        _user.Status.ShouldBe(UserStatus.Failed);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }
}
