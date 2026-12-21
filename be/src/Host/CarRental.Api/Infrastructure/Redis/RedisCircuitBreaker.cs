using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace CarRental.Api.Infrastructure.Redis;

internal enum RedisCircuitState
{
    Closed,
    Open,
    HalfOpen
}

internal sealed class RedisCircuitBreaker : IDisposable
{
    private readonly object _gate = new();
    private readonly ILogger<RedisCircuitBreaker> _logger;
    private readonly TimeProvider _clock;
    private readonly IConnectionMultiplexer? _multiplexer;
    private readonly int _failureThreshold;
    private readonly TimeSpan _breakDuration;

    private RedisCircuitState _state = RedisCircuitState.Closed;
    private int _consecutiveFailures;
    private DateTimeOffset _openedUntilUtc;
    private bool _halfOpenProbeInFlight;
    private long _epoch;

    public RedisCircuitBreaker(
        IOptions<RedisOptions> options,
        ILogger<RedisCircuitBreaker> logger,
        TimeProvider? clock = null,
        IConnectionMultiplexer? multiplexer = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        var opts = options.Value;
        _failureThreshold = Math.Max(1, opts.CircuitBreakerFailureThreshold);
        _breakDuration = TimeSpan.FromSeconds(Math.Max(1, opts.CircuitBreakerBreakDurationSeconds));
        _logger = logger;
        _clock = clock ?? TimeProvider.System;
        _multiplexer = multiplexer;

        if (_multiplexer is not null)
        {
            _multiplexer.ConnectionRestored += OnConnectionRestored;
        }
    }

    public RedisCircuitState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public bool TryEnter(out bool isHalfOpenProbe) =>
        TryEnter(out isHalfOpenProbe, out _);

    public bool TryEnter(out bool isHalfOpenProbe, out long epoch)
    {
        lock (_gate)
        {
            switch (_state)
            {
                case RedisCircuitState.Closed:
                    isHalfOpenProbe = false;
                    epoch = _epoch;
                    return true;

                case RedisCircuitState.Open:
                    if (_clock.GetUtcNow() >= _openedUntilUtc)
                    {
                        _state = RedisCircuitState.HalfOpen;
                        _halfOpenProbeInFlight = true;
                        _epoch++;
                        epoch = _epoch;
                        isHalfOpenProbe = true;
                        _logger.LogInformation("Redis circuit breaker transitioning to HalfOpen to probe connection.");
                        return true;
                    }

                    isHalfOpenProbe = false;
                    epoch = _epoch;
                    return false;

                case RedisCircuitState.HalfOpen:
                    if (_halfOpenProbeInFlight)
                    {
                        isHalfOpenProbe = false;
                        epoch = _epoch;
                        return false;
                    }

                    _halfOpenProbeInFlight = true;
                    isHalfOpenProbe = true;
                    epoch = _epoch;
                    return true;

                default:
                    isHalfOpenProbe = false;
                    epoch = _epoch;
                    return false;
            }
        }
    }

    public void RecordSuccess()
    {
        long epoch;
        lock (_gate)
        {
            epoch = _epoch;
        }

        RecordSuccess(epoch);
    }

    public void RecordSuccess(long epoch)
    {
        var closedFromNonClosed = false;
        lock (_gate)
        {
            if (epoch != _epoch)
                return;

            if (_state != RedisCircuitState.Closed || _consecutiveFailures > 0 || _halfOpenProbeInFlight)
            {
                closedFromNonClosed = _state != RedisCircuitState.Closed;
                _state = RedisCircuitState.Closed;
                _consecutiveFailures = 0;
                _halfOpenProbeInFlight = false;
                if (closedFromNonClosed)
                {
                    _epoch++;
                }
            }
        }

        if (closedFromNonClosed)
        {
            _logger.LogInformation("Redis circuit breaker closed; Redis operations resumed.");
        }
    }

    public void RecordFailure(Exception exception)
    {
        long epoch;
        lock (_gate)
        {
            epoch = _epoch;
        }

        RecordFailure(exception, epoch);
    }

    public void RecordFailure(Exception exception, long epoch)
    {
        var opened = false;
        var reOpenedFromHalfOpen = false;
        DateTimeOffset openedUntilUtc = default;

        lock (_gate)
        {
            if (epoch != _epoch)
                return;

            if (_state == RedisCircuitState.HalfOpen)
            {
                _state = RedisCircuitState.Open;
                _halfOpenProbeInFlight = false;
                openedUntilUtc = _clock.GetUtcNow().Add(_breakDuration);
                _openedUntilUtc = openedUntilUtc;
                _epoch++;
                reOpenedFromHalfOpen = true;
            }
            else if (_state == RedisCircuitState.Closed)
            {
                _consecutiveFailures++;
                if (_consecutiveFailures >= _failureThreshold)
                {
                    _state = RedisCircuitState.Open;
                    openedUntilUtc = _clock.GetUtcNow().Add(_breakDuration);
                    _openedUntilUtc = openedUntilUtc;
                    _epoch++;
                    opened = true;
                }
            }
        }

        if (reOpenedFromHalfOpen)
        {
            _logger.LogWarning(
                exception,
                "Redis HalfOpen probe failed; re-opening circuit breaker until {OpenedUntilUtc}.",
                openedUntilUtc);
        }
        else if (opened)
        {
            _logger.LogWarning(
                exception,
                "Redis circuit breaker opened after {FailureThreshold} consecutive failures; failing open until {OpenedUntilUtc}.",
                _failureThreshold,
                openedUntilUtc);
        }
    }

    public void RecordCancellation(bool isHalfOpenProbe)
    {
        long epoch;
        lock (_gate)
        {
            epoch = _epoch;
        }

        RecordCancellation(isHalfOpenProbe, epoch);
    }

    public void RecordCancellation(bool isHalfOpenProbe, long epoch)
    {
        if (!isHalfOpenProbe)
            return;

        lock (_gate)
        {
            if (epoch != _epoch)
                return;

            if (_state == RedisCircuitState.HalfOpen)
            {
                _halfOpenProbeInFlight = false;
            }
        }
    }

    public async Task<T> ExecuteAsync<T>(
        Func<Task<T>> action,
        Func<T> fallback,
        Action<Exception>? onFailure = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(fallback);

        if (!TryEnter(out var isHalfOpenProbe, out var epoch))
            return fallback();

        var settled = false;
        try
        {
            var result = await action();
            RecordSuccess(epoch);
            settled = true;
            return result;
        }
        catch (Exception ex) when (ex is RedisException or RedisTimeoutException)
        {
            RecordFailure(ex, epoch);
            settled = true;
            onFailure?.Invoke(ex);
            return fallback();
        }
        finally
        {
            if (!settled)
                RecordCancellation(isHalfOpenProbe, epoch);
        }
    }

    public async Task ExecuteAsync(
        Func<Task> action,
        Action<Exception>? onFailure = null)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (!TryEnter(out var isHalfOpenProbe, out var epoch))
            return;

        var settled = false;
        try
        {
            await action();
            RecordSuccess(epoch);
            settled = true;
        }
        catch (Exception ex) when (ex is RedisException or RedisTimeoutException)
        {
            RecordFailure(ex, epoch);
            settled = true;
            onFailure?.Invoke(ex);
        }
        finally
        {
            if (!settled)
                RecordCancellation(isHalfOpenProbe, epoch);
        }
    }

    private void OnConnectionRestored(object? sender, ConnectionFailedEventArgs args)
    {
        if (args.ConnectionType != ConnectionType.Interactive)
            return;

        var movedToHalfOpen = false;
        lock (_gate)
        {
            if (_state == RedisCircuitState.Open)
            {
                _state = RedisCircuitState.HalfOpen;
                _halfOpenProbeInFlight = false;
                _epoch++;
                movedToHalfOpen = true;
            }
        }

        if (movedToHalfOpen)
        {
            _logger.LogInformation("Redis connection restored; transitioning circuit breaker from Open to HalfOpen for probe.");
        }
    }

    public void Dispose()
    {
        if (_multiplexer is not null)
        {
            _multiplexer.ConnectionRestored -= OnConnectionRestored;
        }
    }
}
