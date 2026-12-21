using CarRental.Modules.Notifications.Errors;
using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Notifications.Contracts.Enums;

namespace CarRental.Modules.Notifications.Entities;

public class Notification : AggregateRoot<NotificationId>
{
    public Guid UserId { get; private set; }
    public NotificationType Type { get; private set; }
    public string Subject { get; private set; } = string.Empty;
    public string Content { get; private set; } = string.Empty;
    public NotificationStatus Status { get; private set; }
    public int Attempts { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }
    public bool IsRead { get; private set; }
    public DateTimeOffset? ReadAt { get; private set; }
    public string DedupKey { get; private set; } = string.Empty;

    private Notification() { }

    private Notification(
        NotificationId id,
        Guid userId,
        NotificationType type,
        string subject,
        string content,
        string dedupKey,
        DateTimeOffset now)
    {
        Id = id;
        UserId = userId;
        Type = type;
        Subject = subject;
        Content = content;
        DedupKey = dedupKey;
        Status = NotificationStatus.Pending;
        Attempts = 0;
        CreatedAt = now;
    }

    public static Result<Notification> Create(
        Guid userId,
        NotificationType type,
        string content,
        string dedupKey,
        DateTimeOffset now,
        string? subject = null)
    {
        if (userId == Guid.Empty)
            return Result.Failure<Notification>(NotificationsErrors.InvalidUser);

        if (string.IsNullOrWhiteSpace(content))
            return Result.Failure<Notification>(NotificationsErrors.InvalidContent);

        if (string.IsNullOrWhiteSpace(dedupKey))
            return Result.Failure<Notification>(NotificationsErrors.InvalidDedupKey);

        var normalizedSubject = string.IsNullOrWhiteSpace(subject)
            ? $"CarRental notification: {type}"
            : subject.Trim();
        if (normalizedSubject.Length > 256)
            return Result.Failure<Notification>(NotificationsErrors.InvalidSubject);

        return Result.Success(new Notification(
            NotificationId.New(),
            userId,
            type,
            normalizedSubject,
            content.Trim(),
            dedupKey.Trim(),
            now));
    }

    public Result MarkSent(DateTimeOffset now)
    {
        if (Status != NotificationStatus.Pending)
            return Result.Failure(NotificationsErrors.InvalidState);

        Status = NotificationStatus.Sent;
        SentAt = now;
        LastError = null;
        return Result.Success();
    }

    public Result MarkFailed(string error)
    {
        if (Status != NotificationStatus.Pending)
            return Result.Failure(NotificationsErrors.InvalidState);

        Attempts++;
        var normalizedError = string.IsNullOrWhiteSpace(error) ? "Notification delivery failed." : error.Trim();
        LastError = normalizedError.Length > 1000 ? normalizedError[..1000] : normalizedError;

        if (Attempts >= 3)
        {
            Status = NotificationStatus.Failed;
        }

        return Result.Success();
    }

    public Result MarkRead(DateTimeOffset now)
    {
        if (!IsRead)
        {
            IsRead = true;
            ReadAt = now;
        }

        return Result.Success();
    }
}
