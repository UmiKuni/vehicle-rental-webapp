using CarRental.BuildingBlocks.Messaging;
using CarRental.BuildingBlocks.Results;
using CarRental.BuildingBlocks.Storage;
using CarRental.Modules.Bookings.Contracts;
using CarRental.Modules.Payments.Contracts;
using CarRental.Modules.Payments.Contracts.Enums;
using CarRental.Modules.Support.Contracts.Enums;
using CarRental.Modules.Support.Contracts;
using CarRental.Modules.Support.Contracts.Dtos;
using CarRental.Modules.Support.Data;
using CarRental.Modules.Support.Entities;
using CarRental.Modules.Support.Errors;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Modules.Support.Services;

internal sealed class SupportApiService : ISupportApi
{
    private readonly SupportDbContext _dbContext;
    private readonly IBookingApi _bookingApi;
    private readonly IPaymentsApi _paymentsApi;
    private readonly IEventOutbox _eventOutbox;
    private readonly TimeProvider _clock;
    private readonly IImageStorage _imageStorage;

    public SupportApiService(
        SupportDbContext dbContext,
        IBookingApi bookingApi,
        IPaymentsApi paymentsApi,
        IEventOutbox eventOutbox,
        TimeProvider clock,
        IImageStorage imageStorage)
    {
        _dbContext = dbContext;
        _bookingApi = bookingApi;
        _paymentsApi = paymentsApi;
        _eventOutbox = eventOutbox;
        _clock = clock;
        _imageStorage = imageStorage;
    }

    public async Task<Result<SupportEvidenceUploadDto>> UploadEvidenceAsync(
        Guid userId,
        Stream content,
        string fileName,
        string contentType,
        CancellationToken ct = default)
    {
        if (userId == Guid.Empty)
            return Result.Failure<SupportEvidenceUploadDto>(SupportErrors.InvalidReporter);

        var uploadResult = await _imageStorage.UploadAsync(
            new UploadRequest(
                content,
                fileName,
                contentType,
                $"support/{userId:N}",
                StorageVisibility.Private,
                AllowPdf: true),
            ct);
        if (uploadResult.IsFailure)
            return Result.Failure<SupportEvidenceUploadDto>(uploadResult.Error);

        var urlResult = _imageStorage.GetUrl(
            uploadResult.Value.StorageKey,
            StorageVisibility.Private,
            TimeSpan.FromMinutes(15));
        if (urlResult.IsFailure)
        {
            var deleteResult = await _imageStorage.DeleteAsync(
                uploadResult.Value.StorageKey,
                StorageVisibility.Private,
                CancellationToken.None);
            return Result.Failure<SupportEvidenceUploadDto>(
                deleteResult.IsFailure ? deleteResult.Error : urlResult.Error);
        }

        return Result.Success(new SupportEvidenceUploadDto(
            uploadResult.Value.StorageKey,
            urlResult.Value));
    }

    public async Task<Result<SupportTicketDto>> OpenAsync(
        Guid reporterId,
        OpenSupportTicketDto request,
        CancellationToken ct = default)
    {
        var participant = await _bookingApi.IsParticipantAsync(request.BookingId, reporterId, ct);
        if (!participant)
            return Result.Failure<SupportTicketDto>(SupportErrors.NotBookingParticipant);

        if (!IsOwnedEvidenceKey(reporterId, request.AttachmentKey))
            return Result.Failure<SupportTicketDto>(SupportErrors.InvalidAttachmentKey);

        Guid? counterpartyId = null;
        var bookingResult = await _bookingApi.GetByIdAsync(request.BookingId, Guid.Empty, isAdmin: true, ct);
        if (bookingResult.IsSuccess)
        {
            counterpartyId = bookingResult.Value.CustomerId == reporterId
                ? bookingResult.Value.OwnerId
                : bookingResult.Value.CustomerId;
        }

        var ticketResult = SupportTicket.Open(
            request.BookingId,
            reporterId,
            request.Message,
            request.AttachmentKey,
            _clock.GetUtcNow(),
            counterpartyId);
        if (ticketResult.IsFailure)
            return Result.Failure<SupportTicketDto>(ticketResult.Error);

        var depositResult = await _paymentsApi.GetDepositAsync(request.BookingId, ct);
        if (depositResult.IsSuccess && depositResult.Value.Status == DepositStatus.Held)
        {
            var freezeResult = await _paymentsApi.FreezeDepositAsync(request.BookingId, ct);
            if (freezeResult.IsFailure)
                return Result.Failure<SupportTicketDto>(freezeResult.Error);
        }
        else if (depositResult.IsFailure && depositResult.Error.Code != "deposit.not_found")
        {
            return Result.Failure<SupportTicketDto>(depositResult.Error);
        }

        _dbContext.SupportTickets.Add(ticketResult.Value);
        await SaveChangesAndPublishDomainEventsAsync(ticketResult.Value, ct);
        return Result.Success(ToDto(ticketResult.Value));
    }

    public async Task<Result<PagedResult<SupportTicketDto>>> GetMyTicketsAsync(
        Guid userId,
        int page = 1,
        int pageSize = 10,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 100)
            return Result.Failure<PagedResult<SupportTicketDto>>(SupportErrors.InvalidPaging);

        var query = _dbContext.SupportTickets
            .AsNoTracking()
            .IgnoreAutoIncludes()
            .Where(item => item.ReporterId == userId || item.CounterpartyId == userId)
            .OrderByDescending(item => item.UpdatedAt);

        var totalCount = await query.CountAsync(ct);
        var tickets = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return Result.Success(new PagedResult<SupportTicketDto>(
            tickets.Select(ToDto).ToList(),
            totalCount,
            page,
            pageSize));
    }

    public async Task<Result<PagedResult<SupportTicketDto>>> GetAdminTicketsAsync(
        TicketStatus? status = null,
        int page = 1,
        int pageSize = 10,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 100)
            return Result.Failure<PagedResult<SupportTicketDto>>(SupportErrors.InvalidPaging);

        var query = _dbContext.SupportTickets
            .AsNoTracking()
            .IgnoreAutoIncludes();

        if (status.HasValue)
        {
            query = query.Where(item => item.Status == status.Value);
        }

        var ordered = query.OrderByDescending(item => item.UpdatedAt);
        var totalCount = await ordered.CountAsync(ct);
        var tickets = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return Result.Success(new PagedResult<SupportTicketDto>(
            tickets.Select(ToDto).ToList(),
            totalCount,
            page,
            pageSize));
    }

    public async Task<Result<SupportTicketDto>> GetByIdAsync(
        Guid ticketId,
        Guid actorId,
        bool isAdmin = false,
        CancellationToken ct = default)
    {
        var ticket = await FindTicketAsync(ticketId, ct);
        if (ticket is null)
            return Result.Failure<SupportTicketDto>(SupportErrors.NotFound);

        if (!await CanAccessAsync(ticket, actorId, isAdmin, ct))
            return Result.Failure<SupportTicketDto>(SupportErrors.Forbidden);

        return Result.Success(ToDto(ticket));
    }

    public async Task<Result<SupportEvidenceUploadDto>> GetEvidenceUrlAsync(
        Guid ticketId,
        Guid messageId,
        Guid actorId,
        bool isAdmin = false,
        CancellationToken ct = default)
    {
        var ticket = await FindTicketAsync(ticketId, ct);
        if (ticket is null)
            return Result.Failure<SupportEvidenceUploadDto>(SupportErrors.NotFound);

        if (!await CanAccessAsync(ticket, actorId, isAdmin, ct))
            return Result.Failure<SupportEvidenceUploadDto>(SupportErrors.Forbidden);

        var message = ticket.Messages.FirstOrDefault(item => item.Id == messageId);
        if (message is null || string.IsNullOrWhiteSpace(message.AttachmentKey))
            return Result.Failure<SupportEvidenceUploadDto>(SupportErrors.NotFound);

        var urlResult = _imageStorage.GetUrl(
            message.AttachmentKey,
            StorageVisibility.Private,
            TimeSpan.FromMinutes(15));
        return urlResult.IsFailure
            ? Result.Failure<SupportEvidenceUploadDto>(urlResult.Error)
            : Result.Success(new SupportEvidenceUploadDto(message.AttachmentKey, urlResult.Value));
    }

    public async Task<Result<SupportTicketDto>> AddMessageAsync(
        Guid ticketId,
        Guid senderId,
        AddTicketMessageDto request,
        bool isAdmin = false,
        CancellationToken ct = default)
    {
        var ticket = await FindTicketAsync(ticketId, ct);
        if (ticket is null)
            return Result.Failure<SupportTicketDto>(SupportErrors.NotFound);

        var isBookingParticipant = !isAdmin &&
            ticket.ReporterId != senderId &&
            await _bookingApi.IsParticipantAsync(ticket.BookingId, senderId, ct);
        if (!ticket.CanBeAccessedBy(senderId, isAdmin, isBookingParticipant))
            return Result.Failure<SupportTicketDto>(SupportErrors.Forbidden);

        if (!IsOwnedEvidenceKey(senderId, request.AttachmentKey))
            return Result.Failure<SupportTicketDto>(SupportErrors.InvalidAttachmentKey);

        var result = ticket.AddMessage(
            senderId,
            request.Content,
            request.AttachmentKey,
            _clock.GetUtcNow(),
            isAdmin,
            isBookingParticipant);
        if (result.IsFailure)
            return Result.Failure<SupportTicketDto>(result.Error);

        try
        {
            await SaveChangesAndPublishDomainEventsAsync(ticket, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure<SupportTicketDto>(SupportErrors.ConcurrencyConflict);
        }
        return Result.Success(ToDto(ticket));
    }

    public async Task<Result> StartReviewAsync(
        Guid ticketId,
        Guid adminId,
        CancellationToken ct = default)
    {
        var ticket = await FindTicketAsync(ticketId, ct);
        if (ticket is null)
            return Result.Failure(SupportErrors.NotFound);

        var result = ticket.StartReview(adminId, _clock.GetUtcNow());
        if (result.IsFailure)
            return result;

        try
        {
            await _dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(SupportErrors.ConcurrencyConflict);
        }
        return Result.Success();
    }

    public async Task<Result<SupportTicketDto>> ResolveAsync(
        Guid ticketId,
        Guid adminId,
        ResolveSupportTicketDto request,
        CancellationToken ct = default)
    {
        var ticket = await FindTicketAsync(ticketId, ct);
        if (ticket is null)
            return Result.Failure<SupportTicketDto>(SupportErrors.NotFound);

        var result = ticket.Resolve(
            adminId,
            request.DepositToCustomerPercent,
            request.Note,
            _clock.GetUtcNow());
        if (result.IsFailure)
            return Result.Failure<SupportTicketDto>(result.Error);

        var depositResult = await _paymentsApi.GetDepositAsync(ticket.BookingId, ct);
        if (depositResult.IsSuccess && depositResult.Value.Status == DepositStatus.Held)
        {
            var settleResult = await _paymentsApi.SettleDepositAsync(
                ticket.BookingId,
                request.DepositToCustomerPercent,
                ct);
            if (settleResult.IsFailure)
                return Result.Failure<SupportTicketDto>(settleResult.Error);
        }
        else if (depositResult.IsFailure && depositResult.Error.Code != "deposit.not_found")
        {
            return Result.Failure<SupportTicketDto>(depositResult.Error);
        }

        try
        {
            await SaveChangesAndPublishDomainEventsAsync(ticket, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure<SupportTicketDto>(SupportErrors.ConcurrencyConflict);
        }
        return Result.Success(ToDto(ticket));
    }

    private async Task<SupportTicket?> FindTicketAsync(Guid ticketId, CancellationToken ct) =>
        await _dbContext.SupportTickets
            .FirstOrDefaultAsync(item => item.Id == TicketId.From(ticketId), ct);

    private async Task<bool> CanAccessAsync(
        SupportTicket ticket,
        Guid actorId,
        bool isAdmin,
        CancellationToken ct)
    {
        var isBookingParticipant = !isAdmin &&
            ticket.ReporterId != actorId &&
            await _bookingApi.IsParticipantAsync(ticket.BookingId, actorId, ct);
        return ticket.CanBeAccessedBy(actorId, isAdmin, isBookingParticipant);
    }

    private async Task SaveChangesAndPublishDomainEventsAsync(SupportTicket ticket, CancellationToken ct)
    {
        var events = ticket.DomainEvents.OfType<IIntegrationEvent>().ToList();
        ticket.ClearDomainEvents();
        await _eventOutbox.SaveChangesAndPublishRangeAsync(_dbContext, events, ct);
    }

    private static bool IsOwnedEvidenceKey(Guid userId, string? storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey))
            return true;

        var keyResult = StorageValidation.ValidateStorageKey(storageKey);
        return keyResult.IsSuccess &&
            keyResult.Value.StartsWith($"support/{userId:N}/", StringComparison.Ordinal);
    }

    private static SupportTicketDto ToDto(SupportTicket ticket) =>
        new(
            ticket.Id.Value,
            ticket.BookingId,
            ticket.ReporterId,
            ticket.Status,
            ticket.DepositToCustomerPercent,
            ticket.ResolutionNote,
            ticket.ResolvedBy,
            ticket.ResolvedAt,
            ticket.CreatedAt,
            ticket.UpdatedAt,
            ticket.Messages
                .OrderBy(message => message.CreatedAt)
                .Select(message => new TicketMessageDto(
                    message.Id,
                    message.SenderId,
                    message.Content,
                    message.AttachmentKey,
                    message.CreatedAt))
                .ToList());
}
