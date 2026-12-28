interface BookingPriceSummaryProps {
  rentalDuration: number
  durationUnit: 'hours' | 'days' | null
  rentalAmount: number | null
  depositAmount: number
  totalAmount: number | null
}

export function BookingPriceSummary({
  rentalDuration,
  durationUnit,
  rentalAmount,
  depositAmount,
  totalAmount,
}: BookingPriceSummaryProps) {
  return (
    <div className="rounded-2xl border border-border bg-muted/30 p-3 space-y-1.5 text-[11px]">
      <div className="flex justify-between text-muted-foreground">
        <span>Rental and included fees{durationUnit ? ` (${rentalDuration} ${durationUnit})` : ''}</span>
        <span>{rentalAmount === null ? 'Calculating…' : `${new Intl.NumberFormat('en-US').format(rentalAmount)} VND`}</span>
      </div>
      <div className="flex justify-between text-muted-foreground pt-1 border-t border-border/50">
        <span>Security deposit (refundable)</span>
        <span className="font-medium text-foreground">
          {new Intl.NumberFormat('en-US').format(depositAmount)} VND
        </span>
      </div>
      <div className="flex justify-between text-sm font-bold text-foreground pt-1 border-t border-border">
        <span>Total Payment</span>
        <span className="text-[#1a8a9d] dark:text-[#22d3ee]">
          {totalAmount === null ? 'Calculating…' : `${new Intl.NumberFormat('en-US').format(totalAmount)} VND`}
        </span>
      </div>
    </div>
  )
}
