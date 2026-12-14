import { useQuery } from '@tanstack/react-query'
import { ChevronLeft, ChevronRight, FileText, GripVertical, Lock, LockOpen, Pause, Play, Upload } from 'lucide-react'
import { useEffect, useState, type ChangeEvent } from 'react'
import { api, type ExtraKind, type OpticSettings } from '../../api'
import { Alert, Spinner, errorMessage } from '../../components/ui'
import { dropOrder, spans, type OpticFieldName, type SizeLocks } from './opticLayout'

interface PreviewRow {
  line: number
  studentNo: string
  fullName: string
  examType: string
  booklet: string
  answers: string
  extra?: string
}

interface Preview {
  lines: string[]
  records: PreviewRow[]
  recordCount: number
  keys: Record<string, string>
  keyLines: number[]
}

export type FieldKey = 'studentNo' | 'name' | 'examType' | 'booklet' | 'answers' | 'extra'

/** Alan renkleri: ayar kartı ile önizlemedeki boyama aynı renkte, kullanıcı hangi kutunun hangi sütunları okuttuğunu eşleştirir. */
export const FIELD_STYLES: Record<FieldKey, { label: string; paint: string; chip: string; card: string; dot: string }> = {
  studentNo: { label: 'Öğrenci No', paint: 'bg-sky-100 text-sky-900', chip: 'bg-sky-100 text-sky-800 ring-sky-300', card: 'border-l-sky-400', dot: 'bg-sky-500' },
  name: { label: 'Ad Soyad', paint: 'bg-emerald-100 text-emerald-900', chip: 'bg-emerald-100 text-emerald-800 ring-emerald-300', card: 'border-l-emerald-400', dot: 'bg-emerald-500' },
  examType: { label: 'Sınav Türü', paint: 'bg-violet-100 text-violet-900', chip: 'bg-violet-100 text-violet-800 ring-violet-300', card: 'border-l-violet-400', dot: 'bg-violet-500' },
  booklet: { label: 'Kitapçık', paint: 'bg-amber-100 text-amber-900', chip: 'bg-amber-100 text-amber-800 ring-amber-300', card: 'border-l-amber-400', dot: 'bg-amber-500' },
  answers: { label: 'Cevaplar', paint: 'bg-rose-100 text-rose-900', chip: 'bg-rose-100 text-rose-800 ring-rose-300', card: 'border-l-rose-400', dot: 'bg-rose-500' },
  extra: { label: 'Ek Alan', paint: 'bg-orange-100 text-orange-900', chip: 'bg-orange-100 text-orange-800 ring-orange-300', card: 'border-l-orange-400', dot: 'bg-orange-500' },
}

/** Ek alanın etiketi hocanın verdiği ad (ör. "Kimlik"); ad yoksa "Ek Alan". Önizleme, kutular ve okuma sonucu başlığı bunu kullanır. */
export const fieldLabel = (k: FieldKey, s: OpticSettings) => (k === 'extra' && s.extraLabel?.trim()) || FIELD_STYLES[k].label

type Field = { key: FieldKey; start: number; end: number }

/** Ayarlardaki alanlar satırdaki sırayla (tarama hangi alanı önce geçerse o önce gelir); bitişsiz cevaplar satır sonuna kadar, kitapçık -1 ise yok. */
function fields(s: OpticSettings, lineLength: number): Field[] {
  return spans(s).map((x) => ({ key: x.key, start: x.start, end: x.end === Infinity ? Math.max(x.start, lineLength - 1) : x.end }))
}

/** Boyut kilidi düğmesi: kilitliyken alanın genişliği değişmez, yeri (başlangıcı) değişebilir. */
export function LockToggle({ locked, onToggle, compact }: { locked: boolean; onToggle: () => void; compact?: boolean }) {
  return (
    <button
      type="button"
      draggable={false}
      onClick={onToggle}
      aria-label={locked ? 'Boyut kilidini aç' : 'Boyutu kilitle'}
      aria-pressed={locked}
      title={locked ? 'Boyut kilitli: başka alan düzenlenirken genişliği değişmez. Açmak için tıklayın.' : 'Boyut açık: tıklayınca genişlik kilitlenir.'}
      className={`flex items-center gap-1 rounded-md px-1.5 py-0.5 text-[11px] font-semibold ${locked ? 'bg-gray-900 text-white' : 'bg-gray-100 text-gray-500 hover:bg-gray-200'}`}
    >
      {locked ? <Lock className="size-3" /> : <LockOpen className="size-3" />}
      {!compact && (locked ? 'Kilitli' : 'Açık')}
    </button>
  )
}


const SAMPLE_KEY = 'optik-onizleme-ornek'
type SampleFile = { name: string; base64: string }

/** İsteğe bağlı: kullanıcı okuyucunun ürettiği bir dosya seçerse ayarlar değiştikçe (300 ms gecikmeyle) sunucudaki gerçek okuyucuyla okunur. */
export function useOpticPreview(settings: OpticSettings) {
  // Son seçilen dosya tarayıcıda saklanır; seçilmemişse hiçbir dosya okunmaz.
  const [file, setFile] = useState<SampleFile | null>(() => {
    try {
      const saved = localStorage.getItem(SAMPLE_KEY)
      return saved ? (JSON.parse(saved) as SampleFile) : null
    } catch {
      return null
    }
  })
  const [fileError, setFileError] = useState('')
  const [debounced, setDebounced] = useState(settings)
  useEffect(() => {
    const t = setTimeout(() => setDebounced(settings), 300)
    return () => clearTimeout(t)
  }, [settings])

  const preview = useQuery({
    queryKey: ['optic-preview', file?.name, file?.base64.length, debounced],
    queryFn: () => api.post<Preview>('/optic-templates/preview', { settings: debounced, contentBase64: file!.base64 }),
    enabled: file !== null,
    retry: false,
    placeholderData: (prev) => prev, // ayar değişirken eski önizleme kalsın, ekran zıplamasın
  })

  const pick = (e: ChangeEvent<HTMLInputElement>) => {
    const f = e.target.files?.[0]
    e.target.value = ''
    if (!f) return
    if (f.size > 2_000_000) return setFileError('Örnek dosya en çok 2 MB olabilir.')
    setFileError('')
    const reader = new FileReader()
    reader.onload = () => {
      const picked = { name: f.name, base64: String(reader.result).split(',')[1] ?? '' }
      setFile(picked)
      try {
        localStorage.setItem(SAMPLE_KEY, JSON.stringify(picked))
      } catch {
        // depolama kapalı ya da dolu: yalnız bu oturumda kullanılır
      }
    }
    reader.readAsDataURL(f)
  }
  return { file, fileError, pick, preview }
}

type PreviewState = ReturnType<typeof useOpticPreview>

function FilePicker({ state, compact }: { state: PreviewState; compact?: boolean }) {
  return (
    <label
      className={`inline-flex cursor-pointer items-center gap-2 rounded-lg border border-gray-300 bg-white font-semibold text-gray-700 hover:bg-gray-50 ${compact ? 'px-2.5 py-1.5 text-xs' : 'px-4 py-2 text-sm'}`}
    >
      {state.file ? <FileText className="size-4" /> : <Upload className="size-4" />}
      {state.file ? state.file.name : 'Örnek optik .txt seç'}
      <input type="file" accept=".txt,text/plain" className="hidden" onChange={state.pick} aria-label="Önizleme için örnek optik dosyası" />
    </label>
  )
}

/**
 * Önizleme dosyaya bağlı değildir: şablonun kendisinden üretilir. Örnek öğrencilerin değerleri tanımlı sütunlara yazılır
 * (alan genişliğine göre kırpılır/boşlukla tamamlanır); alanların yeri ya da sırası değişince satır da değişir.
 */
const DEMO_STUDENTS: Record<FieldKey, string>[] = [
  { studentNo: '233301533', name: 'AYŞE YILMAZ', examType: 'V', booklet: 'A', answers: 'ABCDEEDCBAABCDEEDCBA', extra: '' },
  { studentNo: '233301006', name: 'MEHMET KAYA', examType: 'V', booklet: 'B', answers: 'BCDAE ACDBEABC DEBCA', extra: '' },
  { studentNo: '243301001', name: 'ZEYNEP ÇELİK', examType: 'F', booklet: 'A', answers: 'CDEABBCDEACDEAB ABCD', extra: '' },
]
const DEMO_ANSWERS = DEMO_STUDENTS[0].answers.length

/** Örnek öğrencinin optik satırı: her alan kendi sütunlarına; bitişsiz cevaplar örnek cevap sayısı kadar. */
function demoLine(s: OpticSettings, d: Record<FieldKey, string>): string {
  const cols: string[] = []
  for (const x of spans(s)) {
    const width = (x.end === Infinity ? d.answers.length : x.end - x.start + 1)
    const text = d[x.key].padEnd(width).slice(0, width)
    for (let i = 0; i < width; i++) if (x.start + i >= 0) cols[x.start + i] = text[i]
  }
  return Array.from(cols, (c) => c ?? ' ').join('')
}

/** Alanlar çakışıyor mu (kayıtta da reddedilir); önizleme yine çizilir, üstte uyarı çıkar. */
function overlapping(s: OpticSettings): boolean {
  const list = spans(s)
  return list.some((x, i) => x.start < 0 || (i > 0 && x.start <= list[i - 1].end))
}

const SCAN_MS = 45 // sütun başına süre
/** Numara, tür ve kitapçık sabit boyutlu küçük kutular; uzunluğu değişen ad soyad ve cevaplar kalan yeri paylaşır. */
const BOX_WIDTH: Record<FieldKey, string> = {
  studentNo: 'w-48 flex-none',
  examType: 'w-40 flex-none',
  booklet: 'w-36 flex-none',
  extra: 'w-40 flex-none',
  name: 'min-w-48 flex-1',
  answers: 'min-w-64 flex-[2]',
}
const HOLD = 30 // satır bitince bekleme (tik)

/** Satırdaki karakterler: alan rengine boyanır; reveal'den önceki sütunlar boyalı, sonrası gri (tarama efekti). */
function PaintedLine({ line, settings, reveal, active }: { line: string; settings: OpticSettings; reveal: number; active: FieldKey | null }) {
  const f = fields(settings, line.length)
  return (
    <>
      {Array.from(line).map((ch, i) => {
        const field = f.find((x) => i >= x.start && i <= x.end)
        const lit = field && i < reveal && (!active || active === field.key)
        return (
          <span
            key={i}
            title={`Sütun ${i}${field ? ` · ${fieldLabel(field.key, settings)}` : ''}`}
            className={`inline-block w-[1ch] text-center transition-colors duration-150 ${lit ? FIELD_STYLES[field.key].paint : field && i < reveal ? 'text-gray-400' : 'text-gray-300'}`}
          >
            {ch === ' ' ? '·' : ch}
          </span>
        )
      })}
    </>
  )
}

/**
 * Okuyucu taraması: örnek dosyadan bir öğrenci satırı büyük gösterilir, tarama çizgisi soldan sağa geçer, geçtiği alanlar
 * boyanır ve okunan değerler alttaki karta düşer; satır bitince sıradakine geçer. Bir alan kutusuna odaklanınca o alan öne çıkar,
 * aynı satır döngüde taranır ve her değer değişikliğinde tarama baştan başlar. "Hareketi azalt" tercihinde animasyon yoktur.
 */
export function OpticScanner({ settings, active, locks, onToggleLock, onReorder, extraSamples }: {
  settings: OpticSettings
  extraSamples?: string[]
  active: FieldKey | null
  locks: SizeLocks
  onToggleLock: (k: FieldKey) => void
  /** Kutular yeniden sıralanınca: yeni sıra ve satır uzunluğu (bitişsiz cevaplar araya girerse genişliği buradan). */
  onReorder: (order: OpticFieldName[], lineLength: number) => void
}) {
  // Ek alan örneği seçilen türün örnek değeridir (kimlik no, salon…); tür yoksa nötr "ÖRNEK".
  const rows = DEMO_STUDENTS.map((d0, i) => {
    const d = { ...d0, extra: extraSamples?.[i] ?? `ÖRNEK ${i + 1}` }
    const line = demoLine(settings, d)
    const read = (k: FieldKey) => {
      const x = spans(settings).find((y) => y.key === k)
      return x ? line.slice(Math.max(0, x.start), x.end === Infinity ? undefined : x.end + 1).trim() : ''
    }
    return { line, studentNo: read('studentNo'), fullName: read('name'), examType: read('examType'), booklet: read('booklet'), answers: read('answers'), extra: read('extra') }
  })
  const [idx, setIdx] = useState(0)
  const [pos, setPos] = useState(0)
  const [playing, setPlaying] = useState(true)
  const [round, setRound] = useState(0) // düzenlerken aynı satırı yeniden taramak için
  const [reduced] = useState(() => typeof window !== 'undefined' && window.matchMedia('(prefers-reduced-motion: reduce)').matches)
  const row = rows.length ? rows[idx % rows.length] : undefined
  const line = row?.line ?? ''
  const still = !playing || reduced
  const settingsKey = JSON.stringify(settings)

  // Tarama: satır, ayar ya da durum değişince baştan başlar; durağan modda satır tamamen okunmuş görünür.
  useEffect(() => {
    if (!line) return
    if (still) {
      setPos(line.length + HOLD)
      return
    }
    setPos(0)
    const t = setInterval(() => setPos((p) => p + 1), SCAN_MS)
    return () => clearInterval(t)
  }, [line, still, settingsKey, round])
  useEffect(() => {
    if (still || !line || pos < line.length + HOLD) return
    if (active) setRound((r) => r + 1) // alan düzenlenirken başka öğrenciye geçme, aynı satırı yeniden tara
    else setIdx((i) => (i + 1) % Math.max(rows.length, 1))
  }, [pos, still, line, rows.length, active])

  const legend = fields(settings, Math.max(50, line.length))
  const [drag, setDrag] = useState<FieldKey | null>(null)
  const [drop, setDrop] = useState<{ key: FieldKey; side: 'before' | 'after' } | null>(null)
  const order = legend.map((f) => f.key)
  const lineLength = settings.answersStart + DEMO_ANSWERS
  const place = (k: FieldKey, target: FieldKey, side: 'before' | 'after') => {
    const next = dropOrder(order, k, target, side)
    if (next.join() !== order.join()) onReorder(next, lineLength)
  }
  const range = (f: Field) =>
    f.key === 'answers' && settings.answersEnd < 0 ? `${f.start}→` : f.start === f.end ? `${f.start}` : `${f.start}–${f.end}`
  const read = (k: FieldKey) => {
    const f = legend.find((x) => x.key === k)
    return f !== undefined && pos > (k === 'answers' ? f.start : f.end)
  }
  const step = (d: number) => {
    setIdx((i) => (i + d + rows.length) % rows.length)
    setPlaying(false)
  }
  // Kutular satırdaki sütun sırasıyla (cevaplar da sırasındaki yerde); değerler tarama çizgisi geçtikçe düşer.
  const values: Record<FieldKey, string> = row
    ? {
        studentNo: row.studentNo,
        name: row.fullName,
        examType: row.examType,
        booklet: row.booklet,
        extra: row.extra,
        answers: still ? row.answers : row.answers.slice(0, Math.max(0, pos - settings.answersStart)),
      }
    : { studentNo: '', name: '', examType: '', booklet: '', answers: '', extra: '' }

  return (
    <div className="overflow-hidden rounded-xl border border-gray-200 bg-white shadow-md">
      <div className="flex flex-wrap items-center justify-between gap-3 border-b border-gray-100 px-4 py-2.5">
        <div className="flex flex-wrap items-center gap-2">
          <span className="mr-1 font-semibold">Önizleme</span>
          {legend.map((f) => (
            <span
              key={f.key}
              className={`rounded-md px-2 py-0.5 text-xs font-semibold ring-1 transition-opacity ${FIELD_STYLES[f.key].chip} ${active && active !== f.key ? 'opacity-40' : ''}`}
            >
              {fieldLabel(f.key, settings)} <span className="font-mono font-normal">{range(f)}</span>
            </span>
          ))}
        </div>
        <div className="flex items-center gap-2">
          {row && (
            <div className="flex items-center gap-1 text-xs text-gray-500">
              <button type="button" onClick={() => step(-1)} className="rounded p-1 hover:bg-gray-100" aria-label="Önceki satır">
                <ChevronLeft className="size-4" />
              </button>
              <span className="tabular-nums">
                Örnek öğrenci {(idx % rows.length) + 1}/{rows.length}
              </span>
              <button type="button" onClick={() => step(1)} className="rounded p-1 hover:bg-gray-100" aria-label="Sonraki satır">
                <ChevronRight className="size-4" />
              </button>
              {!reduced && (
                <button
                  type="button"
                  onClick={() => setPlaying(!playing)}
                  className="rounded p-1 hover:bg-gray-100"
                  aria-label={playing ? 'Taramayı duraklat' : 'Taramayı başlat'}
                >
                  {playing ? <Pause className="size-4" /> : <Play className="size-4" />}
                </button>
              )}
            </div>
          )}
        </div>
      </div>

      {!row ? null : (
        <div className="px-4 py-3">
          {overlapping(settings) && (
            <div className="mb-2 rounded-md bg-red-50 px-3 py-1.5 text-xs font-semibold text-red-700">
              Alanlar çakışıyor: bir sütunu iki alan okuyamaz. Kutuların yerini ya da indeksleri düzeltin; bu haliyle kaydedilemez.
            </div>
          )}
          {/* Taranan satır: büyük yazı, üstte sütun cetveli, üzerinde parlayan tarama çizgisi. */}
          <p className="mb-1 text-[11px] text-gray-400">Örnek öğrencilerle şablondan üretilen satır; gerçek okuyucu bu sütunları böyle okur.</p>
          <div className="overflow-x-auto overflow-y-hidden py-1">
            <div className="relative inline-block min-w-full font-mono text-xl leading-9 whitespace-pre">
              <div className="flex text-[11px] leading-4 text-gray-400 select-none">
                {Array.from({ length: line.length }, (_, i) => (
                  <span key={i} className="inline-block w-[1ch] text-center text-xl leading-4">
                    <span className="text-[11px]">{i % 10 === 0 ? i : i % 5 === 0 ? '·' : ''}</span>
                  </span>
                ))}
              </div>
              <div className="relative">
                <PaintedLine line={line} settings={settings} reveal={pos} active={active} />
                {!still && pos < line.length && (
                  <span
                    aria-hidden
                    className="pointer-events-none absolute -top-1 -bottom-1 w-[2px] rounded bg-sky-500 shadow-[0_0_14px_5px_rgba(14,165,233,0.45)]"
                    style={{ left: `${pos}ch`, transition: `left ${SCAN_MS}ms linear` }}
                  />
                )}
              </div>
            </div>
          </div>

          {/* Okunan alanlar: satırdaki sırayla kutular. Kutuyu tutup başka kutunun soluna/sağına bırakınca sütunlar yeniden dizilir. */}
          <div className="mt-3 flex flex-wrap gap-2 rounded-lg bg-gray-50 p-3" onDragOver={(e) => drag && e.preventDefault()}>
            {legend.map((f) => {
              const value = values[f.key]
              const shown = still || read(f.key) || (f.key === 'answers' && value.length > 0)
              const bad = f.key === 'studentNo' && shown && !/^\d+$/.test(value)
              const i = order.indexOf(f.key)
              return (
                <div
                  key={f.key}
                  draggable
                  tabIndex={0}
                  aria-label={`${fieldLabel(f.key, settings)}, sütun ${range(f)}. Sürükleyin ya da Alt + ok tuşlarıyla taşıyın.`}
                  title="Sürükleyip başka bir kutunun soluna/sağına bırakın (klavye: Alt + ← / →)"
                  onDragStart={(e) => {
                    e.dataTransfer.effectAllowed = 'move'
                    e.dataTransfer.setData('text/plain', f.key)
                    setDrag(f.key)
                  }}
                  onDragOver={(e) => {
                    if (!drag) return
                    e.preventDefault()
                    const r = e.currentTarget.getBoundingClientRect()
                    const side = e.clientX < r.left + r.width / 2 ? 'before' : 'after'
                    if (drop?.key !== f.key || drop.side !== side) setDrop({ key: f.key, side })
                  }}
                  onDrop={(e) => {
                    e.preventDefault()
                    if (drag && drop) place(drag, drop.key, drop.side)
                    setDrag(null)
                    setDrop(null)
                  }}
                  onDragEnd={() => {
                    setDrag(null)
                    setDrop(null)
                  }}
                  onKeyDown={(e) => {
                    if (!e.altKey || (e.key !== 'ArrowLeft' && e.key !== 'ArrowRight')) return
                    e.preventDefault()
                    const j = i + (e.key === 'ArrowLeft' ? -1 : 1)
                    if (j >= 0 && j < order.length) place(f.key, order[j], e.key === 'ArrowLeft' ? 'before' : 'after')
                  }}
                  className={`relative min-w-0 cursor-grab rounded-md bg-white px-3 py-1.5 ring-1 ring-gray-200 transition-[opacity,box-shadow] duration-200 select-none focus:ring-2 focus:ring-sky-400 focus:outline-none active:cursor-grabbing ${
                    BOX_WIDTH[f.key]
                  } ${drag === f.key ? 'opacity-40' : active && active !== f.key ? 'opacity-40' : ''} ${active === f.key ? 'ring-2 ring-gray-300' : ''}`}
                >
                  {drop?.key === f.key && drag !== f.key && (
                    <span aria-hidden className={`absolute inset-y-0 w-1 rounded-full bg-sky-500 ${drop.side === 'before' ? '-left-1.5' : '-right-1.5'}`} />
                  )}
                  <div className="flex items-center gap-1.5 text-[11px] font-semibold whitespace-nowrap text-gray-500">
                    <GripVertical className="-ml-1.5 size-3.5 text-gray-300" />
                    <span className={`size-2 rounded-full ${FIELD_STYLES[f.key].dot}`} />
                    {fieldLabel(f.key, settings)}
                    <span className="font-mono font-normal text-gray-400">{range(f)}</span>
                    <span className="ml-auto">
                      <LockToggle locked={locks[f.key]} onToggle={() => onToggleLock(f.key)} compact />
                    </span>
                  </div>
                  <div
                    className={`truncate font-mono text-sm transition-all duration-300 ${shown ? 'translate-y-0 opacity-100' : 'translate-y-1 opacity-0'} ${
                      bad ? 'font-semibold text-red-600' : 'text-gray-900'
                    } ${f.key === 'answers' ? 'tracking-wider' : ''}`}
                  >
                    {value || '—'}
                  </div>
                </div>
              )
            })}
            {settings.bookletStart < 0 && (
              <div className={`min-w-0 rounded-md border border-dashed border-gray-300 px-3 py-1.5 ${BOX_WIDTH.booklet}`}>
                <div className="flex items-center gap-1.5 text-[11px] font-semibold text-gray-500">
                  <span className={`size-2 rounded-full ${FIELD_STYLES.booklet.dot}`} />
                  Kitapçık
                </div>
                <div className="text-xs text-gray-400">Okunmuyor (sütun -1)</div>
              </div>
            )}
            {(settings.extraStart ?? -1) < 0 && (
              <div className={`min-w-0 rounded-md border border-dashed border-gray-300 px-3 py-1.5 ${BOX_WIDTH.extra}`}>
                <div className="flex items-center gap-1.5 text-[11px] font-semibold text-gray-500">
                  <span className={`size-2 rounded-full ${FIELD_STYLES.extra.dot}`} />
                  {fieldLabel('extra', settings)}
                </div>
                <div className="text-xs text-gray-400">İsteğe bağlı · kullanılmıyor (-1)</div>
              </div>
            )}
          </div>
        </div>
      )}
    </div>
  )
}

/** Dosyanın ilk satırları, alanlara göre boyalı (okuma sonucunda; tüm satırlarda hizayı görmek için). */
function RawLines({ settings, data }: { settings: OpticSettings; data: Preview }) {
  const width = Math.max(50, ...data.lines.map((l) => l.length))
  return (
    <div className="mb-4 max-h-80 overflow-auto rounded-lg border border-gray-100 px-2 pb-2 font-mono text-[13px] leading-6">
      <div className="sticky top-0 z-10 flex border-b border-gray-100 bg-white pt-2 text-gray-400 select-none">
        <span className="w-16 shrink-0" />
        {Array.from({ length: width }, (_, i) => (
          <span key={i} className="inline-block w-[1ch] text-center">{i % 10 === 0 ? Math.floor(i / 10) % 10 : i % 5 === 0 ? '·' : ' '}</span>
        ))}
      </div>
      {data.lines.map((l, n) => {
        const isKey = data.keyLines.includes(n + 1)
        return (
          <div key={n} className={`flex whitespace-pre ${isKey ? 'rounded bg-gray-100' : ''}`}>
            <span className={`w-16 shrink-0 pr-2 text-right text-xs leading-6 ${isKey ? 'font-semibold text-gray-700' : 'text-gray-400'}`}>
              {isKey ? 'anahtar' : n + 1}
            </span>
            <PaintedLine line={l} settings={settings} reveal={l.length} active={null} />
          </div>
        )
      })}
    </div>
  )
}

/** Okuma sonucu: bulunan cevap anahtarları ve öğrenci satırları (uzun olduğu için sabit panelin dışında). */
export function OpticPreviewResult({ settings, state, extraKind }: { settings: OpticSettings; state: PreviewState; extraKind?: ExtraKind }) {
  const data = state.preview.data
  return (
    <div className="mt-6 rounded-xl border border-gray-200 bg-white p-5">
      <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
        <span className="font-semibold">
          Gerçek dosyayla dene <span className="font-normal text-gray-500">(isteğe bağlı)</span>
        </span>
        <div className="flex items-center gap-3">
          {data && state.file && (
            <span className="text-sm text-gray-500">
              {data.recordCount} öğrenci satırı{data.recordCount > data.records.length ? ` (ilk ${data.records.length} gösteriliyor)` : ''}
            </span>
          )}
          <FilePicker state={state} compact />
        </div>
      </div>
      {state.fileError && <Alert kind="error">{state.fileError}</Alert>}
      {!state.file ? (
        <p className="text-sm text-gray-500">
          Şablon dosyasız hazırlanır. Elinizde okuyucunun ürettiği bir .txt varsa seçip bu ayarlarla nasıl okunduğunu görebilirsiniz; dosya kaydedilmez.
        </p>
      ) : state.preview.isError ? (
        <Alert kind="error">{errorMessage(state.preview.error)}</Alert>
      ) : !data ? (
        <Spinner />
      ) : (
        <PreviewDetails settings={settings} data={data} extraKind={extraKind} />
      )}
    </div>
  )
}

function PreviewDetails({ settings, data, extraKind }: { settings: OpticSettings; data: Preview; extraKind?: ExtraKind }) {
  return (
    <>
      <RawLines settings={settings} data={data} />
      {Object.keys(data.keys).length === 0 ? (
        <Alert kind="warn">Bu ayarlarla cevap anahtarı satırı bulunamadı; hoca anahtarı elle girmek zorunda kalır.</Alert>
      ) : (
        <div className="mb-4 space-y-1 rounded-lg bg-gray-50 px-4 py-3 text-sm">
          {Object.entries(data.keys).map(([b, k]) => (
            <div key={b}>
              <b>Anahtar{b ? ` (Kitapçık ${b})` : ''}:</b> <span className="font-mono tracking-wider">{k}</span> <span className="text-gray-500">· {k.length} soru</span>
            </div>
          ))}
        </div>
      )}
      <div className="max-h-96 overflow-auto rounded-lg border border-gray-100">
        <table className="w-full text-sm">
          <thead className="sticky top-0 bg-gray-50 text-left text-xs text-gray-500">
            <tr>
              <th className="px-3 py-2">Satır</th>
              {(['studentNo', 'name', 'examType', 'booklet', 'answers', ...(data.records.some((r) => r.extra) ? (['extra'] as const) : [])] as const).map((k) => (
                <th key={k} className="px-3 py-2">
                  <span className={`mr-1.5 inline-block size-2 rounded-full ${FIELD_STYLES[k].dot}`} />
                  {fieldLabel(k, settings)}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {data.records.map((r) => (
              <tr key={r.line} className="border-t border-gray-100">
                <td className="px-3 py-1.5 text-gray-400">{r.line}</td>
                <td className={`px-3 py-1.5 font-mono ${/^\d+$/.test(r.studentNo) ? '' : 'font-semibold text-red-600'}`}>{r.studentNo || '—'}</td>
                <td className="px-3 py-1.5">{r.fullName || '—'}</td>
                <td className="px-3 py-1.5">{r.examType || '—'}</td>
                <td className="px-3 py-1.5">{r.booklet || '—'}</td>
                <td className="px-3 py-1.5 font-mono tracking-wider">{r.answers}</td>
                {data.records.some((x) => x.extra) && (
                  <td className={`px-3 py-1.5 ${r.extra && extraKind && !new RegExp(extraKind.pattern).test(r.extra) ? 'font-semibold text-red-600' : ''}`}>{r.extra || '—'}</td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <p className="mt-2 text-xs text-gray-500">
        Rakam dışı karakter içeren numaralar kırmızıdır: alan yanlış yerdeyse ya da okuyucu haneyi okuyamamışsa böyle görünür.
      </p>
    </>
  )
}
