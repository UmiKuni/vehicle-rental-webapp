using CarRental.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;

namespace CarRental.BuildingBlocks.Tests;

public class EventOutboxExtensionsTests
{
    private sealed record TestEvent(Guid EventId, DateTimeOffset OccurredAt, string Name) : IIntegrationEvent;

    private sealed class StubDbContext : DbContext
    {
        public int SaveChangesCalls { get; private set; }
        public Exception? ThrowOnSave { get; set; }
        public List<string> Log { get; } = [];

        public StubDbContext() : base(new DbContextOptionsBuilder<StubDbContext>().Options)
        {
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveChangesCalls++;
            Log.Add("save");
            if (ThrowOnSave is not null)
                throw ThrowOnSave;

            return Task.FromResult(1);
        }
    }

    private sealed class FakeTransactionalOutbox : ITransactionalOutbox
    {
        public int SaveAndPublishCalls { get; private set; }
        public DbContext? CapturedDbContext { get; private set; }
        public IReadOnlyCollection<IIntegrationEvent>? CapturedEvents { get; private set; }
        public CancellationToken CapturedCancellationToken { get; private set; }

        public Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
            where TEvent : class, IIntegrationEvent =>
            throw new InvalidOperationException("Should delegate to SaveChangesAndPublishAsync on ITransactionalOutbox.");

        public Task PublishRangeAsync(IEnumerable<IIntegrationEvent> integrationEvents, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Should delegate to SaveChangesAndPublishAsync on ITransactionalOutbox.");

        public Task SaveChangesAndPublishAsync(
            DbContext dbContext,
            IReadOnlyCollection<IIntegrationEvent> integrationEvents,
            CancellationToken cancellationToken = default)
        {
            SaveAndPublishCalls++;
            CapturedDbContext = dbContext;
            CapturedEvents = integrationEvents;
            CapturedCancellationToken = cancellationToken;
            return Task.CompletedTask;
        }
    }

    private sealed class FakePlainOutbox(List<string> log) : IEventOutbox
    {
        public List<object> PublishedSingle { get; } = [];
        public List<Type> PublishedGenericTypes { get; } = [];
        public List<IReadOnlyList<IIntegrationEvent>> PublishedRanges { get; } = [];

        public Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
            where TEvent : class, IIntegrationEvent
        {
            log.Add($"publish:{typeof(TEvent).Name}");
            PublishedGenericTypes.Add(typeof(TEvent));
            PublishedSingle.Add(integrationEvent);
            return Task.CompletedTask;
        }

        public Task PublishRangeAsync(IEnumerable<IIntegrationEvent> integrationEvents, CancellationToken cancellationToken = default)
        {
            var list = integrationEvents.ToList();
            log.Add($"publishRange:{list.Count}");
            PublishedRanges.Add(list);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task SaveChangesAndPublishAsync_WithTransactionalOutbox_DelegatesDirectly()
    {
        var outbox = new FakeTransactionalOutbox();
        using var db = new StubDbContext();
        var evt = new TestEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, "single");
        using var cts = new CancellationTokenSource();

        await outbox.SaveChangesAndPublishAsync(db, evt, cts.Token);

        outbox.SaveAndPublishCalls.Should().Be(1);
        outbox.CapturedDbContext.Should().BeSameAs(db);
        outbox.CapturedEvents.Should().ContainSingle().Which.Should().BeSameAs(evt);
        outbox.CapturedCancellationToken.Should().Be(cts.Token);
        db.SaveChangesCalls.Should().Be(0);
    }

    [Fact]
    public async Task SaveChangesAndPublishRangeAsync_WithTransactionalOutbox_DelegatesDirectly()
    {
        var outbox = new FakeTransactionalOutbox();
        using var db = new StubDbContext();
        IIntegrationEvent[] events =
        [
            new TestEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, "a"),
            new TestEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, "b")
        ];
        using var cts = new CancellationTokenSource();

        await outbox.SaveChangesAndPublishRangeAsync(db, events, cts.Token);

        outbox.SaveAndPublishCalls.Should().Be(1);
        outbox.CapturedDbContext.Should().BeSameAs(db);
        outbox.CapturedEvents.Should().BeEquivalentTo(events);
        outbox.CapturedCancellationToken.Should().Be(cts.Token);
        db.SaveChangesCalls.Should().Be(0);
    }

    [Fact]
    public async Task SaveChangesAndPublishAsync_WithPlainOutbox_SavesThenPublishesConcreteType()
    {
        using var db = new StubDbContext();
        var outbox = new FakePlainOutbox(db.Log);
        var evt = new TestEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, "fallback");

        await outbox.SaveChangesAndPublishAsync(db, evt);

        db.Log.Should().Equal("save", "publish:TestEvent");
        outbox.PublishedGenericTypes.Should().Equal(typeof(TestEvent));
        outbox.PublishedSingle.Should().ContainSingle().Which.Should().BeSameAs(evt);
    }

    [Fact]
    public async Task SaveChangesAndPublishAsync_WithPlainOutbox_WhenSaveThrows_DoesNotPublish()
    {
        using var db = new StubDbContext { ThrowOnSave = new DbUpdateConcurrencyException("conflict") };
        var outbox = new FakePlainOutbox(db.Log);
        var evt = new TestEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, "fail");

        var act = () => outbox.SaveChangesAndPublishAsync(db, evt);

        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
        db.Log.Should().Equal("save");
        outbox.PublishedSingle.Should().BeEmpty();
    }

    [Fact]
    public async Task SaveChangesAndPublishRangeAsync_WithPlainOutbox_EmptyCollection_SavesOnly()
    {
        using var db = new StubDbContext();
        var outbox = new FakePlainOutbox(db.Log);

        await outbox.SaveChangesAndPublishRangeAsync(db, []);

        db.Log.Should().Equal("save");
        outbox.PublishedRanges.Should().BeEmpty();
    }

    [Fact]
    public async Task SaveChangesAndPublishRangeAsync_WithPlainOutbox_SavesThenPublishesRange()
    {
        using var db = new StubDbContext();
        var outbox = new FakePlainOutbox(db.Log);
        IIntegrationEvent[] events =
        [
            new TestEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, "x"),
            new TestEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, "y")
        ];

        await outbox.SaveChangesAndPublishRangeAsync(db, events);

        db.Log.Should().Equal("save", "publishRange:2");
        outbox.PublishedRanges.Should().ContainSingle();
    }
}
