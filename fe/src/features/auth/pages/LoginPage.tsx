import { useCallback, useEffect, useState } from 'react'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { Link, useLocation } from 'react-router-dom'
import { Eye, EyeOff, User, Lock, Car, AlertCircle } from 'lucide-react'
import { loginSchema, type LoginFormValues } from '../schemas/login.schema'
import { useLogin } from '../hooks/useLogin'
import { Button } from '@/shared/components/ui/Button'
import { Input } from '@/shared/components/ui/Input'
import { FormField } from '@/shared/components/ui/FormField'
import { APP_NAME, ROUTES } from '@/shared/constants'
import { getErrorMessage, getFieldErrors } from '@/shared/lib/query-client'
import { GoogleSignInButton } from '../components/GoogleSignInButton'
import { useGoogleLogin } from '../hooks/useGoogleLogin'

export default function LoginPage() {
  const [showPassword, setShowPassword] = useState(false)
  const location = useLocation()
  const isOwnerLogin = location.pathname === ROUTES.OWNER_LOGIN
  const isStandaloneLogin = location.pathname === ROUTES.LOGIN || isOwnerLogin
  const { mutate: login, isPending, error } = useLogin()
  const googleLogin = useGoogleLogin()
  const handleGoogleCredential = useCallback((credential: string) => { void googleLogin(credential) }, [googleLogin])

  const {
    register,
    handleSubmit,
    setError,
    formState: { errors },
  } = useForm<LoginFormValues>({
    resolver: zodResolver(loginSchema),
    defaultValues: { username: '', password: '' },
  })

  useEffect(() => {
    if (!error) return
    Object.entries(getFieldErrors(error)).forEach(([field, messages]) => {
      const name = field.toLowerCase()
      if ((name === 'username' || name === 'password') && messages[0]) {
        setError(name, { type: 'server', message: messages[0] })
      }
    })
  }, [error, setError])

  const onSubmit = (values: LoginFormValues) => login(values)

  return (
    <div className={`flex ${isStandaloneLogin ? 'min-h-dvh' : 'min-h-[calc(100dvh-6rem)]'} flex-col items-center justify-center gap-5 p-4 sm:gap-6 sm:p-6 lg:p-8`}>
      <div className="flex w-full max-w-md items-center justify-center gap-2.5 md:max-w-5xl">
        <span className="grid size-10 place-items-center rounded-xl bg-[#287f7e] text-white"><Car className="size-5" aria-hidden="true" /></span>
        <span className="text-lg font-bold tracking-tight text-foreground">{APP_NAME}</span>
      </div>
      {/* Centered Card Container */}
      <div className="grid w-full max-w-md grid-cols-1 overflow-hidden rounded-2xl border border-[#d9e0df] bg-white dark:border-zinc-800 dark:bg-zinc-900 md:max-w-5xl md:grid-cols-12">
        {/* Left Column (Brand & Benefits - Desktop only) */}
        <div className="hidden flex-col justify-between bg-[#142222] p-9 text-white md:col-span-5 md:flex lg:p-12">
          <div className="my-12 max-w-sm">
            <p className="mb-4 text-[11px] font-bold uppercase tracking-[.14em] text-[#8fb8b4]">{isOwnerLogin ? 'OWNER OPERATIONS' : 'VEHICLE RENTALS'}</p>
            <h1 className="text-[32px] font-bold leading-[1.12] tracking-[-.045em] text-white lg:text-[38px]">
              {isOwnerLogin ? 'Your fleet and bookings, in one workspace.' : 'A simpler way to rent a vehicle.'}
            </h1>
            <p className="mb-0 mt-4 max-w-[34ch] text-sm font-medium leading-6 text-[#bdc9c7]">
              {isOwnerLogin ? 'Manage vehicle listings, respond to booking requests and review your earnings.' : 'Find a vehicle, arrange your booking and keep your trip details together.'}
            </p>
          </div>

          <p className="mb-0 border-t border-white/15 pt-4 text-[11px] font-medium text-[#9bb0ae]">{isOwnerLogin ? 'Approved owner accounts only' : 'Your account · bookings · vehicle details'}</p>
        </div>

        {/* Right Form Column (App Native Form) */}
        <div className="flex flex-col justify-center bg-white p-6 dark:bg-zinc-900 sm:p-9 lg:p-12 md:col-span-7">
          {/* Segmented Control Switcher (Login / Register) */}
          {isOwnerLogin ? (
            <div className="mb-6 grid grid-cols-2 border-b border-slate-200 dark:border-zinc-700">
              <span aria-current="page" className="flex min-h-11 items-center justify-center border-b-2 border-[#287f7e] px-3 text-[13px] font-bold text-[#173b3d] dark:text-white">
                Owner
              </span>
              <Link to={ROUTES.LOGIN} className="flex min-h-11 items-center justify-center px-3 text-[13px] font-semibold text-slate-600 transition hover:text-[#173b3d] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#287f7e] dark:text-zinc-300 dark:hover:text-white">
                Customer sign in
              </Link>
            </div>
          ) : (
            <div className="mb-6 grid grid-cols-2 border-b border-slate-200 dark:border-zinc-700">
              <span aria-current="page" className="flex min-h-11 items-center justify-center border-b-2 border-[#287f7e] text-[13px] font-bold text-[#173b3d] dark:text-white">Sign in</span>
              <Link to={isStandaloneLogin ? ROUTES.REGISTER : `${ROUTES.PROFILE_AUTH}?mode=register`} state={location.state} className="flex min-h-11 items-center justify-center text-[13px] font-semibold text-slate-600 transition hover:text-[#173b3d] dark:text-zinc-300 dark:hover:text-white">Sign Up</Link>
            </div>
          )}

          {/* Form */}
          <form onSubmit={handleSubmit(onSubmit)} className="space-y-3.5" noValidate>
            <FormField htmlFor="username" label="Email / Phone number" error={errors.username?.message}>
              <div className="relative">
                <User className="absolute left-3.5 top-1/2 -translate-y-1/2 size-4 text-zinc-400 pointer-events-none" />
                <Input
                  id="username"
                  placeholder="Email or phone number"
                  autoComplete="username"
                  aria-invalid={!!errors.username}
                  aria-describedby={errors.username ? 'username-error' : undefined}
                  autoFocus
                  className="h-12 rounded-lg bg-slate-50 dark:bg-zinc-800/60 pl-10 text-sm font-semibold focus-visible:border-[#287f7e]"
                  {...register('username')}
                />
              </div>
            </FormField>

            <FormField
              htmlFor="password"
              label="Password"
              rightAction={!isOwnerLogin ? <Link to="/forgot-password" className="font-semibold text-[#176f70] underline-offset-2 transition-colors hover:text-[#125d5e] hover:underline">Forgot password?</Link> : undefined}
              error={errors.password?.message}
            >
              <div className="relative">
                <Lock className="absolute left-3.5 top-1/2 -translate-y-1/2 size-4 text-zinc-400 pointer-events-none" />
                <Input
                  id="password"
                  type={showPassword ? 'text' : 'password'}
              placeholder="••••••••"
                  autoComplete="current-password"
                  aria-invalid={!!errors.password}
                  aria-describedby={errors.password ? 'password-error' : undefined}
                  className="h-12 rounded-lg bg-slate-50 dark:bg-zinc-800/60 pl-10 pr-10 text-sm font-semibold focus-visible:border-[#287f7e]"
                  {...register('password')}
                />
                <button
                  type="button"
                  onClick={() => setShowPassword((v) => !v)}
                  className="absolute right-1 top-1/2 flex size-11 -translate-y-1/2 items-center justify-center rounded-lg text-zinc-500 hover:bg-muted hover:text-zinc-700 dark:hover:text-zinc-200"
                  aria-label={showPassword ? 'Hide password' : 'Show password'}
                >
                  {showPassword ? <EyeOff className="size-4" /> : <Eye className="size-4" />}
                </button>
              </div>
            </FormField>

            {error && <p className="auth-form-error" role="alert"><AlertCircle size={16} />{getErrorMessage(error)}</p>}
            <Button
              type="submit"
              loading={isPending}
              className="mt-5 h-12 w-full rounded-lg bg-[#176f70] text-sm font-semibold text-white shadow-none transition-colors hover:bg-[#125d5e] active-press"
            >
              Sign In
            </Button>
          </form>
          {!isOwnerLogin && <div className="mt-1.5"><GoogleSignInButton onCredential={handleGoogleCredential} /></div>}
        </div>
      </div>

    </div>
  )
}
