import { useState } from 'react'
import { Link } from 'react-router-dom'
import { isAxiosError } from 'axios'
import { Car, Sparkles, Plus, ShieldCheck, LifeBuoy } from 'lucide-react'
import { useBookings } from '../hooks/useBookings'
import { BookingCard } from '../components/BookingCard'
import { CardSkeleton } from '@/shared/components/common/Skeleton'
import { ErrorState } from '@/shared/components/common/StateViews'
import { ROUTES } from '@/shared/constants'
import { useAuth } from '@/shared/contexts/AuthContext'

type TabType = 'UPCOMING' | 'HISTORY'

export default function MyBookingsPage() {
  const { user } = useAuth()
  const [activeTab, setActiveTab] = useState<TabType>('UPCOMING')
  const { data: bookings = [], isLoading, isError, error: bookingsError, refetch } = useBookings()

  const upcomingBookings = bookings.filter((b) => ['PENDING', 'CONFIRMED', 'PAID', 'ACTIVE', 'IN_PROGRESS'].includes(b.status))
  const historyBookings = bookings.filter((b) => ['COMPLETED', 'CANCELLED', 'REJECTED', 'EXPIRED'].includes(b.status))

  const currentList = activeTab === 'UPCOMING' ? upcomingBookings : historyBookings
  const bookingErrorCode = isAxiosError(bookingsError)
    ? (bookingsError.response?.data as { errorCode?: string } | undefined)?.errorCode
    : undefined
  const verificationRequired = isError && isAxiosError(bookingsError) && bookingsError.response?.status === 403 &&
    (bookingErrorCode === 'users.verification_required' || (!bookingErrorCode && user?.role === 'CUSTOMER'))

  if (verificationRequired) return (
    <main className="space-y-5 px-4 pb-24 pt-5">
      <h1 className="text-2xl font-bold tracking-tight text-foreground">My Trips</h1>
      <section aria-labelledby="trips-verification-title" className="rounded-2xl border border-amber-300/60 bg-card p-5 shadow-xs">
        <div className="mb-4 flex size-11 items-center justify-center rounded-xl bg-amber-100 text-amber-800"><ShieldCheck size={23} aria-hidden="true" /></div>
        <h2 id="trips-verification-title" className="text-lg font-bold text-foreground">Verify your account to view trips</h2>
        <p className="mt-2 text-sm leading-6 text-muted-foreground">In Profile, select Start Verification Now and submit your national ID and driver’s license. Once approved, return to Trips.</p>
        <div className="mt-5 flex flex-wrap gap-2">
          <Link to={ROUTES.PROFILE_VERIFY} className="inline-flex min-h-11 items-center rounded-xl bg-[#1a8a9d] px-4 text-sm font-bold text-white hover:bg-[#147485]">Start verification</Link>
          <Link to={ROUTES.PROFILE} className="inline-flex min-h-11 items-center rounded-xl border border-border px-4 text-sm font-semibold text-foreground hover:bg-muted">Open Profile</Link>
        </div>
      </section>
    </main>
  )

  return (
    <div className="space-y-4 pb-24 px-4 pt-4">
      {/* Top Header */}
      <div className="flex items-center justify-between">
        <div>
          <h1 className="text-2xl font-bold tracking-tight text-foreground flex items-center gap-2">
            My Trips
          </h1>
        </div>

        <Link
          to={ROUTES.SEARCH}
          className="flex h-9 items-center gap-1.5 rounded-xl bg-[#1a8a9d] px-3 text-xs font-bold text-white shadow-xs hover:bg-[#147485] active-press transition-colors"
        >
          <Plus className="size-3.5" />
          Book a Vehicle
        </Link>
      </div>
      <Link to={ROUTES.SUPPORT} className="flex items-center gap-2 rounded-xl border border-border bg-card px-3 py-2.5 text-xs font-semibold text-foreground hover:bg-muted"><LifeBuoy size={16} className="text-[#1a8a9d]" />Need help with a trip? Contact support</Link>

      {/* Segmented Tab */}
      <div className="grid grid-cols-2 p-1 bg-muted/60 rounded-2xl">
        <button
          type="button"
          onClick={() => setActiveTab('UPCOMING')}
          className={`py-2 text-center text-xs font-bold rounded-xl transition-all ${
            activeTab === 'UPCOMING'
              ? 'bg-background text-foreground shadow-xs'
              : 'text-muted-foreground hover:text-foreground'
          }`}
        >
          Upcoming & Active ({upcomingBookings.length})
        </button>
        <button
          type="button"
          onClick={() => setActiveTab('HISTORY')}
          className={`py-2 text-center text-xs font-bold rounded-xl transition-all ${
            activeTab === 'HISTORY'
              ? 'bg-background text-foreground shadow-xs'
              : 'text-muted-foreground hover:text-foreground'
          }`}
        >
          History ({historyBookings.length})
        </button>
      </div>

      {/* Loading */}
      {isLoading && (
        <div className="space-y-3">
          <CardSkeleton />
          <CardSkeleton />
        </div>
      )}

      {isError && <ErrorState message="Could not load your bookings." onRetry={() => void refetch()} />}

      {/* Empty State */}
      {!isLoading && !isError && currentList.length === 0 && (
        <div className="flex flex-col items-center justify-center py-16 text-center px-4 rounded-3xl border border-dashed border-border bg-card/50">
          <div className="flex h-16 w-16 items-center justify-center rounded-2xl bg-muted text-muted-foreground mb-3">
            <Car className="size-8" />
          </div>
          <h3 className="font-bold text-foreground text-sm">
            {activeTab === 'UPCOMING' ? 'No upcoming trips' : 'No trip history yet'}
          </h3>
          <p className="mt-1 text-xs text-muted-foreground max-w-xs leading-relaxed">
            {activeTab === 'UPCOMING'
              ? 'Browse the vehicles currently listed for rent.'
              : 'Completed and cancelled trips will appear here.'}
          </p>
          <Link
            to={ROUTES.SEARCH}
            className="mt-5 inline-flex items-center gap-1.5 rounded-xl bg-[#1a8a9d] px-5 py-2.5 text-xs font-bold text-white shadow-xs hover:bg-[#147485] active-press transition-colors"
          >
            <Sparkles className="size-3.5" />
            Find Self-Drive Vehicles
          </Link>
        </div>
      )}

      {/* Bookings List */}
      {!isLoading && !isError && currentList.length > 0 && (
        <div className="space-y-3">
          {currentList.map((booking) => (
            <BookingCard key={booking.id} booking={booking} />
          ))}
        </div>
      )}
    </div>
  )
}
