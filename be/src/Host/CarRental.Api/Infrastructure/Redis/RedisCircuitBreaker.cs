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

    public bool TryEnter(out bool isHalfOpenProbe)
    {
        lock (_gate)
        {
            switch (_state)
            {
                case RedisCircuitState.Closed:
                    isHalfOpenProbe = false;
                    return true;

                case RedisCircuitState.Open:
                    if (_clock.GetUtcNow() >= _openedUntilUtc)
                    {
                        _state = RedisCircuitState.HalfOpen;
                        _halfOpenProbeInFlight = true;
                        isHalfOpenProbe = true;
                        _logger.LogInformation("Redis circuit breaker transitioning to HalfOpen to probe connection.");
                        return true;
                    }

                    isHalfOpenProbe = false;
                    return false;

                case RedisCircuitState.HalfOpen:
                    if (_halfOpenProbeInFlight)
                    {
                        isHalfOpenProbe = false;
                        return false;
                    }

                    _halfOpenProbeInFlight = true;
                    isHalfOpenProbe = true;
                    return true;

                default:
                    isHalfOpenProbe = false;
                    return false;
            }
        }
    }

    public void RecordSuccess()
    {
        var closedFromNonClosed = false;
        lock (_gate)
        {
            if (_state != RedisCircuitState.Closed || _consecutiveFailures > 0 || _halfOpenProbeInFlight)
            {
                closedFromNonClosed = _state != RedisCircuitState.Closed;
                _state = RedisCircuitState.Closed;
                _consecutiveFailures = 0;
                _halfOpenProbeInFlight = false;
            }
        }

        if (closedFromNonClosed)
        {
            _logger.LogInformation("Redis circuit breaker closed; Redis operations resumed.");
        }
    }

    public void RecordFailure(Exception exception)
    {
        var opened = false;
        var reOpenedFromHalfOpen = false;
        DateTimeOffset openedUntilUtc = default;

        lock (_gate)
        {
            if (_state == RedisCircuitState.HalfOpen)
            {
                _state = RedisCircuitState.Open;
                _halfOpenProbeInFlight = false;
                openedUntilUtc = _clock.GetUtcNow().Add(_breakDuration);
                _openedUntilUtc = openedUntilUtc;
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
        if (!isHalfOpenProbe)
            return;

        lock (_gate)
        {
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

        if (!TryEnter(out var isHalfOpenProbe))
            return fallback();

        var settled = false;
        try
        {
            var result = await action();
            RecordSuccess();
            settled = true;
            return result;
        }
        catch (Exception ex) when (ex is RedisException or RedisTimeoutException)
        {
            RecordFailure(ex);
            settled = true;
            onFailure?.Invoke(ex);
            return fallback();
        }
        finally
        {
            if (!settled)
                RecordCancellation(isHalfOpenProbe);
        }
    }

    public async Task ExecuteAsync(
        Func<Task> action,
        Action<Exception>? onFailure = null)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (!TryEnter(out var isHalfOpenProbe))
            return;

        var settled = false;
        try
        {
            await action();
            RecordSuccess();
            settled = true;
        }
        catch (Exception ex) when (ex is RedisException or RedisTimeoutException)
        {
            RecordFailure(ex);
            settled = true;
            onFailure?.Invoke(ex);
        }
        finally
        {
            if (!settled)
                RecordCancellation(isHalfOpenProbe);
        }
    }

    private void OnConnectionRestored(object? sender, ConnectionFailedEventArgs args)
    {
        if (args.ConnectionType == ConnectionType.Interactive)
        {
            RecordSuccess();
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
