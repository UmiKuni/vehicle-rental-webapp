using CarRental.Modules.Support.Errors;
using CarRental.BuildingBlocks.Domain;
using CarRental.Modules.Support.Contracts.Events;
using CarRental.BuildingBlocks.Results;
using CarRental.Modules.Support.Contracts.Enums;

namespace CarRental.Modules.Support.Entities;

public class SupportTicket : AggregateRoot<TicketId>
{
    private readonly List<TicketMessage> _messages = new();

    public Guid BookingId { get; private set; }
    public Guid ReporterId { get; private set; }
    public Guid? CounterpartyId { get; private set; }
    public TicketStatus Status { get; private set; }
    public int? DepositToCustomerPercent { get; private set; }
    public string? ResolutionNote { get; private set; }
    public Guid? ResolvedBy { get; private set; }
    public DateTimeOffset? ResolvedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<TicketMessage> Messages => _messages.AsReadOnly();

    private SupportTicket() { }

    private SupportTicket(
        TicketId id,
        Guid bookingId,
        Guid reporterId,
        Guid? counterpartyId,
        string firstMessage,
        string? attachmentKey,
        DateTimeOffset now)
    {
        Id = id;
        BookingId = bookingId;
        ReporterId = reporterId;
        CounterpartyId = counterpartyId;
        Status = TicketStatus.Open;
        CreatedAt = now;
        UpdatedAt = now;

        _messages.Add(new TicketMessage(
            Guid.CreateVersion7(),
            id,
            reporterId,
            firstMessage.Trim(),
            string.IsNullOrWhiteSpace(attachmentKey) ? null : attachmentKey.Trim(),
            now));
    }

    public static Result<SupportTicket> Open(
        Guid bookingId,
        Guid reporterId,
        string firstMessage,
        string? attachmentKey,
        DateTimeOffset now,
        Guid? counterpartyId = null)
    {
        if (bookingId == Guid.Empty)
            return Result.Failure<SupportTicket>(SupportErrors.InvalidBooking);

        if (reporterId == Guid.Empty)
            return Result.Failure<SupportTicket>(SupportErrors.InvalidReporter);

        if (string.IsNullOrWhiteSpace(firstMessage))
            return Result.Failure<SupportTicket>(SupportErrors.EmptyMessage);

        if (firstMessage.Trim().Length > 4000)
            return Result.Failure<SupportTicket>(SupportErrors.MessageTooLong);

        if (!string.IsNullOrWhiteSpace(attachmentKey) && attachmentKey.Trim().Length > 500)
            return Result.Failure<SupportTicket>(SupportErrors.AttachmentKeyTooLong);

        var ticket = new SupportTicket(
            TicketId.New(),
            bookingId,
            reporterId,
            counterpartyId,
            firstMessage,
            attachmentKey,
            now);

        ticket.Raise(new TicketOpened(
            Guid.CreateVersion7(),
            now,
            ticket.Id,
            bookingId,
            reporterId));

        return Result.Success(ticket);
    }

    public Result AddMessage(Guid senderId, string content, string? attachmentKey, DateTimeOffset now)
        => AddMessage(senderId, content, attachmentKey, now, false, false);

    public Result AddMessage(
        Guid senderId,
        string content,
        string? attachmentKey,
        DateTimeOffset now,
        bool isAdmin,
        bool isBookingParticipant)
    {
        if (Status == TicketStatus.Resolved)
            return Result.Failure(SupportErrors.TicketResolved);

        if (senderId == Guid.Empty)
            return Result.Failure(SupportErrors.InvalidSender);

        if (!CanBeAccessedBy(senderId, isAdmin, isBookingParticipant))
            return Result.Failure(SupportErrors.Forbidden);

        if (string.IsNullOrWhiteSpace(content))
            return Result.Failure(SupportErrors.EmptyMessage);

        if (content.Trim().Length > 4000)
            return Result.Failure(SupportErrors.MessageTooLong);

        if (!string.IsNullOrWhiteSpace(attachmentKey) && attachmentKey.Trim().Length > 500)
            return Result.Failure(SupportErrors.AttachmentKeyTooLong);

        _messages.Add(new TicketMessage(
            Guid.CreateVersion7(),
            Id,
            senderId,
            content.Trim(),
            string.IsNullOrWhiteSpace(attachmentKey) ? null : attachmentKey.Trim(),
            now));

        UpdatedAt = now;
        Raise(new TicketMessageAdded(
            Guid.CreateVersion7(),
            now,
            Id.Value,
            ReporterId,
            CounterpartyId));
        return Result.Success();
    }

    public bool CanBeAccessedBy(Guid actorId, bool isAdmin, bool isBookingParticipant) =>
        actorId != Guid.Empty &&
        (isAdmin || ReporterId == actorId || isBookingParticipant);

    public Result StartReview(Guid adminId, DateTimeOffset now)
    {
        if (adminId == Guid.Empty)
            return Result.Failure(SupportErrors.InvalidAdmin);

        if (Status != TicketStatus.Open)
            return Result.Failure(Error.Conflict("support.invalid_state", $"Only open tickets can be moved to in-progress. Current status: {Status}."));

        Status = TicketStatus.InProgress;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result Resolve(Guid adminId, int depositToCustomerPercent, string note, DateTimeOffset now)
    {
        if (adminId == Guid.Empty)
            return Result.Failure(SupportErrors.InvalidAdmin);

        if (Status == TicketStatus.Resolved)
            return Result.Failure(SupportErrors.AlreadyResolved);

        if (depositToCustomerPercent < 0 || depositToCustomerPercent > 100)
            return Result.Failure(SupportErrors.InvalidPercent);

        if (string.IsNullOrWhiteSpace(note))
            return Result.Failure(SupportErrors.MissingResolutionNote);

        if (note.Trim().Length > 2000)
            return Result.Failure(SupportErrors.ResolutionNoteTooLong);

        Status = TicketStatus.Resolved;
        DepositToCustomerPercent = depositToCustomerPercent;
        ResolutionNote = note.Trim();
        ResolvedBy = adminId;
        ResolvedAt = now;
        UpdatedAt = now;

        Raise(new TicketResolved(
            Guid.CreateVersion7(),
            now,
            Id,
            BookingId,
            depositToCustomerPercent,
            ResolutionNote,
            adminId));

        return Result.Success();
    }
}
