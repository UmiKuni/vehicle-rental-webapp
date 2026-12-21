using System.Diagnostics;
using System.Reflection;
using CarRental.Api.Infrastructure.Redis;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace CarRental.IntegrationTests.Infrastructure;

public sealed class RedisCircuitBreakerTests
{
    [Fact]
    public async Task ExecuteAsync_ShouldStayClosedBelowThreshold_AndResetFailuresOnSuccess()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        using var breaker = CreateBreaker(clock, failureThreshold: 3, breakDurationSeconds: 15);

        await FailRedisAsync(breaker);
        await FailRedisAsync(breaker);
        breaker.State.Should().Be(RedisCircuitState.Closed);

        // A single success resets the consecutive failure counter.
        var ok = await breaker.ExecuteAsync(() => Task.FromResult("ok"), () => "fallback");
        ok.Should().Be("ok");
        breaker.State.Should().Be(RedisCircuitState.Closed);

        await FailRedisAsync(breaker);
        await FailRedisAsync(breaker);
        breaker.State.Should().Be(RedisCircuitState.Closed);

        await FailRedisAsync(breaker);
        breaker.State.Should().Be(RedisCircuitState.Open);
    }

    [Fact]
    public async Task ExecuteAsync_WhenOpen_ShouldReturnFallbackImmediatelyWithoutCallingAction()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        using var breaker = CreateBreaker(clock, failureThreshold: 2, breakDurationSeconds: 15);

        await FailTimeoutAsync(breaker);
        await FailRedisAsync(breaker);
        breaker.State.Should().Be(RedisCircuitState.Open);

        var invoked = 0;
        var failureCallbacks = 0;
        var result = await breaker.ExecuteAsync(
            () =>
            {
                invoked++;
                return Task.FromResult("live");
            },
            () => "fallback",
            _ => failureCallbacks++);

        result.Should().Be("fallback");
        invoked.Should().Be(0);
        failureCallbacks.Should().Be(0);
    }

    [Fact]
    public async Task ExecuteAsync_AfterBreakDuration_ShouldAllowSingleHalfOpenProbe_AndBlockConcurrentCallers()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        using var breaker = CreateBreaker(clock, failureThreshold: 2, breakDurationSeconds: 15);

        await FailRedisAsync(breaker);
        await FailRedisAsync(breaker);
        breaker.State.Should().Be(RedisCircuitState.Open);

        clock.Advance(TimeSpan.FromSeconds(15));

        var probeEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseProbe = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        var probeTask = breaker.ExecuteAsync(
            async () =>
            {
                probeEntered.SetResult();
                return await releaseProbe.Task;
            },
            () => "probe-fallback");

        await probeEntered.Task;
        breaker.State.Should().Be(RedisCircuitState.HalfOpen);

        var concurrentInvoked = 0;
        var concurrentResult = await breaker.ExecuteAsync(
            () =>
            {
                concurrentInvoked++;
                return Task.FromResult("concurrent-live");
            },
            () => "concurrent-fallback");

        concurrentResult.Should().Be("concurrent-fallback");
        concurrentInvoked.Should().Be(0);

        releaseProbe.SetResult("probe-ok");
        (await probeTask).Should().Be("probe-ok");
        breaker.State.Should().Be(RedisCircuitState.Closed);
    }

    [Fact]
    public async Task ExecuteAsync_WhenHalfOpenProbeFails_ShouldReopenForFullBreakDuration()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        using var breaker = CreateBreaker(clock, failureThreshold: 2, breakDurationSeconds: 15);

        await FailRedisAsync(breaker);
        await FailRedisAsync(breaker);
        breaker.State.Should().Be(RedisCircuitState.Open);

        clock.Advance(TimeSpan.FromSeconds(15));

        var probeResult = await breaker.ExecuteAsync<string>(
            () => throw new RedisException("Still down"),
            () => "fallback");

        probeResult.Should().Be("fallback");
        breaker.State.Should().Be(RedisCircuitState.Open);

        // Not enough time elapsed since re-open; action must not run.
        clock.Advance(TimeSpan.FromSeconds(14));
        var invoked = 0;
        var blocked = await breaker.ExecuteAsync(
            () =>
            {
                invoked++;
                return Task.FromResult("live");
            },
            () => "fallback");

        blocked.Should().Be("fallback");
        invoked.Should().Be(0);

        clock.Advance(TimeSpan.FromSeconds(1));
        var recovered = await breaker.ExecuteAsync(() => Task.FromResult("live"), () => "fallback");
        recovered.Should().Be("live");
        breaker.State.Should().Be(RedisCircuitState.Closed);
    }

    [Fact]
    public async Task ExecuteAsync_WhenHalfOpenProbeIsCancelled_ShouldReleaseProbeSlot()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        using var breaker = CreateBreaker(clock, failureThreshold: 2, breakDurationSeconds: 15);

        await FailRedisAsync(breaker);
        await FailRedisAsync(breaker);
        breaker.State.Should().Be(RedisCircuitState.Open);

        clock.Advance(TimeSpan.FromSeconds(15));

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => breaker.ExecuteAsync<string>(
            () => Task.FromCanceled<string>(cts.Token),
            () => "fallback");

        await act.Should().ThrowAsync<OperationCanceledException>();
        breaker.State.Should().Be(RedisCircuitState.HalfOpen);

        // Next caller must be able to run the HalfOpen probe instead of deadlocking.
        var recovered = await breaker.ExecuteAsync(() => Task.FromResult("recovered"), () => "fallback");
        recovered.Should().Be("recovered");
        breaker.State.Should().Be(RedisCircuitState.Closed);
    }

    [Fact]
    public async Task ExecuteAsync_WhenNonRedisExceptionThrown_ShouldPropagateWithoutTrippingOrLeakingProbe()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        using var breaker = CreateBreaker(clock, failureThreshold: 1, breakDurationSeconds: 15);

        var closedAct = () => breaker.ExecuteAsync<string>(
            () => throw new InvalidOperationException("Serialization bug"),
            () => "fallback");

        await closedAct.Should().ThrowAsync<InvalidOperationException>();
        breaker.State.Should().Be(RedisCircuitState.Closed);

        await FailRedisAsync(breaker);
        breaker.State.Should().Be(RedisCircuitState.Open);

        clock.Advance(TimeSpan.FromSeconds(15));
        var halfOpenAct = () => breaker.ExecuteAsync<string>(
            () => throw new InvalidOperationException("Serialization bug in half-open"),
            () => "fallback");

        await halfOpenAct.Should().ThrowAsync<InvalidOperationException>();
        breaker.State.Should().Be(RedisCircuitState.HalfOpen);

        var recovered = await breaker.ExecuteAsync(() => Task.FromResult("ok"), () => "fallback");
        recovered.Should().Be("ok");
        breaker.State.Should().Be(RedisCircuitState.Closed);
    }

    [Fact]
    public void RedisOptionsValidator_ShouldValidateTimeoutBackoffAndCircuitBreakerSettings()
    {
        var validator = new RedisOptionsValidator();

        validator.Validate(null, new RedisOptions()).Succeeded.Should().BeTrue();
        validator.Validate(null, new RedisOptions { ConnectTimeoutMs = 0 }).Succeeded.Should().BeFalse();
        validator.Validate(null, new RedisOptions { OperationTimeoutMs = 0 }).Succeeded.Should().BeFalse();
        validator.Validate(null, new RedisOptions { KeepAliveSeconds = 0 }).Succeeded.Should().BeFalse();
        validator.Validate(null, new RedisOptions { ReconnectDeltaBackOffMs = 0 }).Succeeded.Should().BeFalse();
        validator.Validate(null, new RedisOptions { ReconnectDeltaBackOffMs = 5000, ReconnectMaxBackOffMs = 1000 }).Succeeded.Should().BeFalse();
        validator.Validate(null, new RedisOptions { CircuitBreakerFailureThreshold = 0 }).Succeeded.Should().BeFalse();
        validator.Validate(null, new RedisOptions { CircuitBreakerBreakDurationSeconds = 0 }).Succeeded.Should().BeFalse();
    }

    private static RedisCircuitBreaker CreateBreaker(
        FakeTimeProvider clock,
        int failureThreshold,
        int breakDurationSeconds)
    {
        var options = Options.Create(new RedisOptions
        {
            CircuitBreakerFailureThreshold = failureThreshold,
            CircuitBreakerBreakDurationSeconds = breakDurationSeconds
        });

        return new RedisCircuitBreaker(options, NullLogger<RedisCircuitBreaker>.Instance, clock);
    }

    private static async Task FailRedisAsync(RedisCircuitBreaker breaker)
    {
        var result = await breaker.ExecuteAsync<string>(
            () => throw new RedisException("Redis failure"),
            () => "fallback");
        result.Should().Be("fallback");
    }

    private static async Task FailTimeoutAsync(RedisCircuitBreaker breaker)
    {
        var result = await breaker.ExecuteAsync<string>(
            () => throw new RedisTimeoutException("Redis timeout", CommandStatus.WaitingToBeSent),
            () => "fallback");
        result.Should().Be("fallback");
    }

    [Fact]
    public async Task RecordFailure_WithStaleEpoch_ShouldBeIgnored()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        using var breaker = CreateBreaker(clock, failureThreshold: 1, breakDurationSeconds: 15);

        breaker.TryEnter(out _, out var epoch0).Should().BeTrue();
        await FailRedisAsync(breaker);
        breaker.State.Should().Be(RedisCircuitState.Open);

        clock.Advance(TimeSpan.FromSeconds(15));
        breaker.TryEnter(out var isProbe, out var halfOpenEpoch).Should().BeTrue();
        isProbe.Should().BeTrue();
        halfOpenEpoch.Should().BeGreaterThan(epoch0);
        breaker.State.Should().Be(RedisCircuitState.HalfOpen);

        breaker.RecordFailure(new RedisException("stale"), epoch0);
        breaker.State.Should().Be(RedisCircuitState.HalfOpen);
    }

    [Fact]
    public async Task OnConnectionRestored_WhenOpen_ShouldTransitionToHalfOpen()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        var (mux, raiseRestored) = RestorableMultiplexerProxy.Create();
        var options = Options.Create(new RedisOptions
        {
            CircuitBreakerFailureThreshold = 1,
            CircuitBreakerBreakDurationSeconds = 30
        });
        using var breaker = new RedisCircuitBreaker(options, NullLogger<RedisCircuitBreaker>.Instance, clock, mux);

        await FailRedisAsync(breaker);
        breaker.State.Should().Be(RedisCircuitState.Open);

        raiseRestored();
        breaker.State.Should().Be(RedisCircuitState.HalfOpen);
    }

    public class RestorableMultiplexerProxy : DispatchProxy
    {
        private EventHandler<ConnectionFailedEventArgs>? _connectionRestored;

        public static (IConnectionMultiplexer Multiplexer, Action RaiseRestored) Create()
        {
            var proxy = DispatchProxy.Create<IConnectionMultiplexer, RestorableMultiplexerProxy>();
            var self = (RestorableMultiplexerProxy)(object)proxy;
            var args = new ConnectionFailedEventArgs(
                proxy,
                new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 6379),
                ConnectionType.Interactive,
                ConnectionFailureType.None,
                new RedisConnectionException(ConnectionFailureType.None, "test"),
                "test");
            return (proxy, () => self._connectionRestored?.Invoke(proxy, args));
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == "add_ConnectionRestored" && args is [EventHandler<ConnectionFailedEventArgs> addHandler])
            {
                _connectionRestored += addHandler;
                return null;
            }

            if (targetMethod?.Name == "remove_ConnectionRestored" && args is [EventHandler<ConnectionFailedEventArgs> removeHandler])
            {
                _connectionRestored -= removeHandler;
                return null;
            }

            return null;
        }
    }

    private sealed class FakeTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public override long GetTimestamp() => Stopwatch.GetTimestamp();

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }
}
