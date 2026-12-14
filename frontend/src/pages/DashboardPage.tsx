import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { BookOpen, ChevronDown, ChevronUp, Plus, Trash2 } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { api, type Course, type CourseCatalog, type CourseCatalogItem, type TermSeason } from '../api'
import { useAuth } from '../auth'
import { Layout } from '../components/Layout'
import { Alert, Button, Input, Modal, Spinner, errorMessage } from '../components/ui'

/** Güncel akademik yıl (eylülde başlar); backend CourseService.CurrentAcademicYear ile aynı. */
function currentYear() {
  const n = new Date()
  return n.getMonth() >= 8 ? `${n.getFullYear()}-${n.getFullYear() + 1}` : `${n.getFullYear() - 1}-${n.getFullYear()}`
}

export default function DashboardPage() {
  const year = currentYear()
  // Araştırma görevlisi ders açamaz; derse yardımcı olarak atanır.
  const isAssistant = useAuth().user?.fullName.startsWith('Arş. Gör.') ?? false
  const courses = useQuery({ queryKey: ['courses', 'all'], queryFn: () => api.get<Course[]>('/courses') })
  const [adding, setAdding] = useState(false)
  const [showArchive, setShowArchive] = useState(false)
  // Güncel yılın açık dönem dersleri ana ekranda; eski yıllar ve arşivlenmiş dönemler arşivde.
  const isCurrent = (c: Course) => c.academicYear === year && c.termStatus !== 'Archived'
  const active = courses.data?.filter(isCurrent) ?? []
  const archived = (courses.data?.filter((c) => !isCurrent(c)) ?? []).sort((x, y) => y.academicYear.localeCompare(x.academicYear) || x.code.localeCompare(y.code))
  const archivedYears = [...new Set(archived.map((c) => c.academicYear))]

  return (
    <Layout>
      <div className="mb-6 flex items-center gap-3">
        <span className="text-sm font-semibold text-gray-700">Güncel Akademik Yıl: {year}</span>
        <Link to="/cop-kutusu" className="ml-auto inline-flex items-center gap-2 rounded-lg border border-gray-300 bg-white px-3 py-1.5 text-sm font-semibold text-gray-600 hover:bg-gray-50">
          <Trash2 className="size-4" /> Çöp Kutusu
        </Link>
      </div>

      {courses.isLoading ? (
        <Spinner />
      ) : (
        <>
          {active.length === 0 ? (
            <p className="py-16 text-center text-gray-500">Bu akademik yılda dersiniz yok. Sağ alttaki butonla ders açma talebi gönderebilirsiniz.</p>
          ) : (
            <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">{active.map((c) => <CourseCard key={c.id} c={c} />)}</div>
          )}
          {archived.length > 0 && (
            <section className="mt-10 rounded-2xl border border-gray-200 bg-white">
              <button onClick={() => setShowArchive(!showArchive)} className="flex w-full items-center justify-between px-5 py-4 text-left">
                <span className="font-semibold">Arşiv · eski dönem dersleri ({archived.length})</span>
                {showArchive ? <ChevronUp className="size-4" /> : <ChevronDown className="size-4" />}
              </button>
              {showArchive && (
                <div className="space-y-6 border-t border-gray-100 px-5 py-5">
                  {archivedYears.map((y) => (
                    <div key={y}>
                      <h3 className="mb-3 text-sm font-semibold text-gray-600">{y}</h3>
                      <div className="grid gap-5 opacity-80 sm:grid-cols-2 lg:grid-cols-3">{archived.filter((c) => c.academicYear === y).map((c) => <CourseCard key={c.id} c={c} />)}</div>
                    </div>
                  ))}
                </div>
              )}
            </section>
          )}
        </>
      )}

      {!isAssistant && <Button variant="primary" onClick={() => setAdding(true)} className="fixed right-8 bottom-8 rounded-full px-6 py-4 text-base shadow-lg">
        <Plus className="size-5" /> Yeni Ders Ekle
      </Button>}
      {adding && <AddCourseModal onClose={() => setAdding(false)} onSaved={() => setShowArchive(false)} />}
    </Layout>
  )
}

function CourseCard({ c }: { c: Course }) {
  return (
    <Link to={`/dersler/${c.id}`} className="rounded-2xl border border-gray-200 bg-white p-6 transition hover:shadow-md">
      <div className="flex items-center gap-3">
        <span className="flex size-10 items-center justify-center rounded-xl bg-brand">
          <BookOpen className="size-5" />
        </span>
        <span>{c.code}</span>
      </div>
      <p className="mt-8 text-gray-600">{c.name}</p>
      {!c.isResponsible && c.canEdit && (
        <span className="mt-3 mr-2 inline-block rounded-full bg-blue-100 px-2 py-0.5 text-xs text-blue-700">Yardımcı · {c.instructorName}</span>
      )}
      {!c.active && <span className="mt-3 inline-block rounded-full bg-gray-200 px-2 py-0.5 text-xs text-gray-700">Pasif</span>}
    </Link>
  )
}

const seasonName: Record<TermSeason, string> = { Fall: 'Güz', Spring: 'Bahar' }

/**
 * Ders açma talebi: ders, bölümün Bologna listesinden kod ya da adla aranıp seçilir; akademik yıl ve dönem aktif olandır, değiştirilmez.
 * Bologna'ya ulaşılamazsa ders kodu ve adı elle yazılır.
 */
function AddCourseModal({ onClose, onSaved }: { onClose: () => void; onSaved: (year: string) => void }) {
  const qc = useQueryClient()
  const { user } = useAuth()
  const [query, setQuery] = useState('')
  const [picked, setPicked] = useState<CourseCatalogItem | null>(null)
  const [manual, setManual] = useState({ code: '', name: '' })
  const [note, setNote] = useState('')
  const catalog = useQuery({
    queryKey: ['course-catalog', query],
    queryFn: () => api.get<CourseCatalog>(`/bologna/catalog?q=${encodeURIComponent(query.trim())}`),
    placeholderData: (prev) => prev,
  })
  const available = catalog.data?.available ?? true
  const code = available ? (picked?.code ?? '') : manual.code
  const name = available ? (picked?.name ?? '') : manual.name
  const save = useMutation({
    mutationFn: () => api.post<Course>('/courses', { code, name, academicYear: catalog.data!.academicYear, season: catalog.data!.season, note }),
    onSuccess: (c) => {
      qc.invalidateQueries({ queryKey: ['courses'] })
      qc.invalidateQueries({ queryKey: ['years'] })
      onSaved(c.academicYear)
      onClose()
    },
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (code && name && catalog.data) save.mutate()
  }
  // Seçilen dersin dönemi aktif dönemden farklıysa (tek yarıyıl güz, çift yarıyıl bahar) uyar.
  const offSeason = picked && catalog.data && (picked.semester % 2 === 0 ? 'Spring' : 'Fall') !== catalog.data.season

  return (
    <Modal title="Yeni Ders Ekle" subtitle={`Ders ${user?.departmentName ?? '-'} bölümünde aktif olarak açılır; açılış işlem kayıtlarına yazılır.`} onClose={onClose}>
      <form onSubmit={submit} className="space-y-4">
        {available ? (
          <div>
            <Input label="Ders ara (kod ya da ad)" placeholder="örn. 3301651 ya da yapay zeka" value={query} onChange={(e) => { setQuery(e.target.value); setPicked(null) }} autoFocus />
            <div className="mt-2 max-h-56 overflow-auto rounded-lg border border-gray-200 bg-white">
              {!catalog.data ? (
                <Spinner />
              ) : catalog.data.courses.length === 0 ? (
                <p className="px-3 py-4 text-center text-sm text-gray-500">Bologna listesinde eşleşen ders yok.</p>
              ) : (
                catalog.data.courses.map((c) => (
                  <button
                    type="button"
                    key={c.code}
                    onClick={() => setPicked(c)}
                    className={`flex w-full items-center justify-between gap-3 border-b border-gray-100 px-3 py-2 text-left text-sm last:border-b-0 hover:bg-amber-50 ${picked?.code === c.code ? 'bg-amber-100' : ''}`}
                  >
                    <span><b className="font-mono">{c.code}</b> {c.name}</span>
                    <span className="shrink-0 text-xs text-gray-500">{c.semester}. yarıyıl · {c.ects} AKTS{c.elective ? ' · Seçmeli' : ''}</span>
                  </button>
                ))
              )}
            </div>
            {picked && <p className="mt-2 text-sm text-green-700">Seçilen: <b>{picked.code} {picked.name}</b></p>}
          </div>
        ) : (
          <>
            <Alert kind="warn">Bologna ders listesine şu an ulaşılamıyor; ders kodunu ve adını elle yazın.</Alert>
            <Input label="Ders Kodu" placeholder="3301651" value={manual.code} onChange={(e) => setManual({ ...manual, code: e.target.value })} required />
            <Input label="Ders Adı" placeholder="YAPAY ZEKA" value={manual.name} onChange={(e) => setManual({ ...manual, name: e.target.value })} required />
          </>
        )}
        <div className="flex flex-wrap gap-6 rounded-lg bg-gray-100 px-3 py-2 text-sm">
          <span><span className="text-gray-500">Akademik yıl:</span> <b>{catalog.data?.academicYear ?? '…'}</b></span>
          <span><span className="text-gray-500">Dönem:</span> <b>{catalog.data ? seasonName[catalog.data.season] : '…'}</b></span>
        </div>
        {offSeason && <Alert kind="warn">Bu ders {picked.semester}. yarıyıl dersi; aktif dönem ({seasonName[catalog.data!.season]}) dışında açılmak isteniyor. Bölüm başkanı değerlendirir.</Alert>}
        <Input label="Not (isteğe bağlı, işlem kaydına yazılır)" value={note} onChange={(e) => setNote(e.target.value)} maxLength={500} />
        {save.isError && <Alert kind="error">{errorMessage(save.error)}</Alert>}
        <Button type="submit" loading={save.isPending} disabled={!code || !name || !catalog.data} className="w-full">
          Dersi Aç
        </Button>
      </form>
    </Modal>
  )
}
