using CarRental.BuildingBlocks.Domain;
using CarRental.BuildingBlocks.Domain.ValueObjects;
using CarRental.Modules.Bookings.Contracts.Enums;

namespace CarRental.Modules.Bookings.Entities;

internal class BookingLineItem : Entity<Guid>
{
    public BookingId BookingId { get; private set; }
    public BookingLineItemType Type { get; private set; }
    public Money Amount { get; private set; } = null!;

    private BookingLineItem() { }

    internal BookingLineItem(Guid id, BookingId bookingId, BookingLineItemType type, Money amount)
    {
        Id = id;
        BookingId = bookingId;
        Type = type;
        Amount = amount ?? throw new ArgumentNullException(nameof(amount));
    }
}
