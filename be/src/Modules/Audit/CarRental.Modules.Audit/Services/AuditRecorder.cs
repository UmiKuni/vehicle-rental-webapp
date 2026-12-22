using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using CarRental.Modules.Audit.Contracts;
using CarRental.Modules.Audit.Contracts.Commands;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Wolverine;

namespace CarRental.Modules.Audit.Services;

/// <summary>
/// Scoped audit recorder that captures execution context (actor, IP, timestamp)
/// and publishes immutable audit entries through the Wolverine transactional outbox.
/// </summary>
public sealed class AuditRecorder : IAuditRecorder
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IMessageBus _bus;
    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AuditRecorder> _logger;

    public AuditRecorder(
        IMessageBus bus,
        TimeProvider timeProvider,
        ILogger<AuditRecorder> logger,
        IHttpContextAccessor? httpContextAccessor = null)
    {
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _httpContextAccessor = httpContextAccessor;
    }

    public async Task RecordAsync(
        string action,
        string entityName,
        string entityId,
        object? beforeState = null,
        object? afterState = null,
        Guid? actorId = null,
        string? ipAddress = null,
        Guid? eventId = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("Action must not be empty.", nameof(action));
        if (string.IsNullOrWhiteSpace(entityName))
            throw new ArgumentException("Entity name must not be empty.", nameof(entityName));
        if (string.IsNullOrWhiteSpace(entityId))
            throw new ArgumentException("Entity ID must not be empty.", nameof(entityId));

        var resolvedActorId = ResolveActorId(actorId);
        var resolvedIpAddress = ResolveIpAddress(ipAddress);
        var timestamp = _timeProvider.GetUtcNow();
        var entryEventId = eventId ?? Guid.NewGuid();

        var beforeStateJson = SerializeState(beforeState);
        var afterStateJson = SerializeState(afterState);

        var command = new RecordAuditEntry(
            entryEventId,
            timestamp,
            resolvedActorId,
            resolvedIpAddress,
            action,
            entityName,
            entityId,
            beforeStateJson,
            afterStateJson);

        try
        {
            await _bus.PublishAsync(command);
            _logger.LogInformation(
                "Dispatched audit entry {EventId} for action {Action} on {EntityName}:{EntityId} by actor {ActorId}",
                entryEventId, action, entityName, entityId, resolvedActorId);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to dispatch audit entry {EventId} for action {Action} on {EntityName}:{EntityId} by actor {ActorId}",
                entryEventId, action, entityName, entityId, resolvedActorId);
            throw;
        }
    }

    private Guid ResolveActorId(Guid? actorId)
    {
        if (actorId.HasValue && actorId.Value != Guid.Empty)
        {
            return actorId.Value;
        }

        var httpContext = _httpContextAccessor?.HttpContext;
        var claim = httpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (Guid.TryParse(claim, out var parsedId) && parsedId != Guid.Empty)
        {
            return parsedId;
        }

        throw new UnauthorizedAccessException("Audit recording requires an authenticated actor identifier.");
    }

    private string ResolveIpAddress(string? ipAddress)
    {
        var candidate = !string.IsNullOrWhiteSpace(ipAddress)
            ? ipAddress.Trim()
            : _httpContextAccessor?.HttpContext?.Connection.RemoteIpAddress?.ToString();

        return NormalizeValidatedIp(candidate);
    }

    private static string NormalizeValidatedIp(string? candidate)
    {
        if (!string.IsNullOrWhiteSpace(candidate))
        {
            var trimmed = candidate.Trim();
            if (trimmed.Length <= 64 && IPAddress.TryParse(trimmed, out var parsed))
            {
                var normalized = parsed.ToString();
                if (normalized.Length <= 64)
                {
                    return normalized;
                }
            }
        }

        return "0.0.0.0";
    }

    private static string? SerializeState(object? state)
    {
        if (state is null)
            return null;

        if (state is string str)
        {
            if (string.IsNullOrWhiteSpace(str))
                return null;

            var trimmed = str.Trim();
            try
            {
                using var _ = JsonDocument.Parse(trimmed);
                return trimmed;
            }
            catch (JsonException)
            {
                return JsonSerializer.Serialize(trimmed, JsonOptions);
            }
        }

        return JsonSerializer.Serialize(state, JsonOptions);
    }
}
