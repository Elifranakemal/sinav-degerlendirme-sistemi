import { X, Check, Loader2, Info, AlertTriangle } from 'lucide-react'
import type { ButtonHTMLAttributes, InputHTMLAttributes, ReactNode } from 'react'

type Variant = 'primary' | 'cta' | 'secondary' | 'danger' | 'ghost'

const variants: Record<Variant, string> = {
  primary: 'bg-brand hover:bg-brand-dark text-gray-900',
  cta: 'bg-cta hover:brightness-95 text-gray-900 shadow-sm',
  secondary: 'bg-gray-100 hover:bg-gray-200 text-gray-800 border border-gray-300',
  danger: 'bg-red-100 hover:bg-red-200 text-red-600',
  ghost: 'hover:bg-gray-100 text-gray-700',
}

export function Button({
  variant = 'primary',
  loading,
  className = '',
  children,
  ...rest
}: ButtonHTMLAttributes<HTMLButtonElement> & { variant?: Variant; loading?: boolean }) {
  return (
    <button
      {...rest}
      disabled={rest.disabled || loading}
      className={`inline-flex items-center justify-center gap-2 rounded-lg px-4 py-2 text-sm font-semibold transition disabled:cursor-not-allowed disabled:opacity-50 ${variants[variant]} ${className}`}
    >
      {loading && <Loader2 className="size-4 animate-spin" />}
      {children}
    </button>
  )
}

export function Card({ title, actions, children, className = '' }: { title?: ReactNode; actions?: ReactNode; children: ReactNode; className?: string }) {
  return (
    <section className={`rounded-2xl border border-gray-200 bg-white ${className}`}>
      {(title || actions) && (
        <header className="flex flex-wrap items-center justify-between gap-3 px-6 pt-5 pb-3">
          {title && <h2 className="text-lg font-medium">{title}</h2>}
          {actions && <div className="flex flex-wrap gap-2">{actions}</div>}
        </header>
      )}
      <div className="px-6 pb-6">{children}</div>
    </section>
  )
}

export function Input({ label, className = '', ...rest }: InputHTMLAttributes<HTMLInputElement> & { label?: string }) {
  const input = (
    <input
      {...rest}
      className={`w-full rounded-lg border border-gray-200 bg-gray-50 px-3 py-2 text-sm outline-none focus:border-brand focus:ring-2 focus:ring-brand/30 ${className}`}
    />
  )
  if (!label) return input
  return (
    <label className="block">
      <span className="mb-1.5 block text-sm font-semibold text-gray-800">{label}</span>
      {input}
    </label>
  )
}

export function Modal({ title, subtitle, onClose, children, wide }: { title: string; subtitle?: string; onClose: () => void; children: ReactNode; wide?: boolean }) {
  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4" onClick={onClose}>
      <div
        role="dialog"
        aria-modal="true"
        aria-label={title}
        className={`max-h-[90vh] w-full overflow-auto rounded-xl bg-gray-50 p-6 shadow-xl ${wide ? 'max-w-3xl' : 'max-w-xl'}`}
        onClick={(e) => e.stopPropagation()}
      >
        <div className="mb-4 flex items-start justify-between gap-4">
          <div>
            <h3 className="text-lg font-medium">{title}</h3>
            {subtitle && <p className="mt-1 text-sm text-gray-600">{subtitle}</p>}
          </div>
          <button onClick={onClose} className="rounded p-1 hover:bg-gray-200" aria-label="Kapat">
            <X className="size-4" />
          </button>
        </div>
        {children}
      </div>
    </div>
  )
}

export function Alert({ kind = 'info', children }: { kind?: 'info' | 'warn' | 'error' | 'success'; children: ReactNode }) {
  const styles = {
    info: 'border-blue-200 bg-blue-50 text-blue-900',
    warn: 'border-amber-200 bg-amber-50 text-amber-800',
    error: 'border-red-200 bg-red-50 text-red-700',
    success: 'border-green-200 bg-green-50 text-green-800',
  }[kind]
  const Icon = kind === 'info' ? Info : kind === 'success' ? Check : AlertTriangle
  return (
    <div className={`flex items-start gap-2 rounded-xl border px-4 py-3 text-sm ${styles}`}>
      <Icon className="mt-0.5 size-4 shrink-0" />
      <div>{children}</div>
    </div>
  )
}

export function Spinner({ label = 'Yükleniyor…' }: { label?: string }) {
  return (
    <div className="flex items-center justify-center gap-2 py-16 text-gray-500">
      <Loader2 className="size-5 animate-spin" /> {label}
    </div>
  )
}

export function Stepper({ steps, current, done }: { steps: string[]; current: number; done: number }) {
  return (
    <ol className="mx-auto flex max-w-4xl items-start justify-between px-2 py-6">
      {steps.map((label, i) => {
        const n = i + 1
        const isDone = n <= done && n !== current
        const isCurrent = n === current
        return (
          <li key={label} className="flex flex-1 items-start last:flex-none">
            <div className="flex w-24 flex-col items-center text-center">
              <span
                className={`flex size-12 items-center justify-center rounded-full border text-base ${
                  isCurrent ? 'border-brand bg-brand text-gray-900' : isDone ? 'border-ok bg-ok text-white' : 'border-gray-300 bg-white text-gray-400'
                }`}
              >
                {n}
              </span>
              <span className="mt-2 text-xs text-gray-600">{label}</span>
            </div>
            {n < steps.length && <span className={`mt-6 h-0.5 flex-1 ${n < Math.max(done, current) ? 'bg-ok' : 'bg-gray-300'}`} />}
          </li>
        )
      })}
    </ol>
  )
}

export function StatTile({ label, value, icon, tone }: { label: string; value: ReactNode; icon: ReactNode; tone: string }) {
  return (
    <div className="flex items-start justify-between rounded-2xl border border-gray-200 bg-white p-4">
      <div>
        <div className="text-[11px] font-semibold tracking-wide text-gray-500 uppercase">{label}</div>
        <div className="mt-1 text-xl font-semibold">{value}</div>
      </div>
      <span className={`flex size-9 items-center justify-center rounded-full ${tone}`}>{icon}</span>
    </div>
  )
}

export function errorMessage(e: unknown) {
  return e instanceof Error ? e.message : 'Beklenmeyen bir hata oluştu.'
}

export const fmt = (n: number | null | undefined, digits = 1) =>
  n === null || n === undefined ? '-' : n.toLocaleString('tr-TR', { maximumFractionDigits: digits, minimumFractionDigits: 0 })
