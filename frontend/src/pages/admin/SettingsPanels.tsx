import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Minus, Plus, Trash2 } from 'lucide-react'
import { useEffect, useState } from 'react'
import { api, seasonLabel, type ExtraKind, type GradingSettings, type TermSeason, type OpticSettings, type OpticTemplate } from '../../api'
import { Alert, Button, Input, Spinner, errorMessage } from '../../components/ui'
import { useAuth } from '../../auth'
import { Box } from './Box'
import { FIELD_STYLES, LockToggle, OpticPreviewResult, OpticScanner, useOpticPreview, type FieldKey } from './OpticPreview'
import { DEFAULT_LOCKS, moveField, placeOptional, reorder, spans, type SizeLocks } from './opticLayout'
// ---------------- Notlandırma ----------------

/** `term` verilirse (yeni dönem kurulumu) o dönemde geçerli kural yüklenir ve kayıt o dönemden yürürlüğe girer. */
export function GradingPanel({ term, onSaved }: { term?: { year: string; season: TermSeason }; onSaved?: () => void } = {}) {
  const qc = useQueryClient()
  const { user } = useAuth()
  const isAdmin = user?.role === 'Admin'
  // Admin genel kuralı ya da bir fakültenin kuralını seçer; dekan her zaman kendi fakültesininkini görür.
  const [faculty, setFaculty] = useState<number | null>(null)
  const faculties = useQuery({ queryKey: ['admin-faculties'], queryFn: () => api.get<{ id: number; name: string }[]>('/admin/faculties'), enabled: isAdmin })
  const qs = new URLSearchParams({ ...(faculty ? { facultyId: String(faculty) } : {}), ...(term ? { year: term.year, season: term.season } : {}) }).toString()
  const data = useQuery({ queryKey: ['grading', faculty, term?.year, term?.season], queryFn: () => api.get<GradingSettings>(`/grading${qs ? `?${qs}` : ''}`) })
  const versions = useQuery({ queryKey: ['grading-versions', 'list', faculty], queryFn: () => api.get<GradingSettings[]>(`/grading/versions${faculty ? `?facultyId=${faculty}` : ''}`) })
  const fresh = (g: GradingSettings) => ({ ...g, effectiveYear: term?.year ?? null, effectiveSeason: term?.season ?? null })
  const [form, setForm] = useState<GradingSettings | null>(null)
  const [msg, setMsg] = useState<{ kind: 'success' | 'error'; text: string } | null>(null)
  useEffect(() => {
    // Yürürlük dönemi boş başlar (= şu anki dönem): geçmişteki sürüm yanlışlıkla üzerine yazılmasın.
    if (data.data) setForm({ ...data.data, effectiveYear: term?.year ?? null, effectiveSeason: term?.season ?? null })
  }, [data.data, term?.year, term?.season])
  const save = useMutation({
    mutationFn: (g: GradingSettings) => api.put<GradingSettings>('/grading', { ...g, facultyId: faculty }),
    onSuccess: (g) => {
      qc.setQueryData(['grading', faculty], g)
      qc.invalidateQueries({ queryKey: ['grading'] })
      qc.invalidateQueries({ queryKey: ['grading-versions'] })
      setMsg({ kind: 'success', text: 'Notlandırma yönetmeliği kaydedildi.' })
      onSaved?.()
    },
    onError: (e) => setMsg({ kind: 'error', text: errorMessage(e) }),
  })

  if (!form) return <Spinner />
  const sum = form.midtermWeight + form.finalWeight

  return (
    <div>
      <h1 className="text-2xl font-semibold">Notlandırma Yönetmeliği</h1>
      <p className="mt-1 mb-4 text-sm text-gray-600">Vize, final ve bütünleme sınavlarının final notunu nasıl etkilediğini yapılandırın.</p>
      {isAdmin && (
        <label className="mb-4 flex items-center gap-3 text-sm font-semibold">
          Kural:
          <select
            value={faculty ?? ''}
            onChange={(e) => {
              setFaculty(e.target.value ? Number(e.target.value) : null)
              setForm(null)
              setMsg(null)
            }}
            className="rounded-lg border border-gray-200 bg-white px-3 py-2 font-normal"
          >
            <option value="">Genel (kendi kuralı olmayan fakülteler)</option>
            {faculties.data?.map((f) => <option key={f.id} value={f.id}>{f.name}</option>)}
          </select>
        </label>
      )}
      <div className="mb-6">
        <Alert kind="info">
          {form.facultyId === null
            ? 'Genel kural: kendi kuralını belirlememiş fakültelerin derslerinde geçerlidir.'
            : form.inherited
              ? 'Bu fakültenin kendi kuralı yok; genel kural gösteriliyor. Kaydederseniz yalnız bu fakülteye özel kural oluşur.'
              : 'Bu fakülteye özel kural; yalnız fakültenin derslerinde geçerlidir.'}{' '}
          Her kayıt yeni bir sürümdür: yalnız yürürlük döneminden itibaren uygulanır; önceki dönemlerin ve kapatılan dönemlerin kuralı değişmez.
        </Alert>
      </div>
      {versions.data && versions.data.length > 0 && (
        <label className="mb-4 flex flex-wrap items-center gap-3 text-sm font-semibold">
          Geçmiş formatı kullan:
          <select
            value=""
            onChange={(e) => {
              const v = versions.data[Number(e.target.value)]
              if (v) setForm({ ...form, midtermWeight: v.midtermWeight, finalWeight: v.finalWeight, passThreshold: v.passThreshold, outcomeTarget: v.outcomeTarget, scale: v.scale })
            }}
            className="min-w-0 flex-1 rounded-lg border border-gray-200 bg-white px-3 py-2 font-normal"
          >
            <option value="">Seçin (form doldurulur, kaydedince uygulanır)…</option>
            {versions.data.map((v, i) => (
              <option key={i} value={i}>
                {v.effectiveYear ? `${v.effectiveYear} ${v.effectiveSeason ? seasonLabel[v.effectiveSeason] : ''}` : 'İlk kural'} · {v.inherited ? 'Genel' : 'Fakülte'} · vize %{v.midtermWeight}, final %{v.finalWeight} ·{' '}
                {v.scale.map((b) => `${b.letter}≥${b.min}`).join(' ')}
              </option>
            ))}
          </select>
        </label>
      )}
      <div className="mb-6 flex flex-wrap items-center gap-3 text-sm font-semibold">
        Yürürlük dönemi:
        <Input
          value={form.effectiveYear ?? ''}
          onChange={(e) => setForm({ ...form, effectiveYear: e.target.value })}
          placeholder="2026-2027"
          className="w-32 text-center font-normal"
        />
        <select
          value={form.effectiveSeason ?? ''}
          onChange={(e) => setForm({ ...form, effectiveSeason: (e.target.value || null) as TermSeason | null })}
          className="rounded-lg border border-gray-200 bg-white px-3 py-2 font-normal"
        >
          <option value="">Şu anki dönem</option>
          <option value="Fall">Güz</option>
          <option value="Spring">Bahar</option>
        </select>
        <span className="text-xs font-normal text-gray-500">Gösterilen sürüm şu anki dönemde geçerli olandır; boş bırakırsanız şu anki dönem alınır.</span>
      </div>
      <div className="grid gap-6 md:grid-cols-2">
        <section className="rounded-2xl border border-gray-200 bg-white p-6">
          <h2 className="mb-4 text-[17px]">Harf Notu Ölçeği</h2>
          <div className="mb-2 grid grid-cols-[1fr_1fr_auto] gap-2 text-xs font-semibold text-gray-500">
            <span>Harf</span>
            <span>Alt Sınır (≥)</span>
            <span />
          </div>
          <div className="space-y-2">
            {form.scale.map((b, i) => (
              <div key={i} className="grid grid-cols-[1fr_1fr_auto] items-center gap-2">
                <Input value={b.letter} onChange={(e) => setForm({ ...form, scale: form.scale.map((x, j) => (j === i ? { ...x, letter: e.target.value.toUpperCase() } : x)) })} />
                <Input type="number" min={0} max={100} value={b.min} onChange={(e) => setForm({ ...form, scale: form.scale.map((x, j) => (j === i ? { ...x, min: Number(e.target.value) } : x)) })} />
                <button onClick={() => setForm({ ...form, scale: form.scale.filter((_, j) => j !== i) })} className="text-gray-400 hover:text-red-600" aria-label="Sil">
                  <Trash2 className="size-4" />
                </button>
              </div>
            ))}
          </div>
          <Button variant="secondary" className="mt-3" onClick={() => setForm({ ...form, scale: [...form.scale, { letter: '', min: 0 }] })}>
            <Plus className="size-4" /> Harf Ekle
          </Button>
          <p className="mt-3 text-xs text-gray-500">En düşük harf (ör. FF) "kaldı" sayılır.</p>
        </section>
        <section className="rounded-2xl border border-gray-200 bg-white p-6">
          <h2 className="mb-6 text-[17px]">Sınav Ağırlıkları</h2>
          {(
            [
              ['Vize Ağırlığı', 'midtermWeight'],
              ['Final Ağırlığı', 'finalWeight'],
            ] as const
          ).map(([label, k]) => (
            <div key={k} className="mb-4 flex items-center justify-between">
              <span className="font-semibold">{label}</span>
              <span className="flex items-center gap-2">
                <Input type="number" min={0} max={100} value={form[k]} onChange={(e) => setForm({ ...form, [k]: Number(e.target.value) })} className="w-20 text-center" /> %
              </span>
            </div>
          ))}
          <div className="mb-4 flex items-center justify-between">
            <span className="font-semibold text-gray-400">Bütünleme Ağırlığı</span>
            <span className="flex items-center gap-2 text-gray-400">
              <Input disabled value={form.finalWeight} className="w-20 text-center" /> %
            </span>
          </div>
          <div className="mb-4 flex items-center justify-between">
            <span className="font-semibold">Sınav Geçme Eşiği</span>
            <span className="flex items-center gap-2">
              <Input type="number" min={0} max={100} value={form.passThreshold} onChange={(e) => setForm({ ...form, passThreshold: Number(e.target.value) })} className="w-20 text-center" /> / 100
            </span>
          </div>
          <div className="mb-4 flex items-center justify-between">
            <span className="font-semibold">ÖÇ Hedefi (sağlayan öğrenci oranı)</span>
            <span className="flex items-center gap-2">
              <Input type="number" min={1} max={100} value={form.outcomeTarget} onChange={(e) => setForm({ ...form, outcomeTarget: Number(e.target.value) })} className="w-20 text-center" /> %
            </span>
          </div>
          <div className="border-t border-gray-200 pt-4 text-sm">
            <p className={sum === 100 ? 'text-green-600' : 'text-red-600'}>
              Vize + Final Toplamı: <b>%{sum}</b> {sum === 100 ? '✓' : '(100 olmalı)'}
            </p>
            <p className="mt-2 text-gray-500">Not: Bütünleme, final sınavının yerini alır ve aynı ağırlığa sahiptir. Geçme eşiği sınav raporlarındaki başarı oranı ve öğrenme çıktısı sağlama için kullanılır. Bir ÖÇ, onu ölçen sorulardan geçme eşiğini alan öğrencilerin oranı ÖÇ hedefine ulaşınca "sağlandı" sayılır.</p>
          </div>
        </section>
      </div>
      {msg && (
        <div className="mt-4">
          <Alert kind={msg.kind}>{msg.text}</Alert>
        </div>
      )}
      <div className="mt-6 flex justify-center gap-3">
        <Button onClick={() => save.mutate(form)} loading={save.isPending} className="px-8">
          Kaydet
        </Button>
        <Button variant="secondary" onClick={() => data.data && setForm(fresh(data.data))}>
          Değişiklikleri Geri Al
        </Button>
      </div>
    </div>
  )
}

// ---------------- Optik form ----------------

type OpticNumberKey = Exclude<keyof OpticSettings, 'firstLineIsAnswerKey' | 'name' | 'answerKeyStudentNo' | 'extraLabel' | 'isActive' | 'extraKind'>

export const opticFields: { key: FieldKey; label: string; hint?: string; start: OpticNumberKey; end?: OpticNumberKey }[] = [
  { key: 'studentNo', label: 'Öğrenci Numarası', start: 'studentNoStart', end: 'studentNoEnd' },
  { key: 'name', label: 'Ad Soyad', start: 'nameStart', end: 'nameEnd' },
  { key: 'examType', label: 'Sınav Türü', hint: 'V / F / B ya da 1 / 2 / 3', start: 'examTypeStart', end: 'examTypeEnd' },
  { key: 'booklet', label: 'Kitapçık', hint: 'Dosyada yoksa -1: kitapçık, yüklenen dosyaya göre belirlenir', start: 'bookletStart', end: 'bookletEnd' },
  { key: 'extra', label: 'Ek Alan (isteğe bağlı)', hint: 'Formda ayrıca okunan bilgi (salon, grup, kimlik no…). Kullanmıyorsanız -1. Rapora sütun olarak girer', start: 'extraStart', end: 'extraEnd' },
  { key: 'answers', label: 'Cevaplar', hint: 'Boyutu formdaki soru yeri sayısıdır (ör. 100 soru: başlangıç 42 ise bitiş 141)', start: 'answersStart', end: 'answersEnd' },
]

const NEW = 0

/**
 * Optik form şablonları: her biri ayrı düzen; yüklemede sınıf listesiyle en çok eşleşen şablon kendiliğinden seçilir.
 * Admin ve dekan düzenler: dekanın kaydı hemen uygulanır, admininki dekan onayına gider.
 */
export function OpticPanel() {
  const qc = useQueryClient()
  const { user } = useAuth()
  const isDean = user?.role === 'Dean'
  const data = useQuery({ queryKey: ['optic'], queryFn: () => api.get<OpticTemplate[]>('/optic-templates') })
  const [selected, setSelected] = useState<number | null>(null)
  const [form, setForm] = useState<OpticSettings | null>(null)
  const [msg, setMsg] = useState<{ kind: 'success' | 'error'; text: string } | null>(null)
  const [active, setActive] = useState<FieldKey | null>(null)
  const [reason, setReason] = useState('') // dekanın değişiklik gerekçesi (işlem kaydına yazılır)
  const current = data.data?.find((t) => t.id === selected)
  useEffect(() => {
    if (data.data && selected === null && data.data.length > 0) setSelected(data.data[0].id)
  }, [data.data, selected])
  useEffect(() => {
    if (current) setForm(current.settings)
  }, [current])
  const save = useMutation({
    mutationFn: (o: OpticSettings) =>
      selected === NEW ? api.post<{ applied: boolean }>('/optic-templates', { ...o, reason }) : api.put<{ applied: boolean }>(`/optic-templates/${selected}`, { ...o, reason }),
    onSuccess: (r) => {
      setReason('')
      qc.invalidateQueries({ queryKey: ['optic'] })
      qc.invalidateQueries({ queryKey: ['optic-requests'] })
      if (r.applied && selected === NEW) setSelected(null) // yeni şablon listeye eklendi; ilk şablona dön
      setMsg({
        kind: 'success',
        text: r.applied
          ? 'Şablon kaydedildi ve uygulandı; yeni yüklemeler bu ayarlarla okunur.'
          : 'Öneri dekanlık onayına gönderildi. Dekan onaylayınca yeni yüklemeler bu şablonla da okunabilecek.',
      })
    },
    onError: (e) => setMsg({ kind: 'error', text: errorMessage(e) }),
  })
  const pick = (id: number) => {
    setSelected(id)
    setMsg(null)
    if (id === NEW && data.data?.[0]) setForm({ ...data.data[0].settings, name: '', isActive: false })
  }
  if (!form || !data.data) return <Spinner />
  return (
    <>
      {isDean && <ActiveFormCard key={data.data.find((t) => t.settings.isActive)?.id ?? 0} templates={data.data} />}
      <OpticEditor {...{ form, setForm, active, setActive, data: data.data, selected, pick, current, msg, save, isDean, reason, setReason }} />
    </>
  )
}

/** Dekan: fakültesinin aktif optik formunu (ortak şablonlar dahil) onaysız, gerekçe yazarak değiştirir; şablonun kendisine dokunulmaz. */
function ActiveFormCard({ templates }: { templates: OpticTemplate[] }) {
  const qc = useQueryClient()
  const [pick, setPick] = useState(String(templates.find((t) => t.settings.isActive)?.id ?? ''))
  const [reason, setReason] = useState('')
  const [msg, setMsg] = useState<{ kind: 'success' | 'error'; text: string } | null>(null)
  const save = useMutation({
    mutationFn: () => api.put('/optic-templates/active', { templateId: pick === '' ? null : Number(pick), reason }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['optic'] })
      setReason('')
      setMsg({ kind: 'success', text: 'Aktif format değiştirildi; yeni yüklemeler bu formla okunur. İşlem kaydına yazıldı.' })
    },
    onError: (e) => setMsg({ kind: 'error', text: errorMessage(e) }),
  })
  return (
    <Box title="Fakültemin Aktif Optik Formu">
      <p className="-mt-2 mb-4 text-sm text-gray-600">
        Yüklenen dosya şablonlarla otomatik eşleştirilir; okumalar eşit çıkarsa aktif form seçilir. Ortak şablonlar dahil istediğiniz formu onay beklemeden,
        gerekçe yazarak aktif yapabilirsiniz (şablonun kendisi değişmez, başka fakülteler etkilenmez).
      </p>
      <div className="flex flex-wrap items-end gap-3">
        <label className="block min-w-64 flex-1 text-sm">
          <span className="mb-1 block font-semibold">Aktif form</span>
          <select value={pick} onChange={(e) => setPick(e.target.value)} className="w-full rounded-lg border border-gray-200 bg-white px-3 py-2">
            <option value="">Otomatik (en iyi eşleşen)</option>
            {templates.map((t) => (
              <option key={t.id} value={t.id}>
                {t.settings.name} · {t.facultyName ?? 'Ortak'}
              </option>
            ))}
          </select>
        </label>
        <div className="min-w-64 flex-[2]">
          <Input label="Gerekçe (işlem kaydına yazılır)" value={reason} onChange={(e) => setReason(e.target.value)} placeholder="ör. Yeni okuyucuya geçildi" />
        </div>
        <Button onClick={() => save.mutate()} loading={save.isPending} disabled={reason.trim().length < 5}>
          Aktif Yap
        </Button>
      </div>
      {msg && (
        <div className="mt-3">
          <Alert kind={msg.kind}>{msg.text}</Alert>
        </div>
      )}
    </Box>
  )
}

/** Şablon düzenleyici: üstte sabit önizleme, altında renk kodlu alan kartları ve okuma sonucu. */
function OpticEditor({ form, setForm, active, setActive, data, selected, pick, current, msg, save, isDean, reason, setReason }: {
  form: OpticSettings
  setForm: (f: OpticSettings) => void
  active: FieldKey | null
  setActive: (k: FieldKey | null) => void
  data: OpticTemplate[]
  selected: number | null
  pick: (id: number) => void
  current: OpticTemplate | undefined
  msg: { kind: 'success' | 'error'; text: string } | null
  save: { mutate: (o: OpticSettings) => void; isPending: boolean }
  isDean: boolean
  reason: string
  setReason: (r: string) => void
}) {
  const preview = useOpticPreview(form)
  const kinds = useQuery({ queryKey: ['optic-extra-kinds'], queryFn: () => api.get<ExtraKind[]>('/optic-templates/extra-kinds'), staleTime: Infinity }).data ?? []
  const kind = kinds.find((k) => k.key === form.extraKind)
  // Tür seçilince ad (boşsa ya da önceki türün adıysa) türün adı olur; alan açıksa genişlik türün sütun sayısına çekilir.
  const pickKind = (key: string) => {
    const next = kinds.find((k) => k.key === key)
    const label = !form.extraLabel?.trim() || form.extraLabel === kind?.label ? (next?.label ?? null) : form.extraLabel
    const on = (form.extraStart ?? -1) >= 0
    const named = { ...form, extraKind: next?.key ?? null, extraLabel: label }
    // Alan kapalıyken tür seçmek onu açar: satırın sonuna eklenir (başlangıç = en son indis), önizlemede hemen görünür; boyutu sonra ayarlanır.
    // Alan açıksa yerinde kalır, türün sütun sayısına çekilir; yeni genişlik komşu alana binecekse boş bir yere taşınır.
    setForm(next ? placeOptional(named, 'extra', next.maxLength, on ? form.extraStart : 0, locks, !on) : named)
  }
  const [cascade, setCascade] = useState(true)
  const [locks, setLocks] = useState<SizeLocks>(DEFAULT_LOCKS)
  const toggleLock = (k: FieldKey) => setLocks((l) => ({ ...l, [k]: !l[k] }))
  // Kutuya girerken düzenin anlık görüntüsü: yazarken her değer bu düzenden hesaplanır, ara değerler ("15" yazılırken "1") birikmez.
  const [base, setBase] = useState<OpticSettings | null>(null)
  const openWidth = kind?.maxLength ?? 1 // ek alan -1'den açılırken ayrılacak sütun sayısı
  const live = (field: FieldKey, edge: 'start' | 'end', value: number) => setForm(moveField(base ?? form, field, edge, value, cascade, locks, openWidth))
  const step = (field: FieldKey, edge: 'start' | 'end', value: number) => setForm(moveField(form, field, edge, value, cascade, locks, openWidth))
  // İndeks kartları da satırdaki sırayla dizilir (önizleme kutularıyla aynı); yazarken kart yerinden zıplamasın diye düzenleme öncesi düzene göre.
  const columnOrder = spans(base ?? form).map((x) => x.key)
  const cards = [...opticFields].sort((a, b) => (columnOrder.indexOf(a.key) + 1 || 99) - (columnOrder.indexOf(b.key) + 1 || 99))

  return (
    <Box title="Optik Form Şablonları">
      <p className="-mt-2 mb-5 text-sm text-gray-600">
        Her optik okuyucu düzeni için bir şablon tanımlayın; hoca dosyayı yüklediğinde sistem sınıf listesiyle en çok eşleşen şablonu kendisi seçer.
        Sütunlar 0'dan sayılır: bir alan 0'da başlayıp 8'de bitiyorsa Başlangıç 0, Bitiş 8.
      </p>
      <div className="mb-4 flex flex-wrap items-end gap-3">
        <div className="flex flex-wrap gap-2">
          {data.map((t) => (
            <button
              key={t.id}
              type="button"
              onClick={() => pick(t.id)}
              className={`rounded-lg px-3 py-2 text-sm font-semibold ${selected === t.id ? 'bg-gray-900 text-white' : 'bg-gray-100 text-gray-700 hover:bg-gray-200'}`}
            >
              {t.settings.name}
              <span className="ml-2 text-xs font-normal opacity-70">{t.facultyName ?? 'Ortak'}</span>
              {t.settings.isActive && <span className="ml-2 rounded-full bg-emerald-100 px-2 py-0.5 text-xs font-semibold text-emerald-700">Aktif</span>}
              {t.hasPendingChange && <span className="ml-2 text-xs font-normal text-amber-500">onay bekliyor</span>}
            </button>
          ))}
          <button
            type="button"
            onClick={() => pick(NEW)}
            className={`flex items-center gap-1 rounded-lg px-3 py-2 text-sm font-semibold ${selected === NEW ? 'bg-gray-900 text-white' : 'bg-gray-100 text-gray-700 hover:bg-gray-200'}`}
          >
            <Plus className="size-4" /> Yeni Şablon
          </button>
        </div>
        <div className="ml-auto w-full sm:w-80">
          <Input label="Şablon Adı" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} placeholder="ör. Selçuk optik okuyucu" />
          <label className="mt-2 flex cursor-pointer items-start gap-2 text-sm text-gray-700">
            <input type="checkbox" checked={form.isActive ?? false} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} className="mt-0.5 size-4 accent-emerald-500" />
            <span>
              Aktif format olarak kullan
              <span className="block text-xs text-gray-500">Yüklenen dosya şablonlarla otomatik eşleştirilir; okumalar eşitse aktif şablon seçilir. Aynı kapsamda tek şablon aktif olur.</span>
            </span>
          </label>
        </div>
      </div>

      {/* Önizleme kaydırırken üstte kalır: hangi kutu değişirse değişsin sonucu aynı anda görülür. */}
      <div className="sticky top-2 z-20 mb-5">
        <OpticScanner
          extraSamples={kind?.samples}
          settings={form}
          active={active}
          locks={locks}
          onToggleLock={toggleLock}
          onReorder={(order, lineLength) => setForm(reorder(form, order, lineLength))}
        />
      </div>

      <label className="mb-3 flex w-fit cursor-pointer items-center gap-2 text-sm text-gray-700">
        <input type="checkbox" checked={cascade} onChange={(e) => setCascade(e.target.checked)} className="size-4 accent-amber-500" />
        Sağdaki alanlar da birlikte kaysın
        <span className="text-xs text-gray-500">(kapatırsanız yalnız düzenlediğiniz alan değişir; kilitli alanların boyutu hiç değişmez)</span>
      </label>
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
        {cards.map((f) => (
          <div
            key={f.key}
            onFocus={() => setActive(f.key)}
            onBlur={() => setActive(null)}
            className={`rounded-xl border border-l-4 border-gray-200 bg-white p-4 transition-shadow focus-within:shadow-md ${FIELD_STYLES[f.key].card}`}
          >
            <div className="flex items-center gap-2 font-semibold">
              <span className={`size-2.5 rounded-full ${FIELD_STYLES[f.key].dot}`} />
              {f.key === 'extra' && form.extraLabel?.trim() ? form.extraLabel.trim() : f.label}
              {f.key === 'extra' && form.extraLabel?.trim() && <span className="text-xs font-normal text-gray-400">ek alan</span>}
              <span className="ml-auto text-xs font-normal text-gray-400">
                {f.end && form[f.start] >= 0 && form[f.end] >= form[f.start] && `${form[f.end] - form[f.start] + 1} ${f.key === 'answers' ? 'soru' : 'karakter'}`}
              </span>
              <LockToggle locked={locks[f.key]} onToggle={() => toggleLock(f.key)} />
            </div>
            {f.hint && <p className="mt-0.5 text-xs text-gray-500">{f.hint}</p>}
            <div className="mt-3 flex gap-3">
              <NumberBox
                label="Başlangıç"
                value={form[f.start]}
                onBegin={() => setBase(form)}
                onEnd={() => setBase(null)}
                onLive={(v) => live(f.key, 'start', v)}
                onStep={(d) => step(f.key, 'start', form[f.start] + d)}
              />
              {f.end ? (
                <NumberBox
                  label={locks[f.key] ? 'Bitiş (boyut kilitli)' : 'Bitiş (dahil)'}
                  disabled={locks[f.key]}
                  value={form[f.end]}
                  onBegin={() => setBase(form)}
                  onEnd={() => setBase(null)}
                  onLive={(v) => live(f.key, 'end', v)}
                  onStep={(d) => step(f.key, 'end', form[f.end!] + d)}
                />
              ) : (
                <span className="flex flex-1 items-end pb-2.5 text-xs text-gray-500">→ satır sonu</span>
              )}
            </div>
            {f.key === 'extra' && (form.extraStart ?? -1) < 0 && (
              <Button
                variant="secondary"
                className="mt-3 w-full"
                onClick={() => setForm(placeOptional({ ...form, extraLabel: form.extraLabel ?? kind?.label ?? null }, 'extra', kind?.maxLength ?? 1, 0, locks))}
              >
                <Plus className="size-4" /> Ek alanı satırın sonuna ekle
              </Button>
            )}
            {f.key === 'extra' && (
              <label className="mt-3 block text-xs font-semibold text-gray-600">
                Ek alan türü
                <select
                  value={form.extraKind ?? ''}
                  onChange={(e) => pickKind(e.target.value)}
                  className="mt-1 w-full rounded-lg border border-gray-200 bg-white px-2 py-1.5 text-sm font-normal"
                >
                  <option value="">Serbest (kimlik bilgisi sayılır, gizli raporlarda maskelenir)</option>
                  {kinds.map((k) => (
                    <option key={k.key} value={k.key}>
                      {k.label}
                      {k.identity ? ' · kimlik bilgisi' : ''}
                    </option>
                  ))}
                </select>
                {kind && (
                  <span className="mt-1 block font-normal text-gray-500">
                    Biçim: {kind.hint}. Sütun sayısı {kind.minLength === kind.maxLength ? kind.minLength : `${kind.minLength}-${kind.maxLength}`}.
                    {(form.extraStart ?? -1) >= 0 &&
                      (form.extraEnd - form.extraStart + 1 < kind.minLength || form.extraEnd - form.extraStart + 1 > kind.maxLength) && (
                        <b className="ml-1 text-red-600">Şu an {form.extraEnd - form.extraStart + 1} sütun; kaydedilemez.</b>
                      )}
                  </span>
                )}
              </label>
            )}
            {f.key === 'extra' && (
              <label className="mt-3 block text-xs font-semibold text-gray-600">
                Ek alan adı (raporda sütun başlığı olur){(form.extraStart ?? -1) < 0 && <span className="ml-1 font-normal text-gray-400">· alan, başlangıç sütunu girilince okunur</span>}
                <input
                  value={form.extraLabel ?? ''}
                  maxLength={40}
                  onChange={(e) => setForm({ ...form, extraLabel: e.target.value || null })}
                  placeholder="ör. Salon"
                  className="mt-1 w-full rounded-lg border border-gray-200 bg-gray-50 px-2 py-1.5 text-sm font-normal"
                />
              </label>
            )}
          </div>
        ))}
        <div className="rounded-xl border border-l-4 border-gray-200 border-l-gray-800 bg-white p-4 text-sm">
          <div className="flex items-center gap-2 font-semibold">
            <span className="size-2.5 rounded-full bg-gray-800" />
            Cevap Anahtarı
          </div>
          <label className="mt-3 flex items-start gap-2 text-sm">
            <input
              type="checkbox"
              checked={form.firstLineIsAnswerKey}
              onChange={(e) => setForm({ ...form, firstLineIsAnswerKey: e.target.checked })}
              className="mt-0.5 size-4 accent-amber-500"
            />
            <span>
              İlk satır cevap anahtarıdır
              <span className="block text-xs text-gray-500">Kapalıysa "CEVAP ANAHTARI" yazan satır aranır.</span>
            </span>
          </label>
          <label className="mt-3 block text-xs font-semibold text-gray-600">
            Anahtar satırlarının öğrenci no'su
            <input
              value={form.answerKeyStudentNo ?? ''}
              onChange={(e) => setForm({ ...form, answerKeyStudentNo: e.target.value || null })}
              placeholder="ör. 000000000 (boş bırakılabilir)"
              className="mt-1 w-full rounded-lg border border-gray-200 bg-gray-50 px-3 py-2 font-mono text-sm text-gray-900 focus:border-gray-400 focus:bg-white focus:outline-none"
            />
          </label>
        </div>
      </div>

      <OpticPreviewResult settings={form} state={preview} extraKind={kind} />

      {current?.hasPendingChange && (
        <div className="mt-4">
          <Alert kind="warn">Bu şablon için önerilen bir değişiklik dekan onayı bekliyor. Yeni bir öneri gönderirseniz bekleyenin yerini alır.</Alert>
        </div>
      )}
      {msg && (
        <div className="mt-4">
          <Alert kind={msg.kind}>{msg.text}</Alert>
        </div>
      )}
      {current && !current.canEdit && (
        <div className="mt-4">
          <Alert kind="info">Bu şablon tüm fakültelerde ortak; içeriğini admin önerir, dekan onaylar. Fakülteniz için farklı bir düzen gerekiyorsa "Yeni Şablon" ile ekleyin; bu formu fakültenizde kullanmak istiyorsanız üstteki "Aktif Optik Form" kartından onaysız seçebilirsiniz.</Alert>
        </div>
      )}
      {isDean && (
        <div className="mt-6">
          <Input label="Değişiklik gerekçesi (işlem kaydına yazılır)" value={reason} onChange={(e) => setReason(e.target.value)} placeholder="ör. Okuyucu çıktısındaki sütunlar kaydı" />
        </div>
      )}
      <div className="mt-6 flex justify-end">
        <Button onClick={() => save.mutate(form)} loading={save.isPending} disabled={(!!current && !current.canEdit) || (isDean && reason.trim().length < 5)}>
          {isDean ? 'Kaydet ve Uygula' : 'Dekan Onayına Gönder'}
        </Button>
      </div>
    </Box>
  )
}

/**
 * Sütun indisi kutusu: sayı doğrudan yazılır (yazarken '-' ya da boş ara durumdur), ↑/↓ ve − / + birer birer değiştirir.
 * Her geçerli değer anında uygulanır ki önizleme eşzamanlı güncellensin.
 */
function NumberBox({ label, value, disabled, onBegin, onEnd, onLive, onStep }: {
  label: string
  value: number
  disabled?: boolean
  onBegin: () => void
  onEnd: () => void
  onLive: (v: number) => void
  onStep: (delta: number) => void
}) {
  const [draft, setDraft] = useState<string | null>(null)
  const apply = (text: string) => {
    if (!/^-?\d*$/.test(text)) return
    setDraft(text)
    if (/^-?\d+$/.test(text)) onLive(Number(text))
  }
  return (
    <div className="flex-1 text-xs font-semibold text-gray-600">
      <label className="block">
        {label}
        <div
          className={`mt-1 flex items-stretch overflow-hidden rounded-lg border border-gray-200 focus-within:border-gray-400 focus-within:bg-white ${disabled ? 'bg-gray-100 opacity-60' : 'bg-gray-50'}`}
        >
          <button type="button" tabIndex={-1} disabled={disabled} onClick={() => onStep(-1)} className="px-2 text-gray-500 hover:bg-gray-100 disabled:hover:bg-transparent" aria-label={`${label} bir azalt`}>
            <Minus className="size-3.5" />
          </button>
          <input
            type="text"
            inputMode="numeric"
            readOnly={disabled}
            value={draft ?? String(value)}
            onFocus={(e) => {
              onBegin()
              e.target.select()
            }}
            onBlur={() => {
              setDraft(null)
              onEnd()
            }}
            onChange={(e) => apply(e.target.value)}
            onKeyDown={(e) => {
              if (disabled || (e.key !== 'ArrowUp' && e.key !== 'ArrowDown')) return
              e.preventDefault()
              apply(String((Number(draft ?? value) || 0) + (e.key === 'ArrowUp' ? 1 : -1)))
            }}
            className="w-full min-w-0 bg-transparent px-1 py-2 text-center font-mono text-sm text-gray-900 focus:outline-none"
          />
          <button type="button" tabIndex={-1} disabled={disabled} onClick={() => onStep(1)} className="px-2 text-gray-500 hover:bg-gray-100 disabled:hover:bg-transparent" aria-label={`${label} bir artır`}>
            <Plus className="size-3.5" />
          </button>
        </div>
      </label>
    </div>
  )
}
