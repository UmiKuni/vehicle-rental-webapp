using CarRental.Modules.Notifications.Contracts.Enums;

namespace CarRental.Modules.Notifications.Contracts.Dtos;

public sealed record NotificationDto(
    Guid Id,
    NotificationType Type,
    string Subject,
    string Content,
    bool IsRead,
    DateTimeOffset? ReadAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SentAt);

public sealed record UnreadNotificationCountDto(int UnreadCount);
