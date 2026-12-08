import { lazy, Suspense, useState } from 'react'
import { NavLink, Outlet, Link, useLocation } from 'react-router-dom'
import { User, ShieldCheck, Car, House, CalendarDays, Bell, CarFront } from 'lucide-react'
import { ROUTES } from '@/shared/constants'
import { cn } from '@/shared/utils'
import { useKycStatus } from '@/features/profile/hooks/useProfile'
import { useAuth } from '@/shared/contexts/AuthContext'

const SearchVehiclesPage = lazy(() => import('@/features/vehicles/pages/SearchVehiclesPage'))

function BottomNav() {
  const location = useLocation()
  const { user } = useAuth()
  const { data: kyc } = useKycStatus(user?.role === 'CUSTOMER')
  const isUnverified = user?.role === 'CUSTOMER' && (!kyc || kyc.status === 'UNVERIFIED')
  const navItems = user?.role === 'OWNER' ? [
    { to: ROUTES.HOME, icon: House, label: 'Home' },
    { to: ROUTES.SEARCH, icon: Car, label: 'Browse' },
    { to: ROUTES.OWNER_DASHBOARD, icon: CarFront, label: 'Workspace' },
    { to: ROUTES.OWNER_VEHICLES, icon: CalendarDays, label: 'Fleet' },
    { to: ROUTES.PROFILE, icon: User, label: 'Account' },
  ] : user ? [
    { to: ROUTES.HOME, icon: House, label: 'Home' },
    { to: ROUTES.SEARCH, icon: Car, label: 'Search' },
    { to: ROUTES.BOOKINGS, icon: CalendarDays, label: 'Trips' },
    { to: ROUTES.NOTIFICATIONS, icon: Bell, label: 'Notifications' },
    { to: ROUTES.PROFILE, icon: User, label: 'Profile' },
  ] : [
    { to: ROUTES.HOME, icon: House, label: 'Home' },
    { to: ROUTES.SEARCH, icon: Car, label: 'Search' },
    { to: ROUTES.PROFILE_AUTH, icon: User, label: 'Profile' },
  ]

  return (
    <nav aria-label="Primary navigation" className="app-bottom-nav fixed bottom-0 inset-x-0 z-50 border-t border-border bg-background safe-area-pb">
      <div className="flex items-stretch max-w-md mx-auto">
        {navItems.map(({ to, icon: Icon, label }) => (
          <NavLink
            key={to}
            to={to}
              end={to === ROUTES.HOME || to === ROUTES.PROFILE || to === ROUTES.BOOKINGS || to === ROUTES.NOTIFICATIONS || to === ROUTES.OWNER_DASHBOARD || to === ROUTES.OWNER_VEHICLES}
            className={({ isActive }) => {
              const itemIsActive = isActive || (['Search', 'Browse'].includes(label) && location.pathname.startsWith('/vehicles/')) || (['Profile', 'Account'].includes(label) && (location.pathname.startsWith(ROUTES.PROFILE_AUTH) || location.pathname.startsWith('/profile/'))) || (label === 'Trips' && location.pathname.startsWith('/booking')) || (label === 'Notifications' && location.pathname.startsWith(ROUTES.NOTIFICATIONS))
              return cn(
                'flex-1 min-h-[50px] flex flex-col items-center justify-center gap-1 py-1.5 relative transition-colors active-press',
                itemIsActive
                  ? 'text-[#1a8a9d]'
                  : 'text-muted-foreground hover:text-foreground'
              )
            }}
          >
            {({ isActive }) => {
              const itemIsActive = isActive || (['Search', 'Browse'].includes(label) && location.pathname.startsWith('/vehicles/')) || (['Profile', 'Account'].includes(label) && (location.pathname.startsWith(ROUTES.PROFILE_AUTH) || location.pathname.startsWith('/profile/'))) || (label === 'Trips' && location.pathname.startsWith('/booking')) || (label === 'Notifications' && location.pathname.startsWith(ROUTES.NOTIFICATIONS))
              return <>
                <div className="relative">
                  <Icon className={cn('size-5 transition-transform', itemIsActive && 'scale-110')} />
                  {/* Unverified dot on profile */}
                  {to === ROUTES.PROFILE && isUnverified && (
                    <span className="absolute -top-0.5 -right-0.5 h-2 w-2 rounded-full bg-amber-500 border border-background" />
                  )}
                </div>
                <span className={cn('text-[10px] font-medium transition-all', itemIsActive && 'font-bold text-[#1a8a9d]')}>
                  {label}
                </span>
                {itemIsActive && (
                  <span className="absolute top-0 inset-x-4 h-0.5 rounded-full bg-[#1a8a9d]" />
                )}
              </>
            }}
          </NavLink>
        ))}
      </div>
    </nav>
  )
}

/**
 * Mobile-first PWA layout with sticky bottom navigation.
 * Formatted with a clean mobile viewport container on desktop.
 */
export function MobileLayout() {
  const { user } = useAuth()
  const location = useLocation()
  const isAdmin = user?.role === 'ADMIN'
  const isOwner = user?.role === 'OWNER'
  const isHome = location.pathname === ROUTES.HOME
  // The map search owns its viewport; authentication screens must remain scrollable
  // when the form and provider buttons are taller than a phone screen.
  const locksViewport = location.pathname === ROUTES.SEARCH
  const [hasVisitedSearch, setHasVisitedSearch] = useState(locksViewport)
  if (locksViewport && !hasVisitedSearch) setHasVisitedSearch(true)

  return (
    <div className="flex h-dvh w-full flex-col overflow-hidden bg-slate-100/70 dark:bg-zinc-950">
      {/* Admins can switch portals without mixing the mobile and admin navigation. */}
      {(isAdmin || isOwner) && (
        <header className="bg-zinc-900 border-b border-zinc-800 text-white px-4 py-2 sticky top-0 z-40 text-xs">
          <div className="max-w-md mx-auto flex items-center justify-between">
            <span className="flex items-center gap-1.5 text-zinc-300 font-medium">
              <span className="size-2 rounded-full bg-cyan-400 animate-pulse" />
              Rental portal · {user.role}
            </span>
            <Link
              to={ROUTES.ADMIN}
              className="inline-flex items-center gap-1 text-cyan-400 hover:text-cyan-300 font-semibold"
            >
              {isAdmin ? <ShieldCheck className="size-3" /> : <CarFront className="size-3" />}
              {isAdmin ? 'Admin workspace' : 'Owner workspace'}
            </Link>
          </div>
        </header>
      )}

      {/* Main mobile viewport */}
      <main className={cn(
        'mobile-main mx-auto min-h-0 w-full max-w-md flex-1 bg-background pb-24 sm:border-x sm:border-border sm:shadow-sm',
        locksViewport ? 'is-viewport-locked overflow-hidden' : 'overflow-y-auto',
        isHome && 'scrollbar-hidden'
      )}>
        {hasVisitedSearch && (
          <div hidden={!locksViewport} className="h-full" aria-hidden={!locksViewport}>
            <Suspense fallback={<div role="status" className="p-6">Loading search…</div>}>
              <SearchVehiclesPage />
            </Suspense>
          </div>
        )}
        {!locksViewport && <Outlet />}
      </main>

      <BottomNav />
    </div>
  )
}
