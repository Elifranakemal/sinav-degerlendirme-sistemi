import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeftRight, Award, BookOpen, Building2, ClipboardCheck, ChevronRight, FileText, History, ScrollText, KeyRound, HelpCircle, LayoutDashboard, LogOut, Settings } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { api, panelLabel, roleLabel, type OpticChange, type ResetRequest, type UserRole } from '../api'
import { useAuth } from '../auth'
import { markTourSeen, startTour, Tour, tourActive, tourSeen } from './Tour'

export interface Crumb {
  label: string
  to?: string
}

/** Avatar harfleri ad ve soyaddan alınır; unvanlar (Prof., Doç., Dr., Öğr., Gör., Arş., Üyesi) atlanır. */
function initials(name: string) {
  const parts = name.split(' ').filter((p) => p && !p.endsWith('.') && p !== 'Üyesi')
  const pick = parts.length > 1 ? [parts[0], parts[parts.length - 1]] : parts
  return pick.map((p) => p[0]?.toLocaleUpperCase('tr-TR')).join('')
}

export function Layout({ crumbs, children }: { crumbs?: Crumb[]; children: ReactNode }) {
  const { user, logout, switchRole, stopImpersonating } = useAuth()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const [open, setOpen] = useState(false)
  const [tour, setTour] = useState(tourActive)
  const [dismissed, setDismissed] = useState(false)
  // İlk girişte tur kendiliğinden açılır; yerine geçen yöneticiye gösterilmez (kullanıcının "gördü" kaydı yazılmaz).
  const showTour = tour || (!!user && !user.impersonatedBy && !dismissed && !tourSeen(user.id))
  const closeTour = () => {
    if (user && !user.impersonatedBy) markTourSeen(user.id)
    setDismissed(true)
    setTour(false)
  }
  // Ders veren bölüm başkanı/dekan: diğer paneline tek tıkla geçer; önceki panelin verisi temizlenir.
  const otherPanels = user?.roles?.filter((r) => r !== user.role) ?? []
  const switchTo = async (role: UserRole) => {
    await switchRole(role)
    qc.clear()
    navigate('/')
  }
  const isAdmin = user?.role === 'Admin'
  const isReader = user?.role === 'Dean' || user?.role === 'DepartmentHead'
  const pending = useQuery({
    queryKey: ['resets', 'Pending'],
    queryFn: () => api.get<ResetRequest[]>('/auth/password-resets?status=Pending'),
    enabled: (user?.role === 'DepartmentHead' || isAdmin) && !user?.impersonatedBy, // şifre talepleri yerine geçen yöneticiye kapalı
    refetchInterval: 60_000,
  })
  const opticPending = useQuery({
    queryKey: ['optic-requests'],
    queryFn: () => api.get<OpticChange[]>('/optic-requests'),
    enabled: user?.role === 'Dean',
    refetchInterval: 60_000,
  })
  const pendingCount = pending.data?.length ?? 0
  const scope = user?.role === 'Dean' ? user.facultyName : user?.departmentName

  return (
    <div className="min-h-screen">
      {user?.impersonatedBy && (
        <div className="no-print flex flex-wrap items-center justify-between gap-3 bg-rose-600 px-6 py-2 text-sm text-white">
          <span>
            <b>{user.impersonatedBy}</b> olarak <b>{user.fullName}</b> hesabındasınız ({roleLabel[user.role]}). Yaptığınız her işlem sizin adınıza kaydedilir · Gerekçe:{' '}
            {user.impersonationReason}
          </span>
          <button
            onClick={async () => {
              await stopImpersonating()
              qc.clear()
              navigate('/yonetim')
            }}
            className="rounded-lg bg-white px-3 py-1 font-semibold text-rose-700 hover:bg-rose-50"
          >
            Yönetici hesabına dön
          </button>
        </div>
      )}
      <header className="no-print border-b border-gray-200 bg-white">
        <div className="flex items-center justify-between gap-4 px-6 py-3">
          <Link to="/" className="flex items-center gap-3">
            <img src="/logo.png" alt="" className="size-9" />
            <div className="leading-tight">
              <div className="text-[15px]">Sınav Değerlendirme Sistemi</div>
              <div className="text-xs text-gray-500">Selçuk Üniversitesi</div>
            </div>
          </Link>
          <div className="flex flex-wrap items-center justify-end gap-2">
            {/* Admin tüm panellerin sayfalarına girer; dekan ve bölüm başkanı kendi panelinin sayfalarına. */}
            {[
              { to: '/genel-bakis', label: 'Genel Bakış', icon: LayoutDashboard, show: isReader || isAdmin },
              { to: '/bolum-dersleri', label: 'Bölüm Dersleri', icon: BookOpen, show: user?.role === 'DepartmentHead' || isAdmin },
              { to: '/fakulte-yonetimi', label: 'Fakülte Yönetimi', icon: Building2, show: user?.role === 'Dean' },
              { to: '/mudek', label: 'MÜDEK', icon: Award, show: user?.role === 'DepartmentHead' || isAdmin },
              { to: '/analiz-durumu', label: 'Analiz Durumu', icon: ClipboardCheck, show: user?.role === 'DepartmentHead' || isAdmin },
              { to: '/sifre-talepleri', label: 'Onay Talepleri', icon: KeyRound, show: user?.role === 'DepartmentHead' || isAdmin, badge: pendingCount },
              { to: '/optik-formlar', label: 'Optik Formlar', icon: FileText, show: user?.role === 'Dean' || isAdmin, badge: opticPending.data?.length },
              { to: '/notlandirma', label: 'Notlandırma', icon: ScrollText, show: user?.role === 'Dean' || isAdmin },
              { to: '/islem-kayitlari', label: 'İşlem Kayıtları', icon: History, show: isReader || isAdmin },
            ]
              .filter((l) => l.show)
              .map((l) => (
                <Link key={l.to} to={l.to} className="relative inline-flex items-center gap-2 rounded-lg border border-gray-300 bg-gray-50 px-3 py-1.5 text-sm font-semibold hover:bg-gray-100">
                  <l.icon className="size-4" /> {l.label}
                  {(l.badge ?? 0) > 0 && (
                    <span className="absolute -top-2 -right-2 flex size-5 items-center justify-center rounded-full bg-red-500 text-xs text-white">{l.badge}</span>
                  )}
                </Link>
              ))}
            <button
              onClick={() => {
                startTour()
                setTour(true)
              }}
              className="inline-flex items-center gap-2 rounded-lg border border-gray-300 bg-gray-50 px-3 py-1.5 text-sm font-semibold hover:bg-gray-100"
              title="Sistemin nasıl kullanılacağını gösteren kısa tur"
            >
              <HelpCircle className="size-4" /> Hızlı Tur
            </button>
            {otherPanels.map((r) => (
              <button
                key={r}
                onClick={() => switchTo(r)}
                className="inline-flex items-center gap-2 rounded-lg border border-amber-300 bg-amber-50 px-3 py-1.5 text-sm font-semibold text-amber-800 hover:bg-amber-100"
                title={`Şu an: ${panelLabel[user!.role]}`}
              >
                <ArrowLeftRight className="size-4" /> {panelLabel[r]}
              </button>
            ))}
            <div className="relative">
              <button onClick={() => setOpen((o) => !o)} className="flex items-center gap-2 text-[15px]">
                <span className="flex size-8 items-center justify-center rounded-full bg-brand text-sm font-semibold">
                  {isAdmin ? <Settings className="size-4" /> : initials(user?.fullName ?? '')}
                </span>
                <span className="hidden text-left leading-tight sm:block">
                  <span className="block">{user?.fullName}</span>
                  <span className="block text-xs text-gray-500">
                    {user && roleLabel[user.role]}
                    {scope && ` · ${scope}`}
                  </span>
                </span>
                <span className="text-xs">▼</span>
              </button>
              {open && (
                <div className="absolute right-0 z-40 mt-2 w-56 rounded-lg border border-gray-200 bg-white p-1 shadow-lg">
                  {user?.email && <div className="px-3 py-2 text-xs text-gray-500">{user.email}</div>}
                  <button
                    onClick={logout}
                    className="flex w-full items-center gap-2 rounded px-3 py-2 text-sm hover:bg-gray-100"
                  >
                    <LogOut className="size-4" /> Çıkış Yap
                  </button>
                </div>
              )}
            </div>
          </div>
        </div>
      </header>
      {crumbs && crumbs.length > 0 && (
        <nav className="no-print border-b border-gray-200 bg-page px-6 py-3 text-sm text-gray-600">
          <ol className="flex flex-wrap items-center gap-2">
            <li>
              <Link to="/" className="hover:text-gray-900">
                Sınav Değerlendirme Sistemi
              </Link>
            </li>
            {crumbs.map((c, i) => (
              <li key={i} className="flex items-center gap-2">
                <ChevronRight className="size-4 text-gray-400" />
                {c.to ? (
                  <Link to={c.to} className="hover:text-gray-900">
                    {c.label}
                  </Link>
                ) : (
                  <span className="text-gray-900">{c.label}</span>
                )}
              </li>
            ))}
          </ol>
        </nav>
      )}
      <main className="px-6 py-6">{children}</main>
      {showTour && user && <Tour role={user.role} onClose={closeTour} />}
    </div>
  )
}
