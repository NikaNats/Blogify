using Blogify.Domain.Abstractions;
using MediatR;

namespace Blogify.Application.Abstractions.Messaging;

/// <summary>Published when a domain event has exhausted its retries, so its owner can compensate.</summary>
public sealed record DomainEventAbandonedNotification(IDomainEvent DomainEvent) : INotification;
