using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Audit.Errors;

namespace CarRental.Modules.Audit.Entities;

/// <summary>
/// Append-only audit log entry capturing administrative and sensitive domain actions
/// for security, compliance, and dispute resolution.
/// </summary>
public sealed class AuditLogEntry : Entity<Guid>
{
    private const int MaxIpLength = 64;
    private const int MaxFieldLength = 128;

    private static readonly Regex EmailRegex = new(
        @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}",
        RegexOptions.Compiled);

    private static readonly Regex DigitRunRegex = new(
        @"(?<!\d)\d{8,12}(?!\d)",
        RegexOptions.Compiled);

    private static readonly string[] SecretFieldKeywords =
    [
        "password",
        "token",
        "secret",
        "apikey",
        "api_key"
    ];

    private static readonly string[] SensitivePiiKeywords =
    [
        "cccd",
        "cmnd",
        "gplx",
        "identity",
        "license",
        "email",
        "phone",
        "taxcode",
        "tax_code",
        "address",
        "fullname",
        "full_name"
    ];

    public DateTimeOffset Timestamp { get; private set; }
    public Guid ActorId { get; private set; }
    public string IpAddress { get; private set; } = string.Empty;
    public string Action { get; private set; } = string.Empty;
    public string EntityName { get; private set; } = string.Empty;
    public string EntityId { get; private set; } = string.Empty;
    public string? BeforeState { get; private set; }
    public string? AfterState { get; private set; }

    private AuditLogEntry()
    {
    }

    private AuditLogEntry(
        Guid id,
        DateTimeOffset timestamp,
        Guid actorId,
        string ipAddress,
        string action,
        string entityName,
        string entityId,
        string? beforeState,
        string? afterState)
    {
        Id = id;
        Timestamp = timestamp;
        ActorId = actorId;
        IpAddress = ipAddress;
        Action = action;
        EntityName = entityName;
        EntityId = entityId;
        BeforeState = beforeState;
        AfterState = afterState;
    }

    /// <summary>
    /// Factory method to record an immutable audit entry.
    /// Invariants: ActorId, Action, EntityName, and EntityId are required.
    /// PII in state snapshots is sanitized.
    /// </summary>
    public static Result<AuditLogEntry> Record(
        Guid id,
        DateTimeOffset timestamp,
        Guid actorId,
        string ipAddress,
        string action,
        string entityName,
        string entityId,
        string? beforeState = null,
        string? afterState = null)
    {
        if (actorId == Guid.Empty)
        {
            return Result.Failure<AuditLogEntry>(AuditErrors.EmptyActorId);
        }

        if (id == Guid.Empty)
        {
            return Result.Failure<AuditLogEntry>(AuditErrors.EmptyEventId);
        }

        if (timestamp == default)
        {
            return Result.Failure<AuditLogEntry>(AuditErrors.EmptyTimestamp);
        }

        if (string.IsNullOrWhiteSpace(action))
        {
            return Result.Failure<AuditLogEntry>(AuditErrors.EmptyAction);
        }

        if (string.IsNullOrWhiteSpace(entityName))
        {
            return Result.Failure<AuditLogEntry>(AuditErrors.EmptyEntityName);
        }

        if (string.IsNullOrWhiteSpace(entityId))
        {
            return Result.Failure<AuditLogEntry>(AuditErrors.EmptyEntityId);
        }

        var trimmedAction = action.Trim();
        if (trimmedAction.Length > MaxFieldLength)
        {
            return Result.Failure<AuditLogEntry>(AuditErrors.ActionTooLong);
        }

        var trimmedEntityName = entityName.Trim();
        if (trimmedEntityName.Length > MaxFieldLength)
        {
            return Result.Failure<AuditLogEntry>(AuditErrors.EntityNameTooLong);
        }

        var trimmedEntityId = entityId.Trim();
        if (trimmedEntityId.Length > MaxFieldLength)
        {
            return Result.Failure<AuditLogEntry>(AuditErrors.EntityIdTooLong);
        }

        var entryIp = NormalizeIpAddress(ipAddress);

        var sanitizedBefore = MaskPii(beforeState);
        var sanitizedAfter = MaskPii(afterState);

        return Result.Success(new AuditLogEntry(
            id,
            timestamp,
            actorId,
            entryIp,
            trimmedAction,
            trimmedEntityName,
            trimmedEntityId,
            sanitizedBefore,
            sanitizedAfter));
    }

    private static string NormalizeIpAddress(string? ipAddress)
    {
        if (string.IsNullOrWhiteSpace(ipAddress))
        {
            return "0.0.0.0";
        }

        var trimmed = ipAddress.Trim();
        if (trimmed.Length > MaxIpLength || !IPAddress.TryParse(trimmed, out var parsed))
        {
            return "0.0.0.0";
        }

        var normalized = parsed.ToString();
        return normalized.Length <= MaxIpLength ? normalized : "0.0.0.0";
    }

    private static string? MaskPii(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return json;
        }

        try
        {
            var node = JsonNode.Parse(json);
            if (node is null)
            {
                return null;
            }

            MaskNode(node, propertyName: null);
            return node.ToJsonString();
        }
        catch (JsonException)
        {
            return JsonSerializer.Serialize(MaskFreeTextPii(json.Trim()));
        }
    }

    private static void MaskNode(JsonNode node, string? propertyName)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(kvp => kvp.Key).ToList())
                {
                    var child = obj[key];
                    if (child is null)
                    {
                        continue;
                    }

                    if (child is JsonValue val && val.TryGetValue<string>(out var strVal))
                    {
                        obj[key] = MaskStringValue(key, strVal);
                    }
                    else
                    {
                        MaskNode(child, key);
                    }
                }
                break;

            case JsonArray arr:
                for (var i = 0; i < arr.Count; i++)
                {
                    var item = arr[i];
                    if (item is null)
                    {
                        continue;
                    }

                    if (item is JsonValue val && val.TryGetValue<string>(out var strVal))
                    {
                        arr[i] = MaskStringValue(propertyName, strVal);
                    }
                    else
                    {
                        MaskNode(item, propertyName);
                    }
                }
                break;
        }
    }

    private static string MaskStringValue(string? propertyName, string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        if (!string.IsNullOrEmpty(propertyName))
        {
            var lowerKey = propertyName.ToLowerInvariant();
            if (SecretFieldKeywords.Any(k => lowerKey.Contains(k, StringComparison.Ordinal)))
            {
                return "[REDACTED]";
            }

            if (SensitivePiiKeywords.Any(k => lowerKey.Contains(k, StringComparison.Ordinal)))
            {
                return MaskSensitiveFieldValue(value);
            }
        }

        return MaskFreeTextPii(value);
    }

    private static string MaskSensitiveFieldValue(string value)
    {
        var atIndex = value.IndexOf('@');
        if (atIndex > 0 && atIndex < value.Length - 1)
        {
            var prefix = value[..Math.Min(2, atIndex)];
            return $"{prefix}***{value[atIndex..]}";
        }

        if (value.Length <= 4)
        {
            return new string('*', value.Length);
        }

        return new string('*', value.Length - 3) + value[^3..];
    }

    private static string MaskFreeTextPii(string value)
    {
        var masked = EmailRegex.Replace(value, match => MaskSensitiveFieldValue(match.Value));
        return DigitRunRegex.Replace(masked, match =>
        {
            var val = match.Value;
            return new string('*', val.Length - 3) + val[^3..];
        });
    }
}
