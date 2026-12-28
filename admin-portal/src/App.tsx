import { useEffect, useMemo, useState } from 'react'
import { Link, Navigate, NavLink, Route, Routes, useLocation } from 'react-router-dom'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, ArrowUpRight, Building2, CarFront, ChevronRight, Eye, EyeOff, FileCheck2, Layers3, LayoutDashboard, LifeBuoy, Lock, LogOut, ScrollText, ShieldCheck, User, Users } from 'lucide-react'
import { api, session, signIn, signOut } from './api'
import type { Identity } from './api'
import { Failure, Loading } from './ui'
import { AuthProvider } from '@/shared/contexts/AuthContext'
import { ROUTES } from '@/shared/constants'
import DashboardPage from '@/features/dashboard/pages/DashboardPage'
import AdminVehiclesPage from '@/features/admin/pages/AdminVehiclesPage'
import AdminCatalogPage from '@/features/admin/pages/AdminCatalogPage'
import AdminUsersPage from '@/features/admin/pages/AdminUsersPage'
import IdentityVerificationsPage from '@/features/admin/pages/IdentityVerificationsPage'
import OwnerOnboardingsPage from '@/features/admin/pages/OwnerOnboardingsPage'
import AuditLogPage from '@/features/admin/pages/AuditLogPage'
import SupportTicketsPage from '@/features/admin/pages/SupportTicketsPage'

const navigation = [
  { label: 'WORKSPACE', items: [{ to: ROUTES.DASHBOARD, label: 'Overview', icon: LayoutDashboard, end: true }] },
  { label: 'FLEET OPERATIONS', items: [
    { to: ROUTES.ADMIN_VEHICLES, label: 'Fleet vehicles', icon: CarFront, end: false },
    { to: ROUTES.ADMIN_CATALOG, label: 'Vehicle catalog', icon: Layers3, end: false },
  ] },
  { label: 'ACCESS MANAGEMENT', items: [
    { to: ROUTES.USERS, label: 'User access', icon: Users, end: false },
    { to: ROUTES.ADMIN_VERIFICATIONS, label: 'Identity review', icon: FileCheck2, end: false },
    { to: ROUTES.OWNER_ONBOARDINGS, label: 'Owner requests', icon: Building2, end: false },
  ] },
  { label: 'CUSTOMER CARE', items: [{ to: ROUTES.SUPPORT, label: 'Support tickets', icon: LifeBuoy, end: false }] },
  { label: 'SECURITY', items: [{ to: ROUTES.AUDIT, label: 'Audit log', icon: ScrollText, end: false }] },
]

const pageNames: Record<string, string> = {
  [ROUTES.DASHBOARD]: 'Overview',
  [ROUTES.ADMIN_VEHICLES]: 'Fleet vehicles',
  [ROUTES.ADMIN_CATALOG]: 'Vehicle catalog',
  [ROUTES.USERS]: 'User access',
  [ROUTES.ADMIN_VERIFICATIONS]: 'Identity review',
  [ROUTES.OWNER_ONBOARDINGS]: 'Owner requests',
  [ROUTES.SUPPORT]: 'Support tickets',
  [ROUTES.AUDIT]: 'Audit log',
}

function getInitials(name: string) {
  return name.split(/\s+/).filter(Boolean).map(part => part[0]).join('').toUpperCase().slice(0, 2)
}

function Login({ onSuccess }: { onSuccess: () => void }) {
  const [identifier, setIdentifier] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<unknown>(null)
  const [busy, setBusy] = useState(false)
  const [showPassword, setShowPassword] = useState(false)

  async function submit(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await signIn(identifier, password)
      onSuccess()
    } catch (reason) {
      setError(reason)
    } finally {
      setBusy(false)
    }
  }

  return <main className="flex min-h-dvh items-center justify-center bg-slate-100 p-4 sm:p-6 lg:p-8">
    <div className="w-full max-w-[430px] rounded-2xl border border-[#d9e0df] bg-white p-6 shadow-[0_18px_55px_rgba(18,39,38,.12)] sm:p-8">
        <div className="mb-7 flex items-center gap-3"><span className="grid size-10 place-items-center rounded-lg bg-[#287f7e] text-white"><CarFront size={20} /></span><div><p className="m-0 text-sm font-bold tracking-tight text-[#172321]">Vehicle Rental</p><p className="m-0 mt-0.5 text-[10px] font-bold tracking-[.12em] text-[#74827f]">ADMIN PORTAL</p></div></div>
        <div className="mb-6"><h1 className="m-0 text-[24px] font-bold tracking-[-.035em] text-[#172321]">Admin sign in</h1><p className="mb-0 mt-2 text-[13px] leading-5 text-slate-500">Manage fleet and platform operations.</p></div>
        <form onSubmit={submit} className="admin-login-form space-y-3.5">
          <label className="m-0 flex flex-col gap-2 text-xs font-semibold text-[#34433f]">Email / Phone number<div className="relative w-full"><User className="pointer-events-none absolute left-3.5 top-1/2 size-4 -translate-y-1/2 text-zinc-400" /><input className="h-12 w-full rounded-lg border border-slate-200 bg-slate-50 pl-10 pr-3 text-sm font-semibold text-[#202e29] focus:border-[#287f7e] focus:outline-none focus:ring-2 focus:ring-[#287f7e]/15" autoComplete="username" autoFocus value={identifier} onChange={event => setIdentifier(event.target.value)} required /></div></label>
          <label className="m-0 flex flex-col gap-2 text-xs font-semibold text-[#34433f]">Password<div className="relative w-full"><Lock className="pointer-events-none absolute left-3.5 top-1/2 size-4 -translate-y-1/2 text-zinc-400" /><input className="h-12 w-full rounded-lg border border-slate-200 bg-slate-50 pl-10 pr-12 text-sm font-semibold text-[#202e29] focus:border-[#287f7e] focus:outline-none focus:ring-2 focus:ring-[#287f7e]/15" type={showPassword ? 'text' : 'password'} autoComplete="current-password" value={password} onChange={event => setPassword(event.target.value)} required /><button type="button" onClick={() => setShowPassword(value => !value)} aria-label={showPassword ? 'Hide password' : 'Show password'} className="absolute right-1 top-1/2 grid size-10 -translate-y-1/2 place-items-center rounded-lg text-zinc-500 hover:bg-slate-100">{showPassword ? <EyeOff size={16} /> : <Eye size={16} />}</button></div></label>
          {error != null && <Failure error={error} />}
          <button className="mt-5 inline-flex h-12 w-full items-center justify-center gap-2 rounded-lg bg-[#176f70] text-sm font-semibold text-white transition-colors hover:bg-[#125d5e] disabled:opacity-60" disabled={busy}>{busy ? 'Signing in…' : 'Sign in'}<ArrowUpRight size={16} /></button>
        </form>
    </div>
  </main>
}

export function App() {
  const client = useQueryClient()
  const location = useLocation()
  const [hasSession, setHasSession] = useState(() => !!session.read())
  const identity = useQuery({
    queryKey: ['identity'],
    queryFn: async () => (await api.get<Identity>('/users/me')).data,
    enabled: hasSession,
    retry: false,
  })

  useEffect(() => {
    const expire = () => { setHasSession(false); client.clear() }
    window.addEventListener('admin-session-expired', expire)
    return () => window.removeEventListener('admin-session-expired', expire)
  }, [client])

  const currentPage = useMemo(() => pageNames[location.pathname] ?? 'Admin workspace', [location.pathname])

  async function logout() {
    const request = signOut()
    setHasSession(false)
    client.clear()
    try { await request } catch { /* The local session is already cleared. */ }
  }

  if (!hasSession) return <Login onSuccess={() => { client.clear(); setHasSession(true) }} />
  if (identity.isPending) return <main className="login-page"><Loading /></main>
  if (identity.isError || identity.data.role?.toUpperCase() !== 'ADMIN') return <main className="login-page"><div className="login-card"><h1>Access unavailable</h1><Failure error={identity.error ?? new Error('An administrator account is required.')} retry={() => void identity.refetch()} /><button className="button secondary" onClick={() => void logout()}>Back to sign in</button></div></main>

  return <AuthProvider value={{ user: identity.data }}>
    <div className="admin-workspace min-h-dvh bg-[#f4f6f7] text-[#172321] lg:flex">
      <aside className="flex shrink-0 flex-col bg-[#101719] text-white lg:fixed lg:inset-y-0 lg:w-[264px]">
        <Link to={ROUTES.DASHBOARD} className="flex h-[68px] items-center gap-3 border-b border-white/[.08] px-4 lg:h-[82px] lg:px-6">
          <span className="grid size-10 place-items-center rounded-md bg-[#287f7e] text-white"><CarFront size={20} strokeWidth={2} /></span>
          <span className="min-w-0 text-[15px] font-semibold tracking-[-.025em] text-white">Vehicle Rental<small className="mt-1 block text-[9px] font-medium tracking-[.2em] text-[#6f8584]">ADMIN CONSOLE</small></span>
        </Link>
        <nav aria-label="Admin navigation" className="flex gap-2 overflow-x-auto px-3 py-2 lg:grid lg:gap-7 lg:overflow-visible lg:px-4 lg:py-7">
          {navigation.map(group => <section key={group.label} className="shrink-0 lg:shrink">
            <p className="mb-2.5 hidden px-3 text-[10px] font-semibold tracking-[.14em] text-[#1db0ba] lg:block">{group.label}</p>
            <div className="flex gap-1 lg:grid">{group.items.map(({ to, label, icon: Icon, end }) => <NavLink key={to} to={to} end={end} className={({ isActive }) => `group relative flex min-h-[40px] shrink-0 items-center gap-2 rounded-lg px-2.5 text-[12px] font-normal transition-all duration-200 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#38c4c7] lg:min-h-[46px] lg:shrink lg:gap-3 lg:px-3 lg:text-[14px] ${isActive ? 'bg-[#1b3435] font-medium text-white shadow-[inset_3px_0_0_#20b2ba]' : 'text-[#d5dfdd] hover:bg-[#1b3435] hover:text-white'}`}><Icon size={19} strokeWidth={1.8} className="shrink-0" /><span>{label}</span><ChevronRight className="ml-auto opacity-0 transition group-hover:translate-x-0.5 group-hover:opacity-80" size={15} /></NavLink>)}</div>
          </section>)}
        </nav>
        <div className="mt-auto border-t border-white/[.08] p-2 lg:p-4">
          <p className="mb-3 hidden items-center gap-2 border-b border-white/[.08] pb-4 text-[11px] text-[#91a4a2] lg:flex"><ShieldCheck size={15} className="text-[#8fb8b4]" /> Changes apply to the live platform</p>
          <div className="flex items-center gap-3 border-t border-white/[.08] px-1 pt-4"><span className="grid size-10 shrink-0 place-items-center rounded-md bg-[#31504d] text-sm font-bold text-white">{getInitials(identity.data.fullName || 'Admin')}</span><div className="min-w-0 flex-1"><p className="m-0 truncate text-[13px] font-bold text-white">{identity.data.fullName || 'Administrator'}</p><p className="mb-0 mt-0.5 text-[11px] font-medium text-[#839494]">{identity.data.role}</p></div><button onClick={() => void logout()} title="Sign out" aria-label="Sign out" className="grid size-9 shrink-0 place-items-center rounded-lg text-[#91a2a2] transition hover:bg-red-500/10 hover:text-red-300 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#38c4c7]"><LogOut size={17} /></button></div>
        </div>
      </aside>
      <section className="min-w-0 flex-1 lg:ml-[264px]">
        <header className="sticky top-0 z-20 flex min-h-[74px] items-center justify-between gap-3 border-b border-[#e3e9e9] bg-white/95 px-3 backdrop-blur md:px-5 xl:px-6">
          <div className="min-w-0"><p className="m-0 text-[10px] font-bold uppercase tracking-[.15em] text-[#82908f]">Administration <span className="px-1.5 text-[#bbc4c3]">/</span><span className="font-extrabold text-[#4b5c5a]">{currentPage}</span></p><p className="mb-0 mt-1 text-[15px] font-extrabold tracking-[-.02em] text-[#1c2b29]">{currentPage}</p></div>
          <div className="flex shrink-0 items-center gap-2 sm:gap-4"><a href={import.meta.env.VITE_CUSTOMER_APP_URL || 'http://localhost:3000'} className="inline-flex h-10 items-center gap-2 rounded-lg border border-[#dce5e4] bg-white px-3.5 text-xs font-bold text-[#405553] transition hover:border-[#9dc9c8] hover:bg-[#f4fafa]"><ArrowLeft size={15} /><span className="hidden sm:inline">User portal</span><span className="sm:hidden">User</span></a><span className="hidden h-8 w-px bg-[#e6ebea] sm:block" /><div className="hidden min-w-0 sm:block"><p className="m-0 max-w-44 truncate text-xs font-bold text-[#273633]">{identity.data.fullName}</p><p className="mb-0 mt-0.5 text-[10px] font-semibold text-[#82908f]">Administrator</p></div><span className="grid size-9 shrink-0 place-items-center rounded-lg bg-[#e3f2f1] text-xs font-extrabold text-[#167b7d] sm:hidden">{getInitials(identity.data.fullName || 'Admin')}</span></div>
        </header>
        <main className="mx-auto w-full max-w-[1560px] px-3 pb-8 pt-4 md:px-5 md:pb-9 md:pt-5 xl:px-6"><Routes>
          <Route path="/" element={<Navigate to={ROUTES.DASHBOARD} replace />} />
          <Route path={ROUTES.DASHBOARD} element={<DashboardPage />} />
          <Route path={ROUTES.ADMIN_VEHICLES} element={<AdminVehiclesPage />} />
          <Route path={ROUTES.ADMIN_CATALOG} element={<AdminCatalogPage />} />
          <Route path={ROUTES.USERS} element={<AdminUsersPage />} />
          <Route path={ROUTES.ADMIN_VERIFICATIONS} element={<IdentityVerificationsPage />} />
          <Route path={ROUTES.OWNER_ONBOARDINGS} element={<OwnerOnboardingsPage />} />
          <Route path={ROUTES.SUPPORT} element={<SupportTicketsPage />} />
          <Route path={ROUTES.AUDIT} element={<AuditLogPage />} />
          <Route path="*" element={<Navigate to={ROUTES.DASHBOARD} replace />} />
        </Routes></main>
        <footer className="mt-auto flex justify-between px-3 py-5 text-[10px] text-[#9ba59e] md:px-5 xl:px-6">Vehicle Rental<span>Admin workspace</span></footer>
      </section>
    </div>
  </AuthProvider>
}
