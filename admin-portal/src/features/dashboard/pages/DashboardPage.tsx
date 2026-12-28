import { useQuery } from '@tanstack/react-query'
import {
  ArrowRight,
  ArrowUpRight,
  Banknote,
  CalendarCheck,
  CarFront,
  Layers3,
  RefreshCw,
  Users,
} from 'lucide-react'
import { Link } from 'react-router-dom'
import apiClient from '@/shared/lib/axios'
import { ROUTES } from '@/shared/constants'
import { ErrorState } from '@/shared/components/common/StateViews'

interface AdminVehicle {
  vehicleId: string
  brandName: string
  modelName: string
  plateNumber: string
  status: string
}

interface AdminDashboardStats {
  totalUsers: number
  totalVehicles: number
  activeRentals: number
  pendingApprovalBookings: number
  totalRevenueThisMonth: number
  totalPlatformFeeCollected: number
  completedTripsThisMonth: number
  cancellationRatePercentage: number
}

interface DailyBookingStats {
  date: string
  totalBookings: number
  totalRevenue: number
  cancellationCount: number
}

const currency = new Intl.NumberFormat('vi-VN', {
  style: 'currency',
  currency: 'VND',
  maximumFractionDigits: 0,
})
const number = new Intl.NumberFormat('vi-VN')

function formatDay(value: string) {
  return new Intl.DateTimeFormat('vi-VN', { day: '2-digit', month: '2-digit' }).format(
    new Date(`${value}T00:00:00`),
  )
}

function Metric({
  label,
  value,
  hint,
  icon: Icon,
  featured = false,
}: {
  label: string
  value: number | string
  hint: string
  icon: typeof CarFront
  featured?: boolean
}) {
  return (
    <article
      className={`relative overflow-hidden rounded-2xl border p-5 transition duration-200 hover:-translate-y-0.5 hover:shadow-[0_14px_32px_rgba(27,57,53,.08)] sm:p-6 ${featured ? 'border-[#176f70] bg-[#176f70] text-white shadow-[0_12px_30px_rgba(23,111,112,.14)]' : 'border-[#e2e9e7] bg-white text-[#172725]'}`}
    >
      <div className="flex items-start justify-between gap-3">
        <p className={`m-0 text-[13px] font-medium ${featured ? 'text-white/75' : 'text-[#687a77]'}`}>
          {label}
        </p>
        <span className={`grid size-9 shrink-0 place-items-center rounded-xl ${featured ? 'bg-white/12 text-white' : 'bg-[#edf6f4] text-[#176f70]'}`}>
          <Icon size={18} strokeWidth={1.8} />
        </span>
      </div>
      <p className={`mb-0 mt-5 break-words font-semibold leading-none tracking-[-.055em] tabular-nums ${featured ? 'text-[clamp(1.7rem,3vw,2.35rem)] text-white' : 'text-[clamp(1.9rem,3vw,2.65rem)] text-[#142522]'}`}>
        {value}
      </p>
      <p className={`mb-0 mt-3 text-xs font-medium ${featured ? 'text-white/70' : 'text-[#879693]'}`}>
        {hint}
      </p>
      {featured && <div className="pointer-events-none absolute -bottom-12 -right-8 size-36 rounded-full border-[18px] border-white/[.06]" />}
    </article>
  )
}

function RevenueChart({ data, loading }: { data: DailyBookingStats[]; loading: boolean }) {
  const magnitude = Math.max(1, ...data.map((item) => Math.abs(item.totalRevenue)))
  const zeroY = 94
  const points = data.map((item, index) => ({
    x: data.length < 2 ? 360 : 22 + (index / (data.length - 1)) * 676,
    y: zeroY - (item.totalRevenue / magnitude) * 64,
  }))
  const line = points.map((point, index) => `${index === 0 ? 'M' : 'L'} ${point.x} ${point.y}`).join(' ')
  const area = points.length ? `${line} L ${points[points.length - 1].x} ${zeroY} L ${points[0].x} ${zeroY} Z` : ''

  return (
    <section className="rounded-2xl border border-[#e2e9e7] bg-white p-5 sm:p-6">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <p className="mb-1 text-[11px] font-semibold tracking-[.12em] text-[#176f70]">REVENUE</p>
          <h2 className="m-0 text-[18px] font-semibold tracking-[-.035em] text-[#172725]">Booking performance</h2>
          <p className="mb-0 mt-1 text-xs text-[#84928f]">Daily rental revenue across the last 7 days, excluding deposits</p>
        </div>
        <span className="inline-flex items-center gap-2 rounded-lg bg-[#edf6f4] px-3 py-2 text-xs font-semibold text-[#176f70]">
          <span className="size-2 rounded-full bg-[#21898a]" /> Revenue
        </span>
      </div>

      {loading ? (
        <div className="mt-6 h-[220px] animate-pulse rounded-xl bg-[#f2f6f5]" />
      ) : data.length === 0 ? (
        <div className="mt-6 grid min-h-[220px] place-items-center rounded-xl bg-[#f7f9f8] px-5 text-center">
          <div><p className="m-0 text-sm font-semibold text-[#425653]">No revenue activity yet</p><p className="mb-0 mt-1 text-xs text-[#879693]">Daily results will appear here when the API returns data.</p></div>
        </div>
      ) : (
        <>
          <div className="mt-6 flex items-end gap-3 sm:gap-5">
            <div className="flex h-[190px] flex-col justify-between pb-7 text-[10px] tabular-nums text-[#99a5a3]">
              <span>{currency.format(magnitude)}</span>
              <span>{currency.format(0)}</span>
              <span>{currency.format(-magnitude)}</span>
            </div>
            <div className="relative min-w-0 flex-1">
              <svg className="h-[190px] w-full overflow-visible" viewBox="0 0 720 190" preserveAspectRatio="none" role="img" aria-label="Revenue chart for the last seven days">
                {[30, 94, 158].map((y) => <line key={y} x1="0" x2="720" y1={y} y2={y} stroke="#eaf0ef" strokeDasharray="4 6" />)}
                <path d={area} fill="url(#revenue-fill)" />
                <defs><linearGradient id="revenue-fill" x1="0" x2="0" y1="0" y2="1"><stop offset="0%" stopColor="#21898a" stopOpacity=".22" /><stop offset="100%" stopColor="#21898a" stopOpacity="0" /></linearGradient></defs>
                <path d={line} fill="none" stroke="#21898a" strokeWidth="3" vectorEffect="non-scaling-stroke" strokeLinecap="round" strokeLinejoin="round" />
                {points.map((point, index) => <circle key={data[index].date} cx={point.x} cy={point.y} r="5" fill="#fff" stroke="#21898a" strokeWidth="2.5" vectorEffect="non-scaling-stroke"><title>{`${formatDay(data[index].date)} · ${currency.format(data[index].totalRevenue)} · ${data[index].totalBookings} bookings`}</title></circle>)}
              </svg>
              <div className="mt-2 grid grid-cols-7 text-center text-[10px] font-medium tabular-nums text-[#879693]">
                {data.map((day) => <span key={day.date}>{formatDay(day.date)}</span>)}
              </div>
            </div>
          </div>
        </>
      )}
    </section>
  )
}

function BookingActivity({ data, loading, pendingApprovals }: { data: DailyBookingStats[]; loading: boolean; pendingApprovals?: number }) {
  const maximum = Math.max(1, ...data.map((day) => Math.max(0, day.totalBookings)))
  return (
    <section className="rounded-2xl border border-[#e2e9e7] bg-[#f0f6f4] p-5 sm:p-6">
      <div className="flex items-start justify-between gap-3">
        <div><p className="mb-1 text-[11px] font-semibold tracking-[.12em] text-[#176f70]">BOOKINGS</p><h2 className="m-0 text-[18px] font-semibold tracking-[-.035em] text-[#172725]">Daily activity</h2></div>
        <span className="grid size-9 place-items-center rounded-xl bg-white text-[#176f70]"><CalendarCheck size={18} strokeWidth={1.8} /></span>
      </div>
      {loading ? <div className="mt-7 h-[170px] animate-pulse rounded-xl bg-white/80" /> : data.length === 0 ? (
        <div className="mt-6 grid min-h-[170px] place-items-center rounded-xl bg-white/75 px-4 text-center text-xs text-[#7d8c89]">No booking activity for this period.</div>
      ) : (
        <div className="mt-7 flex h-[170px] items-end gap-2.5 border-b border-[#d8e4e1] pb-0 sm:gap-3">
          {data.map((day) => {
            const value = Math.max(0, day.totalBookings)
            const height = value ? Math.max(10, (value / maximum) * 126) : 4
            return <div key={day.date} className="flex h-full min-w-0 flex-1 flex-col items-center justify-end gap-2">
              <span className="text-[11px] font-semibold tabular-nums text-[#526662]">{number.format(value)}</span>
              <div className="flex h-[130px] w-full items-end"><div className={`w-full rounded-t-md transition-all ${value ? 'bg-[#21898a] hover:bg-[#176f70]' : 'bg-[#dbe8e5]'}`} style={{ height: `${height}px` }} title={`${formatDay(day.date)}: ${value} bookings`} /></div>
              <span className="mb-2 text-[10px] font-medium tabular-nums text-[#83928f]">{formatDay(day.date).slice(0, 2)}</span>
            </div>
          })}
        </div>
      )}
      <div className="mt-5 flex items-center justify-between border-t border-[#d8e4e1] pt-4">
        <span className="text-xs font-medium text-[#6f817d]">Awaiting approval</span>
        <span className="text-lg font-semibold tabular-nums tracking-tight text-[#172725]">{pendingApprovals == null ? '—' : number.format(pendingApprovals)}</span>
      </div>
    </section>
  )
}

export default function DashboardPage() {
  const dashboard = useQuery({
    queryKey: ['admin', 'dashboard'],
    queryFn: async () => (await apiClient.get<AdminDashboardStats>('/reporting/dashboard')).data,
  })
  const dailyStats = useQuery({
    queryKey: ['admin', 'daily-stats'],
    queryFn: async () => {
      const to = new Date()
      const from = new Date(to)
      from.setDate(from.getDate() - 6)
      const localDate = (date: Date) => `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`
      return (await apiClient.get<DailyBookingStats[]>('/reporting/daily-stats', {
        params: { from: localDate(from), to: localDate(to) },
      })).data
    },
  })
  const vehicles = useQuery({
    queryKey: ['admin', 'fleet'],
    queryFn: async () => (await apiClient.get<AdminVehicle[]>('/fleet/vehicles')).data,
  })

  const rows = vehicles.data ?? []
  const published = rows.filter((vehicle) => vehicle.status === 'Published')
  const recent = [...published].slice(-5).reverse()
  const activity = [...(dailyStats.data ?? [])].sort((a, b) => a.date.localeCompare(b.date))
  const refresh = () => {
    void vehicles.refetch()
    void dashboard.refetch()
    void dailyStats.refetch()
  }

  return (
    <div className="space-y-6 pb-4">
      <section className="relative overflow-hidden rounded-2xl bg-[#142b2a] px-5 py-6 text-white shadow-[0_16px_38px_rgba(22,48,46,.12)] sm:px-7 sm:py-7">
        <div className="pointer-events-none absolute -right-12 -top-24 size-72 rounded-full border-[42px] border-white/[.035]" />
        <div className="relative flex flex-col justify-between gap-5 sm:flex-row sm:items-end">
          <div>
            <p className="mb-2 text-[11px] font-semibold tracking-[.15em] text-[#8bc9bf]">PLATFORM OPERATIONS</p>
            <h1 className="m-0 text-[28px] font-semibold leading-tight tracking-[-.045em] sm:text-[34px]">Overview</h1>
            <p className="mb-0 mt-2 max-w-xl text-[13px] leading-5 text-[#c2d1ce]">A clear view of fleet, bookings and revenue across your rental platform.</p>
          </div>
          <button onClick={refresh} className="inline-flex h-10 items-center justify-center gap-2 self-start rounded-lg border border-white/15 bg-white/[.07] px-3.5 text-xs font-medium text-white transition hover:bg-white/[.13] active:scale-[.98] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#8bc9bf] sm:self-auto">
            <RefreshCw size={15} className={vehicles.isFetching || dashboard.isFetching || dailyStats.isFetching ? 'animate-spin' : ''} /> Refresh data
          </button>
        </div>
      </section>

      {vehicles.isError && <ErrorState message="Could not load fleet data from the API." onRetry={() => void vehicles.refetch()} />}
      {dashboard.isError && <ErrorState message="Could not load reporting data." onRetry={() => void dashboard.refetch()} />}
      {dailyStats.isError && <ErrorState message="Could not load the revenue trend." onRetry={() => void dailyStats.refetch()} />}

      <section className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4" aria-label="Platform metrics">
        <Metric label="Fleet vehicles" value={dashboard.data ? number.format(dashboard.data.totalVehicles) : vehicles.isPending ? '—' : number.format(rows.length)} hint="Vehicles registered on platform" icon={CarFront} featured />
        <Metric label="Active rentals" value={dashboard.data ? number.format(dashboard.data.activeRentals) : '—'} hint="Currently in progress" icon={CalendarCheck} />
        <Metric label="Revenue this month" value={dashboard.data ? currency.format(dashboard.data.totalRevenueThisMonth) : '—'} hint="Rental revenue; deposits excluded" icon={Banknote} />
        <Metric label="Registered users" value={dashboard.data ? number.format(dashboard.data.totalUsers) : '—'} hint="Customer accounts" icon={Users} />
      </section>

      <div className="grid gap-4 xl:grid-cols-[minmax(0,1.75fr)_minmax(280px,.8fr)]">
        <RevenueChart data={activity} loading={dailyStats.isPending} />
        <BookingActivity data={activity} loading={dailyStats.isPending} pendingApprovals={dashboard.data?.pendingApprovalBookings} />
      </div>

      <div className="grid items-start gap-4 xl:grid-cols-[minmax(0,1.65fr)_minmax(280px,.85fr)]">
        <section className="overflow-hidden rounded-2xl border border-[#e2e9e7] bg-white">
          <div className="flex items-center justify-between gap-4 border-b border-[#edf1f0] px-5 py-5 sm:px-6">
            <div><p className="mb-1 text-[11px] font-semibold tracking-[.12em] text-[#176f70]">FLEET</p><h2 className="m-0 text-[18px] font-semibold tracking-[-.035em] text-[#172725]">Recently published</h2><p className="mb-0 mt-1 text-xs text-[#84928f]">Latest vehicles available to customers</p></div>
            <Link to={ROUTES.ADMIN_VEHICLES} className="inline-flex shrink-0 items-center gap-1 text-xs font-semibold text-[#176f70] transition hover:text-[#104f50]">View fleet <ArrowUpRight size={15} /></Link>
          </div>
          {vehicles.isPending ? <div className="space-y-2 p-5">{[0, 1, 2].map((i) => <div key={i} className="h-12 animate-pulse rounded-lg bg-[#f2f6f5]" />)}</div> : recent.length ? (
            <div className="overflow-x-auto">
              <table className="w-full min-w-[480px] text-left text-sm">
                <thead className="bg-[#f8faf9] text-[10px] font-semibold tracking-[.08em] text-[#859390]"><tr><th className="px-5 py-3">VEHICLE</th><th className="px-4 py-3">PLATE</th><th className="px-4 py-3">STATUS</th></tr></thead>
                <tbody>{recent.map((vehicle) => <tr key={vehicle.vehicleId} className="border-t border-[#eef2f1] transition hover:bg-[#fbfcfc]"><td className="px-5 py-3.5"><span className="flex items-center gap-3"><span className="grid size-9 shrink-0 place-items-center rounded-lg bg-[#edf6f4] text-[#176f70]"><CarFront size={17} /></span><span className="font-medium text-[#263734]">{vehicle.brandName} {vehicle.modelName}</span></span></td><td className="px-4 py-3.5 font-mono text-xs font-medium tabular-nums text-[#687a77]">{vehicle.plateNumber}</td><td className="px-4 py-3.5"><span className="inline-flex items-center gap-1.5 text-xs font-medium text-[#4f7561]"><span className="size-1.5 rounded-full bg-[#58a77c]" />{vehicle.status}</span></td></tr>)}</tbody>
              </table>
            </div>
          ) : <div className="grid min-h-40 place-items-center px-6 text-center"><div><span className="mx-auto grid size-10 place-items-center rounded-xl bg-[#edf6f4] text-[#176f70]"><CarFront size={19} /></span><p className="mb-0 mt-3 text-sm font-semibold text-[#425653]">No published vehicles</p><p className="mb-0 mt-1 text-xs text-[#879693]">Published listings will appear here.</p></div></div>}
        </section>

        <section className="rounded-2xl border border-[#e2e9e7] bg-white p-5 sm:p-6">
          <p className="mb-1 text-[11px] font-semibold tracking-[.12em] text-[#176f70]">QUICK ACCESS</p>
          <h2 className="mb-3 mt-0 text-[18px] font-semibold tracking-[-.035em] text-[#172725]">Manage platform</h2>
          <div className="divide-y divide-[#edf1f0]">
            {[
              { to: ROUTES.ADMIN_VEHICLES, label: 'Fleet vehicles', detail: 'Review vehicle listings', icon: CarFront },
              { to: ROUTES.ADMIN_CATALOG, label: 'Vehicle catalog', detail: 'Manage brands and models', icon: Layers3 },
              { to: ROUTES.USERS, label: 'User access', detail: 'Manage customer accounts', icon: Users },
            ].map(({ to, label, detail, icon: Icon }) => <Link key={to} to={to} className="group flex items-center gap-3 py-3.5 transition hover:text-[#176f70]"><span className="grid size-9 shrink-0 place-items-center rounded-lg bg-[#f1f6f5] text-[#52716e] transition group-hover:bg-[#e5f2f0] group-hover:text-[#176f70]"><Icon size={17} /></span><span className="min-w-0 flex-1"><strong className="block text-[13px] font-medium text-[#304440]">{label}</strong><small className="mt-0.5 block text-[11px] text-[#879693]">{detail}</small></span><ArrowRight size={15} className="text-[#9aa8a6] transition group-hover:translate-x-0.5 group-hover:text-[#176f70]" /></Link>)}
          </div>
          <div className="mt-3 flex items-start gap-3 rounded-xl bg-[#f5f8f7] p-3.5"><span className="mt-0.5 grid size-6 shrink-0 place-items-center rounded-md bg-white text-[#71827e]"><Layers3 size={13} /></span><p className="m-0 text-[11px] leading-[1.6] text-[#71827e]">Use vehicle or owner ID lookup to find a specific listing for review.</p></div>
        </section>
      </div>
    </div>
  )
}
