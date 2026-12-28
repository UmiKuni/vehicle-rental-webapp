import { lazy, Suspense } from 'react'
import { createBrowserRouter, Navigate, RouterProvider } from 'react-router-dom'
import { ROUTES } from '@/shared/constants'
import { ProtectedRoute, OwnerEntryRoute, OwnerLoginRoute, OwnerRoute } from './ProtectedRoute'
import { AdminPortalRedirect } from './AdminPortalRedirect'
import { MobileLayout } from '@/app/layouts/MobileLayout'

// Lazy loaded pages
const LoginPage        = lazy(() => import('@/features/auth/pages/LoginPage'))
const RegisterPage     = lazy(() => import('@/features/auth/pages/RegisterPage'))
const AuthActionPage = lazy(() => import('@/features/auth/pages/AuthActionPage'))
const AuthPage = lazy(() => import('@/features/auth/pages/AuthPage'))
const NotFoundPage     = lazy(() => import('@/features/not-found/pages/NotFoundPage'))
const ProfilePage      = lazy(() => import('@/features/profile/pages/ProfilePage'))
const ProfileEditPage  = lazy(() => import('@/features/profile/pages/ProfileEditPage'))
const VerificationTermsPage = lazy(() => import('@/features/profile/pages/VerificationTermsPage'))
const OwnerOnboardingPage = lazy(() => import('@/features/profile/pages/OwnerOnboardingPage'))
const IdentityVerificationPage = lazy(() => import('@/features/profile/pages/IdentityVerificationPage'))
const LicenseVerificationPage = lazy(() => import('@/features/profile/pages/LicenseVerificationPage'))
const HomePage = lazy(() => import('@/features/home/pages/HomePage'))
const VehicleDetailPage = lazy(() => import('@/features/vehicles/pages/VehicleDetailPage'))
const MyBookingsPage   = lazy(() => import('@/features/bookings/pages/MyBookingsPage'))
const BookingDetailPage = lazy(() => import('@/features/bookings/pages/BookingDetailPage'))
const HandoverPage = lazy(() => import('@/features/bookings/pages/HandoverPage'))
const BookingPaymentPage = lazy(() => import('@/features/payments/pages/BookingPaymentPage'))
const PaymentResultPage = lazy(() => import('@/features/payments/pages/PaymentResultPage'))
const SettlementPage = lazy(() => import('@/features/payments/pages/SettlementPage'))
const NotificationsPage = lazy(() => import('@/features/notifications/pages/NotificationsPage'))
const OwnerDashboardPage = lazy(() => import('@/features/owner/pages/OwnerDashboardPage'))
const OwnerBookingsPage = lazy(() => import('@/features/owner/pages/OwnerBookingsPage'))
const OwnerVehiclesPage = lazy(() => import('@/features/owner/pages/OwnerVehiclesPage'))
const SupportPage = lazy(() => import('@/features/support/pages/SupportPage'))
const OwnerLayout = lazy(() => import('@/app/layouts/OwnerLayout').then((module) => ({ default: module.OwnerLayout })))

function PageLoader() {
  return (
    <div role="status" aria-live="polite" aria-label="Loading page" className="flex h-[60vh] items-center justify-center">
      <div aria-hidden="true" className="size-8 animate-spin rounded-full border-4 border-primary border-t-transparent" />
      <span className="sr-only">Loading page…</span>
    </div>
  )
}

function wrap(Page: React.ComponentType) {
  return (
    <Suspense fallback={<PageLoader />}>
      <Page />
    </Suspense>
  )
}

const router = createBrowserRouter([
  { path: ROUTES.LOGIN, element: wrap(LoginPage) },
  { path: ROUTES.REGISTER, element: wrap(RegisterPage) },
  { path: '/verify-email', element: <Suspense fallback={<PageLoader />}><AuthActionPage action="verify-email" /></Suspense> },
  { path: '/forgot-password', element: <Suspense fallback={<PageLoader />}><AuthActionPage action="forgot-password" /></Suspense> },
  { path: '/reset-password', element: <Suspense fallback={<PageLoader />}><AuthActionPage action="reset-password" /></Suspense> },
  { path: '/admin/*', element: <AdminPortalRedirect /> },
  { path: '/dashboard/*', element: <AdminPortalRedirect /> },
  { path: '/users', element: <AdminPortalRedirect /> },
  { path: ROUTES.OWNER, element: <OwnerEntryRoute /> },
  { path: ROUTES.OWNER_LOGIN, element: <OwnerLoginRoute />, children: [{ index: true, element: wrap(LoginPage) }] },

  {
    element: <OwnerRoute />,
    children: [{
      element: <Suspense fallback={<PageLoader />}><OwnerLayout /></Suspense>,
      children: [
        { path: ROUTES.OWNER_DASHBOARD, element: wrap(OwnerDashboardPage) },
        { path: ROUTES.OWNER_BOOKINGS, element: wrap(OwnerBookingsPage) },
        { path: ROUTES.OWNER_VEHICLES, element: wrap(OwnerVehiclesPage) },
        { path: ROUTES.OWNER_SUPPORT, element: wrap(SupportPage) },
        { path: '/owner/bookings/:bookingId/pickup', element: wrap(HandoverPage) },
        { path: '/owner/bookings/:bookingId/return', element: wrap(HandoverPage) },
      ],
    }],
  },

  // ── Customer and owner routes ──────────────────────────────────────────────
  // ── Mobile PWA layout (Public vehicle browsing + Protected user pages) ────
  {
    element: <MobileLayout />,
    children: [
      { path: ROUTES.HOME, element: wrap(HomePage) },
      { path: ROUTES.PROFILE_AUTH, element: wrap(AuthPage) },
      // 1. PUBLIC: Guests & customers can browse and search vehicles
      {
        path: ROUTES.SEARCH,
        // The mobile layout retains Search across tab navigation.
        element: null,
      },
      {
        path: '/vehicles/:vehicleId',
        element: wrap(VehicleDetailPage),
      },

      // Customer booking/payment flows are not available in the owner portal.
      {
        element: <ProtectedRoute allowedRoles={['CUSTOMER']} />,
        children: [
          { path: ROUTES.BOOKINGS, element: wrap(MyBookingsPage) },
          { path: ROUTES.SUPPORT, element: wrap(SupportPage) },
          { path: '/booking/:bookingId', element: wrap(BookingDetailPage) },
          { path: '/bookings/:bookingId', element: wrap(BookingDetailPage) },
          { path: '/bookings/:bookingId/payment', element: wrap(BookingPaymentPage) },
          { path: '/payments/result', element: wrap(PaymentResultPage) },
          { path: '/bookings/:bookingId/pickup', element: wrap(HandoverPage) },
          { path: '/bookings/:bookingId/return', element: wrap(HandoverPage) },
          { path: '/bookings/:bookingId/settlement', element: wrap(SettlementPage) },
        ],
      },
      {
        element: <ProtectedRoute allowedRoles={['CUSTOMER']} />,
        children: [
          { path: ROUTES.NOTIFICATIONS, element: wrap(NotificationsPage) },
        ],
      },
      {
        element: <ProtectedRoute allowedRoles={['CUSTOMER', 'OWNER']} />,
        children: [
          { path: ROUTES.OWNER_ONBOARDING, element: wrap(OwnerOnboardingPage) },
        ],
      },
      {
        element: <ProtectedRoute />,
        children: [
          { path: ROUTES.PROFILE,  element: wrap(ProfilePage) },
          { path: ROUTES.PROFILE_EDIT, element: wrap(ProfileEditPage) },
        ],
      },
    ],
  },

  // ── KYC wizard: full-screen, protected ──────────────────────────────────────
  {
    element: <ProtectedRoute allowedRoles={['CUSTOMER']} />,
    children: [
      { path: ROUTES.PROFILE_VERIFY, element: wrap(VerificationTermsPage) },
      { path: ROUTES.VERIFY_IDENTITY, element: wrap(IdentityVerificationPage) },
      { path: ROUTES.VERIFY_LICENSE, element: wrap(LicenseVerificationPage) },
      { path: '/profile/verify', element: <Navigate to={ROUTES.PROFILE_VERIFY} replace /> },
    ],
  },

  // ── 404 ────────────────────────────────────────────────────────────────────
  {
    path: '*',
    element: wrap(NotFoundPage),
  },
])

export function AppRouter() {
  return <RouterProvider router={router} />
}
