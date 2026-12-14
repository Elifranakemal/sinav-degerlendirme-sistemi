import { useQuery } from '@tanstack/react-query'
import { ChevronDown, ChevronRight, Download, Search, X } from 'lucide-react'
import { useEffect, useState } from 'react'
import { api, download, type AuditLog } from '../api'
import { Alert, Spinner, errorMessage } from './ui'

interface Facets {
  users: string[]
  actions: string[]
  years: string[]
}

interface Filters {
  search: string
  user: string
  action: string
  academicYear: string
  season: '' | 'Fall' | 'Spring'
  year: string
  month: string
  from: string
  to: string
}

const EMPTY: Filters = { search: '', user: '', action: '', academicYear: '', season: '', year: '', month: '', from: '', to: '' }
const MONTHS = ['Ocak', 'Şubat', 'Mart', 'Nisan', 'Mayıs', 'Haziran', 'Temmuz', 'Ağustos', 'Eylül', 'Ekim', 'Kasım', 'Aralık']
const THIS_YEAR = new Date().getFullYear()
const select = 'rounded-lg border border-gray-200 bg-white px-2 py-1.5 text-sm'

/** Takvim yılı/ay seçimi ve tarih-saat aralığı tek bir [başlangıç, bitiş) aralığına çevrilir (yerel saat → ISO). */
function range(f: Filters): { from?: string; to?: string } {
  if (f.from || f.to) return { from: f.from ? new Date(f.from).toISOString() : undefined, to: f.to ? new Date(f.to).toISOString() : undefined }
  if (!f.year) return {}
  const y = Number(f.year)
  if (!f.month) return { from: new Date(y, 0, 1).toISOString(), to: new Date(y + 1, 0, 1).toISOString() }
  const m = Number(f.month)
  return { from: new Date(y, m, 1).toISOString(), to: new Date(y, m + 1, 1).toISOString() }
}

function query(courseId: number | undefined, f: Filters) {
  const p = new URLSearchParams()
  if (courseId) p.set('courseId', String(courseId))
  if (f.search.trim()) p.set('search', f.search.trim())
  if (f.user) p.set('user', f.user)
  if (f.action) p.set('action', f.action)
  if (f.academicYear) p.set('academicYear', f.academicYear)
  if (f.season) p.set('season', f.season)
  const r = range(f)
  if (r.from) p.set('from', r.from)
  if (r.to) p.set('to', r.to)
  return p.toString()
}

function asObject(text: string): Record<string, unknown> | null {
  try {
    const v = JSON.parse(text)
    return v && typeof v === 'object' ? v : null
  } catch {
    return null // düz metin
  }
}

/** JSON değer (ör. optik şablon) okunur alan listesine; düz metin olduğu gibi. */
function Value({ text }: { text: string | null }) {
  if (!text) return <span className="text-gray-400">—</span>
  const v = asObject(text)
  if (v)
    return (
      <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-0.5 text-xs">
        {Object.entries(v).map(([k, x]) => (
          <div key={k} className="contents">
            <dt className="text-gray-500">{k}</dt>
            <dd className="break-all">{String(x)}</dd>
          </div>
        ))}
      </dl>
    )
  return <span className="break-words whitespace-pre-wrap">{text}</span>
}

const short = (s: string | null, n = 40) => (!s ? '—' : s.length > n ? `${s.slice(0, n)}…` : s)
const when = (s: string) => new Date(s).toLocaleString('tr-TR', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' })

/**
 * İşlem kayıtları: courseId verilirse yalnız o dersin değişiklik geçmişi, verilmezse rolün kapsamındaki tüm kayıtlar.
 * Süzgeçler sunucuda çalışır (geçmişin tamamında); satıra basınca önceki/yeni değer ve gerekçe açılır.
 */
export function AuditTable({ courseId }: { courseId?: number }) {
  const [f, setF] = useState<Filters>(EMPTY)
  const [search, setSearch] = useState('')
  const [open, setOpen] = useState<number | null>(null)
  const [error, setError] = useState('')
  // Yazarken her harfte istek atılmasın.
  useEffect(() => {
    const t = setTimeout(() => setF((x) => ({ ...x, search })), 300)
    return () => clearTimeout(t)
  }, [search])

  const qs = query(courseId, f)
  const logs = useQuery({ queryKey: ['audit', qs], queryFn: () => api.get<AuditLog[]>(`/audit?${qs}`) })
  const facets = useQuery({ queryKey: ['audit-facets', courseId ?? 'all'], queryFn: () => api.get<Facets>(`/audit/facets${courseId ? `?courseId=${courseId}` : ''}`) })
  const set = (patch: Partial<Filters>) => setF((x) => ({ ...x, ...patch }))
  const active = JSON.stringify({ ...f, search }) !== JSON.stringify(EMPTY)

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center gap-2 rounded-xl border border-gray-200 bg-gray-50 p-3">
        <label className="relative">
          <Search className="pointer-events-none absolute top-2 left-2 size-4 text-gray-400" />
          <input
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            placeholder="Ara: öğrenci, not, gerekçe…"
            className="w-56 rounded-lg border border-gray-200 bg-white py-1.5 pr-2 pl-8 text-sm"
          />
        </label>
        <select value={f.user} onChange={(e) => set({ user: e.target.value })} className={select} aria-label="Kişi">
          <option value="">Tüm kişiler</option>
          {facets.data?.users.map((u) => <option key={u}>{u}</option>)}
        </select>
        <select value={f.action} onChange={(e) => set({ action: e.target.value })} className={select} aria-label="İşlem">
          <option value="">Tüm işlemler</option>
          {facets.data?.actions.map((a) => <option key={a}>{a}</option>)}
        </select>
        <select value={f.academicYear} onChange={(e) => set({ academicYear: e.target.value })} className={select} aria-label="Akademik yıl">
          <option value="">Tüm akademik yıllar</option>
          {facets.data?.years.map((y) => <option key={y}>{y}</option>)}
        </select>
        <select value={f.season} onChange={(e) => set({ season: e.target.value as Filters['season'] })} className={select} aria-label="Dönem">
          <option value="">Güz + Bahar</option>
          <option value="Fall">Güz</option>
          <option value="Spring">Bahar</option>
        </select>
        <select value={f.year} onChange={(e) => set({ year: e.target.value, from: '', to: '' })} className={select} aria-label="Yıl">
          <option value="">Tüm yıllar</option>
          {Array.from({ length: 6 }, (_, i) => THIS_YEAR - i).map((y) => <option key={y}>{y}</option>)}
        </select>
        <select value={f.month} disabled={!f.year} onChange={(e) => set({ month: e.target.value, from: '', to: '' })} className={select} aria-label="Ay">
          <option value="">Tüm aylar</option>
          {MONTHS.map((m, i) => <option key={m} value={i}>{m}</option>)}
        </select>
        <span className="flex items-center gap-1 text-xs text-gray-500">
          <input type="datetime-local" value={f.from} onChange={(e) => set({ from: e.target.value, year: '', month: '' })} className={select} aria-label="Başlangıç tarih ve saati" />
          –
          <input type="datetime-local" value={f.to} onChange={(e) => set({ to: e.target.value, year: '', month: '' })} className={select} aria-label="Bitiş tarih ve saati" />
        </span>
        <button
          onClick={() => download(`/audit/export?${qs}`, 'islem-kayitlari.xlsx').catch((e) => setError(errorMessage(e)))}
          disabled={!logs.data?.length}
          className="ml-auto inline-flex items-center gap-1 text-sm font-semibold text-gray-600 hover:text-gray-900 disabled:opacity-40"
          title="Ekrandaki süzgece uyan tüm kayıtları Excel olarak indirir"
        >
          <Download className="size-4" /> Excel İndir
        </button>
        {active && (
          <button
            onClick={() => {
              setF(EMPTY)
              setSearch('')
            }}
            className="inline-flex items-center gap-1 text-sm font-semibold text-gray-600 hover:text-gray-900"
          >
            <X className="size-4" /> Temizle
          </button>
        )}
      </div>

      {error && <Alert kind="error">{error}</Alert>}
      {logs.isError && <Alert kind="error">{errorMessage(logs.error)}</Alert>}
      {!logs.data ? (
        <Spinner />
      ) : logs.data.length === 0 ? (
        <p className="py-8 text-center text-sm text-gray-500">{active ? 'Süzgece uyan kayıt yok.' : 'Henüz kayıt yok.'}</p>
      ) : (
        <ul className="divide-y divide-gray-100 rounded-xl border border-gray-200">
          {logs.data.map((a) => {
            const isOpen = open === a.id
            const where = [courseId ? null : a.course, a.exam].filter(Boolean).join(' · ')
            return (
              <li key={a.id}>
                <button onClick={() => setOpen(isOpen ? null : a.id)} className="flex w-full items-start gap-3 px-3 py-2.5 text-left text-sm hover:bg-gray-50" aria-expanded={isOpen}>
                  {isOpen ? <ChevronDown className="mt-0.5 size-4 shrink-0 text-gray-400" /> : <ChevronRight className="mt-0.5 size-4 shrink-0 text-gray-400" />}
                  <span className="w-32 shrink-0 text-gray-500">{when(a.at)}</span>
                  <span className="min-w-0 flex-1">
                    <span className="font-semibold">{a.action}</span>
                    {a.subject && <span className="text-gray-700"> · {a.subject}</span>}
                    <span className="block text-xs text-gray-500">
                      {a.userName}
                      {where && ` · ${where}`}
                    </span>
                  </span>
                  {(a.oldValue || a.newValue) && (
                    <span className="hidden shrink-0 text-xs sm:block">
                      <span className="text-gray-400 line-through">{short(a.oldValue, 18)}</span> → <span className="font-semibold">{short(a.newValue, 18)}</span>
                    </span>
                  )}
                </button>
                {isOpen && (
                  <div className="space-y-3 bg-gray-50 px-10 py-3 text-sm">
                    <p className="text-gray-700">
                      <b>{a.userName}</b>, {new Date(a.at).toLocaleString('tr-TR')} tarihinde <b>"{a.action}"</b> işlemini yaptı
                      {a.subject ? <> ({a.subject})</> : null}
                      {where ? <> — {where}</> : null}.
                    </p>
                    {(a.oldValue || a.newValue) && (
                      <div className="grid gap-3 md:grid-cols-2">
                        <div className="rounded-lg border border-gray-200 bg-white p-3">
                          <div className="mb-1 text-xs font-semibold text-gray-500">Önceki değer</div>
                          <Value text={a.oldValue} />
                        </div>
                        <div className="rounded-lg border border-emerald-200 bg-white p-3">
                          <div className="mb-1 text-xs font-semibold text-emerald-700">Yeni değer</div>
                          <Value text={a.newValue} />
                        </div>
                      </div>
                    )}
                    <div className="rounded-lg border border-gray-200 bg-white p-3">
                      <div className="mb-1 text-xs font-semibold text-gray-500">Gerekçe</div>
                      {a.reason ? <span className="whitespace-pre-wrap">{a.reason}</span> : <span className="text-gray-400">Gerekçe istenmeyen işlem</span>}
                    </div>
                    <p className="text-xs text-gray-400">Kayıt no {a.id}</p>
                  </div>
                )}
              </li>
            )
          })}
        </ul>
      )}
      {(logs.data?.length ?? 0) >= 500 && <p className="text-xs text-gray-500">Süzgece uyan en yeni 500 kayıt gösteriliyor; daha eskisi için süzgeci daraltın.</p>}
    </div>
  )
}
