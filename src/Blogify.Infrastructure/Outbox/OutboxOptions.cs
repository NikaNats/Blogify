namespace Blogify.Infrastructure.Outbox;

/// <summary>Bound from the <c>Outbox</c> configuration section. Defaults are production values.</summary>
public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    public int IntervalInSeconds { get; init; } = 10;

    public int BatchSize { get; init; } = 10;

    /// <summary>
    ///     Deliveries before a message is abandoned. With the capped exponential backoff, 20 attempts ride out an
    ///     outage of roughly nine hours.
    /// </summary>
    public int MaxAttempts { get; init; } = 20;

    /// <summary>How long processed messages are kept before the cleanup job deletes them.</summary>
    public int RetentionDays { get; init; } = 7;

    internal bool IsValid() => IntervalInSeconds > 0 && BatchSize > 0 && MaxAttempts > 0 && RetentionDays > 0;
}
