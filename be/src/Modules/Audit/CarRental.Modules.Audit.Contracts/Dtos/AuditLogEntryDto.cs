namespace CarRental.Modules.Audit.Contracts.Dtos;

public sealed record AuditLogEntryDto(
    Guid Id,
    DateTimeOffset Timestamp,
    Guid ActorId,
    string IpAddress,
    string Action,
    string EntityName,
    string EntityId,
    string? BeforeState,
    string? AfterState);
