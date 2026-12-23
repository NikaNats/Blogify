using System.Text.Json;
using Blogify.Application.Abstractions.Clock;
using Blogify.Application.Exceptions;
using Blogify.Domain.Abstractions;
using Blogify.Infrastructure.Outbox;
using Blogify.Infrastructure.Serialization;
using Microsoft.EntityFrameworkCore;

namespace Blogify.Infrastructure;

public sealed class ApplicationDbContext(
    DbContextOptions options,
    IDateTimeProvider dateTimeProvider)
    : DbContext(options), IUnitOfWork
{
    // Serialization options centralized in DomainEventSerializer

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            AddDomainEventsAsOutboxMessages();

            var result = await base.SaveChangesAsync(cancellationToken);

            return result;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("Concurrency exception occurred.", ex);
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);

        base.OnModelCreating(modelBuilder);

        // Optimistic concurrency on PostgreSQL's xmin system column: two requests that read the same row can no longer
        // silently overwrite each other; the later one gets a ConcurrencyException (409).
        foreach (var entityType in modelBuilder.Model.GetEntityTypes()
                     .Where(type => typeof(AuditableEntity).IsAssignableFrom(type.ClrType)).ToList())
            modelBuilder.Entity(entityType.ClrType).Property<uint>("xmin").IsRowVersion();
    }

    private void AddDomainEventsAsOutboxMessages()
    {
        var outboxMessages = ChangeTracker
            .Entries<Entity>()
            .Select(entry => entry.Entity)
            .SelectMany(entity =>
            {
                // Snapshot first: DomainEvents is a live read-only view, so clearing
                // before materializing would silently drop every event.
                var domainEvents = entity.DomainEvents.ToList();

                entity.ClearDomainEvents();

                return domainEvents;
            })
            .Select(domainEvent => new OutboxMessage(
                Guid.NewGuid(),
                dateTimeProvider.UtcNow,
                domainEvent.GetType().Name,
                JsonSerializer.Serialize(domainEvent, typeof(IDomainEvent), DomainEventSerializer.Options)))
            .ToList();

        AddRange(outboxMessages);
    }
}