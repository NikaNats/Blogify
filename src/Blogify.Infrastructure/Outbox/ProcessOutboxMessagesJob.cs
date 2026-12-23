using System.Text.Json;
using Blogify.Application.Abstractions.Clock;
using Blogify.Domain.Abstractions;
using Blogify.Infrastructure.Serialization;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using Blogify.Application.Abstractions.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace Blogify.Infrastructure.Outbox;

[DisallowConcurrentExecution]
internal sealed class ProcessOutboxMessagesJob(
    IOutboxDataAccess dataAccess,
    IServiceScopeFactory scopeFactory,
    IDateTimeProvider dateTimeProvider,
    IOptions<OutboxOptions> outboxOptions,
    ILogger<ProcessOutboxMessagesJob> logger) : IJob
{
    private readonly OutboxOptions _outboxOptions = outboxOptions.Value;
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromHours(1);
    private readonly string _workerId = $"{Environment.MachineName}-{Guid.NewGuid():N}";

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        logger.LogDebug("Beginning to process outbox messages for worker {WorkerId}", _workerId);

        var lockDuration = TimeSpan.FromMinutes(5);
        var outboxMessages = await dataAccess.ClaimPendingAsync(_outboxOptions.BatchSize, dateTimeProvider.UtcNow, _outboxOptions.MaxAttempts, lockDuration, _workerId, cancellationToken);

        if (!outboxMessages.Any())
        {
            logger.LogInformation("No pending outbox messages found for worker {WorkerId}", _workerId);
            return;
        }

        logger.LogInformation("Worker {WorkerId} claimed {MessageCount} messages to process.", _workerId, outboxMessages.Count);

        foreach (var message in outboxMessages)
        {
            Exception? exception = null;
            IDomainEvent? domainEvent = null;
            try
            {
                domainEvent = JsonSerializer.Deserialize<IDomainEvent>(message.Content, DomainEventSerializer.Options);
                if (domainEvent is null)
                {
                    throw new JsonException($"Failed to deserialize domain event of type '{message.Type}' with ID '{message.Id}'.");
                }
                await PublishAsync(domainEvent, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Shutting down is not a failed attempt; the message is claimed again once its lock expires.
                return;
            }
            catch (Exception ex)
            {
                exception = ex;
                logger.LogError(ex, "Exception while processing outbox message {MessageId} (Attempt {Attempt}) by worker {WorkerId}", message.Id, message.Attempts + 1, _workerId);
            }
            await UpdateOutboxMessageAsync(message, domainEvent, exception, cancellationToken);
        }

        logger.LogInformation("Worker {WorkerId} completed processing a batch of outbox messages.", _workerId);
    }

    // One scope per message: with a shared DbContext, changes left behind by a failed handler would be saved by the next.
    private async Task PublishAsync(INotification notification, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IPublisher>().Publish(notification, ct);
    }

    private async Task UpdateOutboxMessageAsync(OutboxMessageRecord message, IDomainEvent? domainEvent, Exception? exception, CancellationToken ct)
    {
        if (exception is null)
        {
            await dataAccess.MarkSuccessAsync(message.Id, dateTimeProvider.UtcNow, _workerId, ct);
            return;
        }

        var newAttempts = message.Attempts + 1;
        if (newAttempts >= _outboxOptions.MaxAttempts)
        {
            try
            {
                if (domainEvent is not null)
                    await PublishAsync(new DomainEventAbandonedNotification(domainEvent), ct);
            }
            catch (Exception ex)
            {
                // Without compensation the owner would stay stuck, so keep the message and try again after the lock.
                logger.LogError(ex, "Could not compensate for abandoned outbox message {MessageId}", message.Id);
                return;
            }

            await dataAccess.MarkPoisonAsync(message.Id, newAttempts, dateTimeProvider.UtcNow, $"Poison message after {newAttempts} attempts: {exception}", _workerId, ct);
            return;
        }

        // 2s, 4s, 8s, ... capped at one hour.
        var nextRetryDelay = TimeSpan.FromSeconds(Math.Min(Math.Pow(2, newAttempts), MaxRetryDelay.TotalSeconds));
        await dataAccess.MarkRetryAsync(message.Id, newAttempts, dateTimeProvider.UtcNow.Add(nextRetryDelay), exception.ToString(), _workerId, ct);
    }
}