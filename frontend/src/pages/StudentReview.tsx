import { useQueryClient } from '@tanstack/react-query'
import { ChevronDown, Download, PencilLine, RefreshCw, Search } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { api, saveBlob, type ExamDetail, type ExamReport, type MatchRow, type StudentReport } from '../api'
import { Alert, Button, Input, Modal, errorMessage, fmt } from '../components/ui'
import { AnswersModal } from './wizard/MatchingStep'

/** Puan aralığı süzgeci. exclusiveMax: üst sınır dahil değil (grafikteki 10'luk dilimler gibi); elle girilen aralık dahildir. */
export interface ScoreRange {
  min: number
  max: number
  exclusiveMax: boolean
}
const inRange = (s: number, g: ScoreRange) => s >= g.min && (g.exclusiveMax ? s < g.max : s <= g.max)
/** Puan dağılımı grafiğinin i. dilimi (sayımlar grafikle birebir aynı: son dilim üst sınırı da içerir). */
export const binRange = (i: number, maxScore: number): ScoreRange => ({ min: (i * maxScore) / 10, max: ((i + 1) * maxScore) / 10, exclusiveMax: i < 9 })
const SORTS = { no: 'Numaraya göre', high: 'Puan: yüksekten düşüğe', low: 'Puan: düşükten yükseğe', name: 'Ada göre' } as const
type SortKey = keyof typeof SORTS

type Status = 'Girdi' | 'Kaldı' | 'Girmedi'
interface Row {
  id: number
  no: string
  name: string
  status: Status
  report: StudentReport | null
}

const tone: Record<Status, string> = {
  Girdi: 'bg-emerald-50 text-emerald-700',
  Kaldı: 'bg-red-100 text-red-700',
  Girmedi: 'bg-gray-100 text-gray-600',
}

/**
 * Raporun öğrenci bölümü: girenler, kalanlar ve girmeyenler tek listede; arama ve durum süzgeci.
 * Dersin öğretim elemanı öğrencinin sonucunu buradan düzeltir (girmedi, kaldı, elle cevap, klasik puan); kayıttan sonra analiz yeniden hesaplanır.
 */
export function StudentReview({ report: r, exam, onRefresh, refreshing, initialId = null, range = null, onRange = () => {} }: { report: ExamReport; exam?: ExamDetail; onRefresh: () => void; refreshing: boolean; initialId?: number | null; range?: ScoreRange | null; onRange?: (g: ScoreRange | null) => void }) {
  const rows: Row[] = [
    ...r.students.map((s) => ({ id: s.studentId, no: s.studentNo, name: s.fullName, status: (s.markedFailed ? 'Kaldı' : 'Girdi') as Status, report: s })),
    ...(r.absent ?? []).map((a) => ({ id: a.studentId, no: a.studentNo, name: a.fullName, status: 'Girmedi' as Status, report: null })),
  ].sort((a, b) => a.no.localeCompare(b.no))
  const [q, setQ] = useState('')
  const [filter, setFilter] = useState<Status | ''>('')
  const [selectedId, setSelectedId] = useState<number | null>(initialId)
  const [editing, setEditing] = useState(false)
  const [exportError, setExportError] = useState<string | null>(null)
  const needle = q.trim().toLocaleLowerCase('tr-TR')
  const [sort, setSort] = useState<SortKey>('no')
  const scored = rows.filter((x) => x.report) // puanı olanlar: girenler ve "kaldı" işaretliler (grafikteki sayımla aynı)
  const inBand = range ? scored.filter((x) => inRange(x.report!.score, range)) : []
  const [topMode, setTopMode] = useState<'best' | 'worst' | null>(null) // "en iyi / en kötü N kâğıt"
  const [topN, setTopN] = useState(3)
  const filtered = rows.filter(
    (x) => (!filter || x.status === filter) && (!range || (x.report && inRange(x.report.score, range))) && (!needle || x.no.includes(needle) || x.name.toLocaleLowerCase('tr-TR').includes(needle)),
  )
  const visible = topMode
    ? filtered
        .filter((x) => x.report)
        .sort((a, b) => (topMode === 'best' ? b.report!.score - a.report!.score : a.report!.score - b.report!.score))
        .slice(0, Math.max(1, topN))
    : filtered.sort((a, b) =>
        sort === 'high' ? (b.report?.score ?? -1) - (a.report?.score ?? -1) : sort === 'low' ? (a.report?.score ?? 1e9) - (b.report?.score ?? 1e9) : sort === 'name' ? a.name.localeCompare(b.name, 'tr') : a.no.localeCompare(b.no),
      )
  const num = (t: string) => (t.trim() === '' ? null : Number(t.replace(',', '.')))
  const setBound = (k: 'min' | 'max', t: string) => {
    const v = num(t)
    if (v !== null && Number.isNaN(v)) return
    onRange({ min: 0, max: r.maxScore, ...range, [k]: v ?? (k === 'min' ? 0 : r.maxScore), exclusiveMax: false })
  }
  const pct = (s: number) => (r.maxScore > 0 ? (s / r.maxScore) * 100 : 0)
  const [exportOpen, setExportOpen] = useState(false)
  const exportBox = useRef<HTMLSpanElement>(null)
  useEffect(() => {
    if (!exportOpen) return
    const close = (e: MouseEvent) => !exportBox.current?.contains(e.target as Node) && setExportOpen(false)
    document.addEventListener('mousedown', close)
    return () => document.removeEventListener('mousedown', close)
  }, [exportOpen])
  const filterTexts = () =>
    [
      filter && `Durum: ${filter}`,
      range && `Puan aralığı: ${fmt(range.min)} - ${fmt(range.max)}`,
      topMode && `${topMode === 'best' ? 'En iyi' : 'En kötü'} ${topN} kâğıt`,
      needle && `Arama: ${q.trim()}`,
      `Sıralama: ${topMode ? 'puana göre' : SORTS[sort]}`,
    ].filter((x): x is string => !!x)
  /** PDF / Excel / Word: sunucu ekrandaki sırayla aynı listeyi, rapor üst bilgisiyle üretir. */
  const exportServer = async (format: 'pdf' | 'xlsx' | 'docx') => {
    setExportOpen(false)
    setExportError(null)
    try {
      const blob = await api.post<Blob>(`/reports/exams/${r.examId}/student-list.${format}`, { studentIds: visible.map((x) => x.id), filters: filterTexts() })
      saveBlob(blob, `${r.courseCode}-${r.type}-ogrenci-listesi.${format}`)
    } catch (e) {
      setExportError(errorMessage(e))
    }
  }
  /** Ekrandaki (süzülmüş ve sıralı) listeyi Excel'in açabildiği CSV olarak indirir: ayraç ';', UTF-8 BOM (Türkçe karakterler bozulmaz). */
  const exportList = () => {
    const cell = (v: string | number | null | undefined) => `"${String(v ?? '').replace(/"/g, '""')}"`
    const num2 = (v: number) => String(Math.round(v * 100) / 100).replace('.', ',')
    const filters = filterTexts()
    const ocs = r.outcomes
    const head = ['Öğrenci No', 'Ad Soyad', 'Durum', 'Kitapçık', `Puan (/${fmt(r.maxScore)})`, 'Başarı %', ...ocs.map((o) => `ÖÇ${o.orderNo} %`)]
    const lines = [
      [`${r.courseCode} ${r.courseName} - ${r.type}`],
      [`Süzgeç: ${filters.join(' | ')}`],
      [`Listelenen: ${visible.length} / ${rows.length} öğrenci`],
      [],
      head,
      ...visible.map((x) => [
        x.no,
        x.name,
        x.status,
        x.report?.booklet ?? '',
        x.report ? num2(x.report.score) : '',
        x.report ? num2(pct(x.report.score)) : '',
        ...ocs.map((o) => (x.report && x.report.outcomeRates[String(o.id)] !== undefined ? num2(x.report.outcomeRates[String(o.id)]) : '')),
      ]),
    ]
    const csv = '\uFEFF' + lines.map((l) => l.map(cell).join(';')).join('\r\n')
    const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' }))
    const a = document.createElement('a')
    a.href = url
    a.download = `${r.courseCode}-${r.type}-ogrenci-listesi.csv`
    a.click()
    URL.revokeObjectURL(url)
  }
  const selected = rows.find((x) => x.id === selectedId)
  const count = (s: Status) => rows.filter((x) => x.status === s).length

  return (
    <>
      <div className="no-print mb-3 flex flex-wrap items-center gap-2">
        <div className="relative min-w-48 flex-1">
          <Search className="absolute top-2.5 left-3 size-4 text-gray-400" />
          <Input placeholder="Öğrenci ara (numara veya isim)…" value={q} onChange={(e) => setQ(e.target.value)} className="pl-9" />
        </div>
        <Button variant="secondary" onClick={onRefresh} loading={refreshing} title="Sınavdaki son değişikliklerle analizi yeniden hesaplar">
          <RefreshCw className="size-4" /> Analizi Güncelle
        </Button>
        <span ref={exportBox} className="relative inline-block">
          <Button variant="secondary" onClick={() => setExportOpen(!exportOpen)} disabled={visible.length === 0} aria-haspopup="menu" aria-expanded={exportOpen} title="Ekrandaki süzülmüş listeyi (puan, başarı ve öğrenme çıktısı yüzdeleriyle) dosya olarak indirir">
            <Download className="size-4" /> Listeyi İndir <ChevronDown className="size-4" />
          </Button>
          {exportOpen && (
            <div role="menu" className="absolute right-0 z-20 mt-1 min-w-40 overflow-hidden rounded-lg border border-gray-200 bg-white py-1 shadow-lg">
              {(['pdf', 'xlsx', 'docx'] as const).map((f) => (
                <button key={f} role="menuitem" className="block w-full px-4 py-2 text-left text-sm hover:bg-gray-100" onClick={() => exportServer(f)}>
                  {{ pdf: 'PDF', xlsx: 'Excel', docx: 'Word' }[f]}
                </button>
              ))}
              <button role="menuitem" className="block w-full border-t border-gray-100 px-4 py-2 text-left text-sm hover:bg-gray-100" onClick={() => { setExportOpen(false); exportList() }}>
                CSV
              </button>
            </div>
          )}
        </span>
      </div>
      {exportError && <div className="mb-3"><Alert kind="error">{exportError}</Alert></div>}
      <div className="no-print mb-3 rounded-xl border border-gray-100 bg-gray-50 p-3 text-sm">
        <div className="flex flex-wrap items-center gap-2">
          <span className="font-semibold">Puan aralığı</span>
          <input
            type="number"
            inputMode="decimal"
            aria-label="En az puan"
            placeholder="en az"
            value={range ? range.min : ''}
            onChange={(e) => setBound('min', e.target.value)}
            className="w-20 rounded-lg border border-gray-200 bg-white px-2 py-1 text-center"
          />
          <span>–</span>
          <input
            type="number"
            inputMode="decimal"
            aria-label="En çok puan"
            placeholder="en çok"
            value={range ? range.max : ''}
            onChange={(e) => setBound('max', e.target.value)}
            className="w-20 rounded-lg border border-gray-200 bg-white px-2 py-1 text-center"
          />
          <span className="text-xs text-gray-500">/ {fmt(r.maxScore)}</span>
          {range && (
            <button type="button" onClick={() => onRange(null)} className="ml-1 text-xs font-semibold text-gray-600 underline">
              Temizle
            </button>
          )}
          <label className="ml-auto flex items-center gap-1.5 text-xs text-gray-600">
            Sırala
            <select value={sort} onChange={(e) => setSort(e.target.value as SortKey)} className="rounded-lg border border-gray-200 bg-white px-2 py-1">
              {Object.entries(SORTS).map(([k, v]) => (
                <option key={k} value={k}>
                  {v}
                </option>
              ))}
            </select>
          </label>
        </div>
        <div className="mt-2 flex flex-wrap items-center gap-2 text-xs">
          <span className="font-semibold text-gray-600">Kâğıt seç</span>
          {(['best', 'worst'] as const).map((m) => (
            <button
              key={m}
              type="button"
              aria-pressed={topMode === m}
              onClick={() => setTopMode(topMode === m ? null : m)}
              className={`rounded-full border px-2.5 py-1 font-semibold ${topMode === m ? 'border-gray-900 bg-gray-900 text-white' : 'border-gray-200 bg-white text-gray-600 hover:bg-gray-100'}`}
            >
              {m === 'best' ? 'En iyi' : 'En kötü'} {topN} kâğıt
            </button>
          ))}
          <input
            type="number"
            min={1}
            max={Math.max(1, scored.length)}
            aria-label="Kaç kâğıt"
            value={topN}
            onChange={(e) => setTopN(Math.max(1, Number(e.target.value) || 1))}
            className="w-16 rounded-lg border border-gray-200 bg-white px-2 py-1 text-center"
          />
          {topMode && <span className="text-gray-500">puana göre sıralı {Math.min(topN, scored.length)} kâğıt listeleniyor (diğer süzgeçler de geçerli)</span>}
        </div>
        {range && (
          <p className="mt-2 text-gray-700">
            <b>{fmt(range.min)}</b> ≤ puan {range.exclusiveMax ? '<' : '≤'} <b>{fmt(range.max)}</b> aralığında <b>{inBand.length}</b> öğrenci var
            {scored.length > 0 && <> (puanı olan {scored.length} öğrencinin <b>%{fmt((inBand.length / scored.length) * 100)}</b>'i)</>}
            {inBand.length > 0 && <>; bu gruptaki ortalama <b>{fmt(inBand.reduce((a, x) => a + x.report!.score, 0) / inBand.length, 2)}</b></>}.
          </p>
        )}
      </div>
      <div className="no-print mb-3 flex flex-wrap gap-2 text-xs">
        {(['', 'Girdi', 'Kaldı', 'Girmedi'] as const).map((s) => (
          <button
            key={s || 'all'}
            type="button"
            aria-pressed={filter === s}
            onClick={() => setFilter(s)}
            className={`rounded-full border px-3 py-1 font-semibold ${filter === s ? 'border-gray-900 bg-gray-900 text-white' : 'border-gray-200 bg-white text-gray-600 hover:bg-gray-50'}`}
          >
            {s || 'Tümü'} {s ? count(s) : rows.length}
          </button>
        ))}
      </div>
      <ul className="max-h-64 divide-y divide-gray-100 overflow-auto rounded-xl border border-gray-100 text-sm" aria-label="Öğrenciler">
        {visible.length === 0 && <li className="px-3 py-6 text-center text-gray-500">Aramayla eşleşen öğrenci yok.</li>}
        {visible.map((x) => (
          <li key={x.id}>
            <button
              type="button"
              onClick={() => setSelectedId(x.id)}
              className={`flex w-full items-center gap-3 px-3 py-2 text-left ${x.id === selectedId ? 'bg-brand-soft' : 'hover:bg-gray-50'}`}
            >
              <span className="w-24 shrink-0 font-mono text-xs text-gray-500">{x.no}</span>
              <span className="min-w-0 flex-1 truncate font-semibold">{x.name}</span>
              {x.status === 'Girdi' ? (
                <span className="shrink-0">
                  <b>{fmt(x.report!.score, 2)}</b>
                  <span className="ml-1.5 text-xs text-gray-500">%{fmt(pct(x.report!.score))}</span>
                </span>
              ) : (
                <span className={`shrink-0 rounded-full px-2 py-0.5 text-xs ${tone[x.status]}`}>
                  {x.status}
                </span>
              )}
            </button>
          </li>
        ))}
      </ul>

      {!selected ? (
        <div className="mt-4 rounded-xl border border-dashed border-gray-200 py-8 text-center text-sm text-gray-500">Ayrıntıları görmek için listeden bir öğrenci seçin.</div>
      ) : (
        <div className="mt-4 space-y-4">
          <div className="flex flex-wrap items-center gap-x-4 gap-y-2 text-sm">
            <b className="text-[15px]">
              {selected.no} {selected.name}
            </b>
            <span className={`rounded-full px-2 py-0.5 text-xs ${tone[selected.status]}`}>
              {selected.status === 'Girmedi' ? 'Sınava girmedi' : selected.status}
            </span>
            {selected.report && (
              <>
                <span>Puan: <b>{fmt(selected.report.score, 2)}</b></span>
                {selected.report.booklet && <span>Kitapçık: <b>{selected.report.booklet}</b></span>}
                <span>Doğru: <b className="text-emerald-600">{selected.report.answers.filter((a) => a.correct).length}</b></span>
              </>
            )}
            {exam?.canEdit && (
              <Button variant="secondary" className="no-print ml-auto px-3 py-1" onClick={() => setEditing(true)}>
                <PencilLine className="size-4" /> Sonucu Düzenle
              </Button>
            )}
          </div>
          {selected.report && (
            <>
              <div className="grid grid-cols-5 gap-2 sm:grid-cols-8 md:grid-cols-10">
                {selected.report.answers.map((a) => (
                  <div key={a.no} className={`rounded-lg border px-1 py-1.5 text-center text-xs ${a.correct ? 'border-emerald-200 bg-emerald-50' : 'border-red-200 bg-red-50'}`}>
                    <div className="text-gray-500">S{a.no}</div>
                    <div className="font-semibold">{a.open ? fmt(a.score) : a.answer || '–'}</div>
                  </div>
                ))}
              </div>
              {Object.keys(selected.report.outcomeRates).length > 0 && (
                <div className="space-y-1.5 text-sm">
                  {r.outcomes
                    .filter((o) => selected.report!.outcomeRates[o.id] !== undefined)
                    .map((o) => {
                      const v = selected.report!.outcomeRates[o.id]
                      return (
                        <div key={o.id} className="flex items-center gap-3">
                          <span className="w-12 font-semibold">ÖÇ{o.orderNo}</span>
                          <div className="h-2 flex-1 overflow-hidden rounded-full bg-gray-100">
                            <div className="h-full rounded-full bg-emerald-500" style={{ width: `${Math.min(100, v)}%` }} />
                          </div>
                          <span className="w-12 text-right">%{fmt(v)}</span>
                        </div>
                      )
                    })}
                </div>
              )}
            </>
          )}
        </div>
      )}
      {editing && selected && exam && <EditStudent exam={exam} row={selected} onClose={() => setEditing(false)} onSaved={onRefresh} />}
    </>
  )
}

const FAILED = '__kaldi'
const ANSWERS = '__cevap'

/** Öğrencinin sonucunu düzeltir: girmedi / kaldı / elle cevap (optik kaydı yoksa) ve klasik soru puanları. */
function EditStudent({ exam, row, onClose, onSaved }: { exam: ExamDetail; row: Row; onClose: () => void; onSaved: () => void }) {
  const qc = useQueryClient()
  const fromOptic = row.report?.fromOptic ?? false
  const hasOptic = exam.format !== 'OpenEnded'
  const firstOpenBooklet = row.report?.booklet && exam.questions.some((q) => q.open && q.booklet === row.report!.booklet) ? row.report.booklet : exam.questions.find((q) => q.open)?.booklet
  const openQuestions = exam.questions.filter((q) => q.open && q.booklet === firstOpenBooklet).sort((a, b) => a.no - b.no)
  const manualAnswers = !!row.report && !fromOptic && !row.report.markedFailed && hasOptic
  const initial = row.status === 'Kaldı' ? FAILED : manualAnswers ? ANSWERS : ''
  const [choice, setChoice] = useState(initial)
  const [scores, setScores] = useState<Record<number, string>>(() =>
    Object.fromEntries((row.report?.answers ?? []).filter((a) => a.open).map((a) => [a.no, String(a.score)])),
  )
  const [reason, setReason] = useState('')
  const [answering, setAnswering] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const needsReason = !!exam.finalizedAt

  const done = async () => {
    await qc.invalidateQueries({ queryKey: ['students', exam.id] })
    await qc.invalidateQueries({ queryKey: ['matching', exam.id] })
    onSaved()
    onClose()
  }

  const manual = (body: { booklet?: string; answers: string | null; markedFailed: boolean }) =>
    api.put<MatchRow[]>(`/exams/${exam.id}/students/${row.id}/manual`, { ...body, reason })

  const save = async () => {
    setError('')
    if (needsReason && !reason.trim()) return setError('Sonuçlar kesinleşti; değişikliğin gerekçesini yazın.')
    setBusy(true)
    try {
      // Durum (optik kaydı olmayan öğrenci): elle cevap seçiliyse cevap penceresinde kaydedilir.
      if (!fromOptic && choice !== initial && choice !== ANSWERS) {
        if (choice === FAILED) await manual({ answers: null, markedFailed: true })
        else await manual({ answers: null, markedFailed: false })
      }
      // Klasik soru puanları (kaldı/girmedi seçilmediyse).
      const entered = Object.fromEntries(
        Object.entries(scores)
          .filter(([, v]) => v.trim() !== '')
          .map(([k, v]) => [k, Number(v.replace(',', '.'))]),
      )
      const changed = openQuestions.some((qq) => (scores[qq.no] ?? '') !== String(row.report?.answers.find((a) => a.no === qq.no)?.score ?? ''))
      if (openQuestions.length > 0 && choice !== FAILED && Object.keys(entered).length > 0 && changed)
        await api.put(`/exams/${exam.id}/question-scores`, [{ studentId: row.id, scores: entered, reason }])
      await done()
    } catch (e) {
      setError(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  if (answering)
    return (
      <AnswersModal
        row={{ studentId: row.id, studentNo: row.no, fullName: row.name, booklet: row.report?.booklet ?? '' } as MatchRow}
        booklets={exam.answerKeys.map((k) => ({ booklet: k.booklet, count: k.answers.length }))}
        busy={busy}
        error={error}
        onClose={() => setAnswering(false)}
        onSave={async (booklet, answers) => {
          if (needsReason && !reason.trim()) return setError('Sonuçlar kesinleşti; önce düzenleme penceresinde gerekçeyi yazın.')
          setBusy(true)
          setError('')
          try {
            await manual({ booklet, answers, markedFailed: false })
            await done()
          } catch (e) {
            setError(errorMessage(e))
          } finally {
            setBusy(false)
          }
        }}
      />
    )

  return (
    <Modal title={`${row.no} ${row.name}`} subtitle="Sonradan değişen sonucu girin; kaydedince analiz yeniden hesaplanır." onClose={onClose}>
      <div className="space-y-4 text-sm">
        {fromOptic ? (
          <Alert kind="info">
            Bu öğrencinin cevapları optikten okundu. Puanı düzeltmek ya da bonus vermek için{' '}
            <Link to={`/sinavlar/${exam.id}/giris`} className="font-semibold underline">sınavı düzenleyin</Link> (Not Düzenleme adımı).
          </Alert>
        ) : (
          <label className="block">
            <span className="mb-1 block font-semibold">Durum</span>
            <select value={choice} onChange={(e) => setChoice(e.target.value)} className="w-full rounded-lg border border-gray-200 bg-white px-3 py-2">
              <option value="">Girmedi</option>
              <option value={FAILED}>Kaldı</option>
              {hasOptic && <option value={ANSWERS}>Sınava girdi · cevaplarını gir</option>}
            </select>
            {choice === ANSWERS && (
              <Button variant="secondary" className="mt-2" onClick={() => setAnswering(true)}>
                <PencilLine className="size-4" /> {manualAnswers ? 'Cevapları Düzenle' : 'Cevapları Gir'}
              </Button>
            )}
          </label>
        )}

        {openQuestions.length > 0 && choice !== FAILED && (
          <div>
            <span className="mb-1 block font-semibold">Klasik soru puanları</span>
            <div className="flex flex-wrap gap-2">
              {openQuestions.map((qq) => (
                <label key={qq.no} className="flex items-center gap-1.5 rounded-lg border border-gray-200 px-2 py-1">
                  S{qq.no}
                  <input
                    value={scores[qq.no] ?? ''}
                    onChange={(e) => setScores((s) => ({ ...s, [qq.no]: e.target.value }))}
                    className="w-14 rounded border border-gray-200 bg-gray-50 px-1 py-0.5 text-center"
                    aria-label={`Soru ${qq.no} puanı`}
                  />
                  <span className="text-gray-400">/{qq.points}</span>
                </label>
              ))}
            </div>
            <p className="mt-1 text-xs text-gray-500">Puan girilen öğrenci sınava girmiş sayılır.</p>
          </div>
        )}

        {needsReason && <Input label="Değişiklik gerekçesi" value={reason} onChange={(e) => setReason(e.target.value)} placeholder="ör. Kayıp kağıt bulundu" />}
        {error && <Alert kind="error">{error}</Alert>}
        <Button className="w-full" loading={busy} onClick={save}>
          <RefreshCw className="size-4" /> Kaydet ve Analizi Güncelle
        </Button>
      </div>
    </Modal>
  )
}
