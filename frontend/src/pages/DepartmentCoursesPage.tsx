import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ChevronDown, ChevronRight, CloudDownload, Plus, Trash2, X } from 'lucide-react'
import { Fragment, useState } from 'react'
import { api, type BolognaImportResult, type BolognaPreview, type BolognaPreviewRow, type BolognaProgram, type Course, type Instructor } from '../api'
import { useAuth } from '../auth'
import { CourseLink } from '../components/CourseLink'
import { ActiveBadge, CourseActiveToggle } from '../components/CourseActiveToggle'
import { Layout } from '../components/Layout'
import { Alert, Button, Spinner, errorMessage } from '../components/ui'
import { AddInstructorModal } from './ApprovalsPage'

type Msg = { kind: 'success' | 'error' | 'warn'; text: string } | null

/**
 * Bölüm başkanı: akademik yıl başında Bologna'dan dersleri ve öğrenme çıktılarını aktarır (önce kontrol eder),
 * derslere öğretim elemanı ve isteğe bağlı ikinci öğretim elemanı atar.
 */
export default function DepartmentCoursesPage() {
  const years = useQuery({ queryKey: ['course-years'], queryFn: () => api.get<string[]>('/courses/years') })
  const [year, setYear] = useState<string | null>(null)
  const list = years.data ?? []
  // Yeni akademik yıl için de aktarım yapılabilsin: listedeki en yeni yılın bir sonrası da seçilebilir.
  const next = list[0] ? `${Number(list[0].slice(0, 4)) + 1}-${Number(list[0].slice(0, 4)) + 2}` : null
  const options = next ? [next, ...list] : list
  const selected = year ?? list[0] ?? ''
  // Admin bölüm başkanının işlerini seçtiği bölüm için yapar; bölüm başkanı kendi bölümünde.
  const isAdmin = useAuth().user?.role === 'Admin'
  const [dept, setDept] = useState<number | null>(null)
  const faculties = useQuery({
    queryKey: ['admin-faculties'],
    queryFn: () => api.get<{ id: number; name: string; departments: { id: number; name: string }[] }[]>('/admin/faculties'),
    enabled: isAdmin,
  })
  const q = isAdmin && dept ? `departmentId=${dept}` : ''

  return (
    <Layout crumbs={[{ label: 'Bölüm Dersleri' }]}>
      <div className="mx-auto max-w-6xl space-y-6">
        <div className="flex flex-wrap items-end justify-between gap-3">
          <div>
            <h1 className="text-2xl font-semibold">Bölüm Dersleri</h1>
            <p className="mt-1 text-sm text-gray-600">Bologna'dan aktarım ve öğretim elemanı atamaları. Bölümünüzün tüm ders raporları Genel Bakış'ta.</p>
          </div>
          {isAdmin && (
            <label className="text-sm font-semibold text-gray-600">
              Bölüm
              <select value={dept ?? ''} onChange={(e) => setDept(e.target.value ? Number(e.target.value) : null)} className="ml-2 rounded-lg border border-gray-200 bg-white px-3 py-2">
                <option value="">Seçin…</option>
                {faculties.data?.flatMap((f) => f.departments.map((d) => <option key={d.id} value={d.id}>{f.name} · {d.name}</option>))}
              </select>
            </label>
          )}
          <label className="text-sm font-semibold text-gray-600">
            Akademik yıl
            <select value={selected} onChange={(e) => setYear(e.target.value)} className="ml-2 rounded-lg border border-gray-200 bg-white px-3 py-2">
              {options.map((y) => (
                <option key={y} value={y}>{y}{y === next ? ' (yeni)' : ''}</option>
              ))}
            </select>
          </label>
        </div>
        {isAdmin && !dept && <Alert kind="info">Bölüm başkanının işlemlerini yapmak için bir bölüm seçin.</Alert>}
        {selected && !isAdmin && <BolognaImport key={`b${dept}`} year={selected} q={q} />}
        {selected && (!isAdmin || dept) && <Assignments key={`a${dept}`} year={selected} q={q} admin={isAdmin} />}
      </div>
    </Layout>
  )
}

/** "Bologna'dan Dersleri Getir" (yalnız kendi bölümünün programı) → listeyi kontrol et → seçilenleri aktar. */
function BolognaImport({ year, q }: { year: string; q: string }) {
  const qc = useQueryClient()
  const program = useQuery({ queryKey: ['bologna-program', q], queryFn: () => api.get<BolognaProgram | null>(`/bologna/program?${q}`) })
  const [reason, setReason] = useState('')
  const [preview, setPreview] = useState<BolognaPreview | null>(null)
  const [picked, setPicked] = useState<Set<string>>(new Set())
  const [showElective, setShowElective] = useState(true)
  const [open, setOpen] = useState<string | null>(null)
  const [msg, setMsg] = useState<Msg>(null)

  const fetchPreview = useMutation({
    mutationFn: () => api.get<BolognaPreview>(`/bologna/preview?year=${encodeURIComponent(year)}&${q}`),
    onSuccess: (p) => {
      setPreview(p)
      // Varsayılan: bütün dersler (öğretim elemanları da Bologna'ya göre eşitlenir); istenmeyeni bölüm başkanı kaldırır.
      setPicked(new Set(p.rows.map((r) => r.code)))
      setMsg(null)
      qc.invalidateQueries({ queryKey: ['bologna-program'] }) // ilk çekişte otomatik bağlanan program görünsün
    },
    onError: (e) => setMsg({ kind: 'error', text: errorMessage(e) }),
  })
  const importMut = useMutation({
    mutationFn: () => api.post<BolognaImportResult>(`/bologna/import?${q}`, { academicYear: year, codes: [...picked], reason: reason.trim() }),
    onSuccess: (r) => {
      setMsg({
        kind: r.notes.length ? 'warn' : 'success',
        text: `${r.created} yeni ders açıldı, ${r.updated} ders güncellendi, ${r.unchanged} ders zaten günceldi.${r.notes.length ? ' ' + r.notes.join(' ') : ''}`,
      })
      setPreview(null)
      qc.invalidateQueries({ queryKey: ['courses'] })
      qc.invalidateQueries({ queryKey: ['course-years'] })
      setReason('')
    },
    onError: (e) => setMsg({ kind: 'error', text: errorMessage(e) }),
  })

  const rows = (preview?.rows ?? []).filter((r) => showElective || !r.elective || picked.has(r.code))
  const toggle = (code: string) =>
    setPicked((s) => {
      const n = new Set(s)
      if (n.has(code)) n.delete(code)
      else n.add(code)
      return n
    })

  return (
    <section className="rounded-2xl border border-gray-200 bg-white p-6">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2 className="text-[17px] font-semibold">Bologna'dan Dersleri Getir</h2>
          <p className="mt-1 text-sm text-gray-600">
            Bologna'da dersler her akademik yıl başında güncellenir. {year} için dersleri, AKTS/saat bilgilerini, öğrenme çıktılarını ve derslerin öğretim elemanlarını
            buradan çekin. Öğretim elemanları bölümün akademik personel listesindeki ad ve e-postayla eşleşir; hesabı olmayana hesap açılır ve ders aktif olarak atanır.
            Mevcut sınavlar silinmez.
          </p>
        </div>
      </div>

      <div className="mt-4 flex flex-wrap items-center gap-3 rounded-lg bg-gray-50 px-4 py-3 text-sm">
        <span className="text-gray-500">Program:</span>
        {program.isLoading ? (
          <Spinner />
        ) : program.data ? (
          <b>{program.data.name}</b>
        ) : (
          <span className="text-gray-500">Bölümünüzün programı ilk çekişte otomatik bulunur</span>
        )}
        <Button className="ml-auto" loading={fetchPreview.isPending} onClick={() => fetchPreview.mutate()}>
          <CloudDownload className="size-4" /> Bologna'dan Dersleri Getir
        </Button>
      </div>
      {fetchPreview.isPending && <p className="mt-3 text-sm text-gray-500">Dersler ve öğrenme çıktıları Bologna'dan okunuyor, bu birkaç saniye sürebilir…</p>}
      {msg && (
        <div className="mt-4">
          <Alert kind={msg.kind}>{msg.text}</Alert>
        </div>
      )}

      {preview && (
        <div className="mt-5">
          <div className="mb-3 flex flex-wrap items-center gap-4 text-sm">
            <span>
              <b>{preview.rows.length}</b> ders · <b className="text-emerald-700">{preview.rows.filter((r) => r.status === 'Yeni').length}</b> yeni ·{' '}
              <b className="text-amber-700">{preview.rows.filter((r) => r.status === 'Güncellenecek').length}</b> değişmiş ·{' '}
              {preview.rows.filter((r) => r.status === 'Aynı').length} aynı
            </span>
            <label className="flex items-center gap-2">
              <input type="checkbox" checked={showElective} onChange={(e) => setShowElective(e.target.checked)} className="size-4 accent-amber-500" />
              Seçmeli dersleri göster ({preview.rows.filter((r) => r.elective).length})
            </label>
            <input value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} placeholder="Gerekçe (zorunlu)" aria-label="Aktarım gerekçesi"
              className="ml-auto w-64 rounded-lg border border-gray-200 bg-white px-2 py-1.5 text-sm" />
            <Button disabled={picked.size === 0 || !reason.trim()} loading={importMut.isPending} onClick={() => importMut.mutate()}>
              Seçilenleri Aktar ({picked.size})
            </Button>
          </div>
          <div className="max-h-[560px] overflow-auto rounded-lg border border-gray-200">
            <table className="w-full text-sm">
              <thead className="sticky top-0 bg-gray-50 text-left text-xs text-gray-600">
                <tr>
                  <th className="px-2 py-2"></th>
                  <th className="px-2 py-2">Yy</th>
                  <th className="px-2 py-2">Kod</th>
                  <th className="px-2 py-2">Ders</th>
                  <th className="px-2 py-2">T/U</th>
                  <th className="px-2 py-2">AKTS</th>
                  <th className="px-2 py-2">Tür</th>
                  <th className="px-2 py-2">ÖÇ</th>
                  <th className="px-2 py-2">Durum</th>
                  <th className="px-2 py-2">Öğretim elemanı</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((r) => (
                  <Fragment key={r.code}>
                    <tr className={`border-t border-gray-100 ${picked.has(r.code) ? '' : 'text-gray-400'}`}>
                      <td className="px-2 py-2">
                        <input type="checkbox" checked={picked.has(r.code)} onChange={() => toggle(r.code)} aria-label={`${r.code} aktarılsın`} className="size-4 accent-amber-500" />
                      </td>
                      <td className="px-2 py-2">{r.semester}</td>
                      <td className="px-2 py-2 font-mono">{r.code}</td>
                      <td className="px-2 py-2">{r.name}</td>
                      <td className="px-2 py-2">{r.theoryHours}/{r.practiceHours}</td>
                      <td className="px-2 py-2">{r.ects}</td>
                      <td className="px-2 py-2">{r.elective ? 'Seçmeli' : 'Zorunlu'}</td>
                      <td className="px-2 py-2">
                        <button type="button" onClick={() => setOpen(open === r.code ? null : r.code)} className="inline-flex items-center gap-1 hover:underline">
                          {open === r.code ? <ChevronDown className="size-3.5" /> : <ChevronRight className="size-3.5" />}
                          {r.outcomes.length}
                        </button>
                      </td>
                      <td className="px-2 py-2">
                        <StatusBadge row={r} />
                      </td>
                      <td className="px-2 py-2">
                        {r.teachers ?? <span className="text-gray-400">Atanmamış</span>}
                      </td>
                    </tr>
                    {open === r.code && (
                      <tr className="bg-gray-50">
                        <td></td>
                        <td colSpan={9} className="px-2 py-2 text-xs">
                          <ol className="list-decimal space-y-0.5 pl-5">
                            {r.outcomes.map((o, i) => <li key={i}>{o}</li>)}
                          </ol>
                          {r.changes.length > 0 && <p className="mt-2 text-amber-700">Değişenler: {r.changes.join(' · ')}</p>}
                        </td>
                      </tr>
                    )}
                  </Fragment>
                ))}
              </tbody>
            </table>
          </div>
          <p className="mt-2 text-xs text-gray-500">
            Yeni dersler geçen yıl aynı dersi veren öğretim elemanlarıyla açılır; geçen yıl verilmemiş yeni derslerde öğretim elemanı seçmeniz zorunludur. Sınavı girilmiş dersin öğrenme çıktıları, soru eşleşmeleri
            bozulmasın diye değiştirilmez.
          </p>
        </div>
      )}
    </section>
  )
}

function StatusBadge({ row }: { row: BolognaPreviewRow }) {
  const style = row.status === 'Yeni' ? 'bg-emerald-100 text-emerald-800' : row.status === 'Güncellenecek' ? 'bg-amber-100 text-amber-800' : 'bg-gray-100 text-gray-600'
  return (
    <span title={row.changes.join('\n')} className={`rounded-full px-2 py-0.5 text-xs font-semibold ${style}`}>
      {row.status === 'Güncellenecek' ? 'Değişmiş' : row.status}
    </span>
  )
}

/** Derslere öğretim elemanı ve isteğe bağlı ikinci öğretim elemanı atama. */
function Assignments({ year, q, admin }: { year: string; q: string; admin: boolean }) {
  const qc = useQueryClient()
  const courses = useQuery({ queryKey: ['courses', year, q], queryFn: () => api.get<Course[]>(`/courses?year=${encodeURIComponent(year)}&${q}`) })
  const instructors = useQuery({ queryKey: ['instructors', q], queryFn: () => api.get<Instructor[]>(`/courses/instructors?${q}`) })
  const [msg, setMsg] = useState<Msg>(null)
  const [adding, setAdding] = useState(false)
  const [coOpen, setCoOpen] = useState<Set<number>>(new Set())
  const done = (text: string) => {
    setMsg({ kind: 'success', text })
    qc.invalidateQueries({ queryKey: ['courses'] })
  }
  const assign = useMutation({
    mutationFn: (v: { id: number; instructorId: number }) => api.put(`/courses/${v.id}/instructor`, { instructorId: v.instructorId }),
    onSuccess: () => done('Öğretim elemanı atandı.'),
    onError: (e) => setMsg({ kind: 'error', text: errorMessage(e) }),
  })
  const removeCourse = useMutation({
    mutationFn: (id: number) => api.del(`/courses/${id}`),
    onSuccess: () => done('Ders çöp kutusuna taşındı (30 gün içinde geri alınabilir).'),
    onError: (e) => setMsg({ kind: 'error', text: errorMessage(e) }),
  })
  const assignCo = useMutation({
    mutationFn: (v: { id: number; instructorId: number | null }) => api.put(`/courses/${v.id}/co-instructor`, { instructorId: v.instructorId }),
    onSuccess: (_, v) => {
      done(v.instructorId ? 'İkinci öğretim elemanı atandı.' : 'İkinci öğretim elemanı kaldırıldı.')
      setCoOpen((s) => {
        const n = new Set(s)
        n.delete(v.id)
        return n
      })
    },
    onError: (e) => setMsg({ kind: 'error', text: errorMessage(e) }),
  })
  const [who, setWho] = useState<number | null>(null)
  const [search, setSearch] = useState('')
  const all = [...(courses.data ?? [])]
    .sort((a, b) => (a.semester ?? 99) - (b.semester ?? 99) || a.code.localeCompare(b.code))
  const unassigned = all.filter((c) => c.instructorId === null).length
  // Hoca seçiliyse yalnız onun girdiği dersler (sorumlu ya da ikinci öğretim elemanı).
  const load = (id: number) => ({
    main: all.filter((c) => c.instructorId === id).length,
    co: all.filter((c) => c.coInstructorId === id).length,
  })
  // Ders kodu, ders adı ya da hoca adıyla arama (Türkçe harf/büyük-küçük harf duyarsız); hoca seçimiyle birlikte çalışır.
  const norm = (t: string) => t.toLocaleLowerCase('tr-TR').normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/ı/g, 'i')
  const needle = norm(search.trim())
  const byWho = who === null ? all : all.filter((c) => c.instructorId === who || c.coInstructorId === who)
  const rows = needle ? byWho.filter((c) => norm(`${c.code} ${c.name} ${c.instructorName} ${c.coInstructorName}`).includes(needle)) : byWho
  const selected = instructors.data?.find((i) => i.id === who)
  const select = 'rounded-lg border border-gray-200 bg-white px-2 py-1 text-sm'

  return (
    <section className="rounded-2xl border border-gray-200 bg-white p-6">
      <div className="mb-1 flex flex-wrap items-center justify-between gap-3">
        <h2 className="text-[17px] font-semibold">Dersler ve Öğretim Elemanları · {year}</h2>
        {/* Admin hesapları Yönetim Paneli'nden açar; bu kısayol bölüm başkanının kendi bölümü için. */}
        {!admin && (
          <Button variant="secondary" onClick={() => setAdding(true)}>
            <Plus className="size-4" /> Öğretim Elemanı Ekle
          </Button>
        )}
      </div>
      <p className="mb-4 text-sm text-gray-600">
        Her derse bir öğretim elemanı atayın; isterseniz ikinci bir öğretim elemanı ekleyin (ikisi de dersi aynı yetkiyle yönetir).
      </p>
      {unassigned > 0 && (
        <div className="mb-4">
          <Alert kind="error">{unassigned} dersin hocası atanmamış. Her derse bir öğretim elemanı atanmalıdır; vurgulu satırlardan seçin.</Alert>
        </div>
      )}
      {adding && (
        <AddInstructorModal
          onClose={() => setAdding(false)}
          onDone={(t) => {
            setAdding(false)
            done(t)
            qc.invalidateQueries({ queryKey: ['instructors'] })
          }}
        />
      )}
      {msg && (
        <div className="mb-4">
          <Alert kind={msg.kind}>{msg.text}</Alert>
        </div>
      )}
      {all.length > 0 && (instructors.data?.length ?? 0) > 0 && (
        <div className="mb-4 rounded-xl bg-gray-50 p-3">
          <p className="mb-2 text-xs font-semibold text-gray-600">Öğretim elemanları · girdiği dersleri görmek için seçin</p>
          <div className="flex flex-wrap gap-2">
            {instructors.data!.map((i) => {
              const n = load(i.id)
              const on = who === i.id
              return (
                <button
                  key={i.id}
                  type="button"
                  aria-pressed={on}
                  onClick={() => setWho(on ? null : i.id)}
                  className={`rounded-full border px-3 py-1 text-xs font-semibold ${on ? 'border-gray-900 bg-gray-900 text-white' : 'border-gray-200 bg-white text-gray-700 hover:bg-gray-100'}`}
                >
                  {i.fullName} <span className={on ? 'text-gray-300' : 'text-gray-400'}>{n.main + n.co}</span>
                </button>
              )
            })}
          </div>
          {selected && (
            <p className="mt-3 text-sm text-gray-700">
              <b>{selected.fullName}</b> bu yıl {load(selected.id).main} derste öğretim elemanı
              {load(selected.id).co > 0 && <>, {load(selected.id).co} derste ikinci öğretim elemanı</>}.{' '}
              <button type="button" onClick={() => setWho(null)} className="font-semibold text-gray-500 underline hover:text-gray-800">
                Tüm dersleri göster
              </button>
            </p>
          )}
        </div>
      )}
      {all.length > 0 && (
        <div className="mb-4 flex flex-wrap items-center gap-3">
          <input
            type="search"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            placeholder="Ders kodu, ders adı veya hoca ara…"
            aria-label="Ders ara"
            className="w-full max-w-md rounded-lg border border-gray-200 bg-white px-3 py-2 text-sm"
          />
          <span className="text-sm text-gray-500">{rows.length}/{all.length} ders</span>
        </div>
      )}
      {courses.isLoading ? (
        <Spinner />
      ) : all.length === 0 ? (
        <p className="text-sm text-gray-500">Bu yıl için ders yok. Bologna'dan dersleri getirerek başlayın.</p>
      ) : rows.length === 0 ? (
        <p className="text-sm text-gray-500">{needle ? 'Aramaya uyan ders yok.' : 'Bu öğretim elemanına bu yıl ders atanmamış.'}</p>
      ) : (
        <div className="max-h-[640px] overflow-auto">
          <table className="w-full text-sm">
            <thead className="sticky top-0 bg-white text-left text-xs text-gray-600">
              <tr className="border-b border-gray-200">
                <th className="px-2 py-2">Yy</th>
                <th className="px-2 py-2">Ders</th>
                <th className="px-2 py-2">AKTS</th>
                <th className="px-2 py-2">Öğretim elemanı</th>
                <th className="px-2 py-2">İkinci öğretim elemanı</th>
                <th className="px-2 py-2">Durum</th>
                <th className="px-2 py-2"></th>
              </tr>
            </thead>
            <tbody>
              {rows.map((c) => {
                const others = (instructors.data ?? []).filter((i) => i.id !== c.instructorId)
                return (
                  <tr key={c.id} className={`border-b border-gray-100 ${c.instructorId === null ? 'bg-red-50' : ''}`}>
                    <td className="px-2 py-2 text-gray-500">{c.semester ?? '—'}</td>
                    <td className="px-2 py-2">
                      <CourseLink id={c.id} className="hover:underline">
                        <b className="font-mono">{c.code}</b> {c.name}
                      </CourseLink>
                      {c.elective && <span className="ml-2 text-xs text-gray-400">Seçmeli</span>}
                    </td>
                    <td className="px-2 py-2">{c.ects ?? '—'}</td>
                    <td className="px-2 py-2">
                      <select
                        aria-label={`${c.code} öğretim elemanı`}
                        value={c.instructorId ?? ''}
                        onChange={(e) => e.target.value && assign.mutate({ id: c.id, instructorId: Number(e.target.value) })}
                        className={c.instructorId === null ? `${select} border-red-400 font-semibold text-red-700` : select}
                      >
                        {c.instructorId === null && <option value="">— Hoca ata —</option>}
                        {/* Başka bölümün ya da kapanmış hesabın hocası listede yok; yoksa tarayıcı ilk seçeneği gösterir. */}
                        {c.instructorId !== null && !instructors.data?.some((i) => i.id === c.instructorId) && (
                          <option value={c.instructorId}>{c.instructorName}</option>
                        )}
                        {instructors.data?.map((i) => <option key={i.id} value={i.id}>{i.fullName}</option>)}
                      </select>
                    </td>
                    <td className="px-2 py-2">
                      {c.coInstructorId !== null ? (
                        <span className="inline-flex items-center gap-1">
                          <select
                            aria-label={`${c.code} ikinci öğretim elemanı`}
                            value={c.coInstructorId}
                            onChange={(e) => assignCo.mutate({ id: c.id, instructorId: Number(e.target.value) })}
                            className={select}
                          >
                            {!others.some((i) => i.id === c.coInstructorId) && <option value={c.coInstructorId}>{c.coInstructorName}</option>}
                            {others.map((i) => <option key={i.id} value={i.id}>{i.fullName}</option>)}
                          </select>
                          <button
                            type="button"
                            onClick={() => assignCo.mutate({ id: c.id, instructorId: null })}
                            className="rounded p-1 text-gray-400 hover:bg-gray-100 hover:text-red-600"
                            aria-label={`${c.code} ikinci öğretim elemanını kaldır`}
                            title="İkinci öğretim elemanını kaldır"
                          >
                            <X className="size-4" />
                          </button>
                        </span>
                      ) : coOpen.has(c.id) ? (
                        <span className="inline-flex items-center gap-1">
                          <select
                            autoFocus
                            aria-label={`${c.code} ikinci öğretim elemanı`}
                            value=""
                            onChange={(e) => e.target.value && assignCo.mutate({ id: c.id, instructorId: Number(e.target.value) })}
                            className={select}
                          >
                            <option value="">Seçin…</option>
                            {others.map((i) => <option key={i.id} value={i.id}>{i.fullName}</option>)}
                          </select>
                          <button
                            type="button"
                            onClick={() => setCoOpen((s) => new Set([...s].filter((x) => x !== c.id)))}
                            className="rounded p-1 text-gray-400 hover:bg-gray-100"
                            aria-label="Vazgeç"
                          >
                            <X className="size-4" />
                          </button>
                        </span>
                      ) : (
                        <button
                          type="button"
                          disabled={c.instructorId === null}
                          onClick={() => setCoOpen((s) => new Set(s).add(c.id))}
                          className="inline-flex items-center gap-1 rounded-lg px-2 py-1 text-xs font-semibold text-gray-600 hover:bg-gray-100 disabled:opacity-40"
                          title={c.instructorId === null ? 'Önce öğretim elemanını atayın' : 'İkinci öğretim elemanı ekle'}
                        >
                          <Plus className="size-3.5" /> Ekle
                        </button>
                      )}
                    </td>
                    <td className="px-2 py-2 text-xs">
                      <span className="inline-flex items-center gap-2"><ActiveBadge active={c.active} /><CourseActiveToggle course={c} compact /></span>
                    </td>
                    <td className="px-2 py-2">
                      <button
                        type="button"
                        onClick={() => confirm(`${c.code} ${c.name} dersi ve tüm sınavları çöp kutusuna taşınsın mı? 30 gün içinde geri alınabilir.`) && removeCourse.mutate(c.id)}
                        className="rounded p-1 text-gray-400 hover:bg-gray-100 hover:text-red-600"
                        aria-label={`${c.code} dersini kaldır`}
                        title="Dersi kaldır (çöp kutusu)"
                      >
                        <Trash2 className="size-4" />
                      </button>
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}
