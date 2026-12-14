import { useQuery } from '@tanstack/react-query'
import { Check, ChevronLeft, ChevronRight, Plus, Sparkles, Trash2 } from 'lucide-react'
import { useRef, useState } from 'react'
import { api, type ExamDetail, type ExamStudent, type OpticRow } from '../../api'
import { Alert, Button, Card, Input, Spinner, errorMessage, fmt } from '../../components/ui'
import { distribute } from './points'
import type { StepProps } from './ExamWizard'

const OPTIONS = ['A', 'B', 'C', 'D', 'E']
const LETTERS = ['A', 'B', 'C', 'D', 'E', 'F']
const CANCELLED = '*'

/** Yapay zekânın soru kağıdından okuduğu anahtar; okunamayan soru "" ve notlarda. */
interface KeyReading {
  model: string
  booklet: string
  answers: string[]
  notes: string[]
}
/** Kitapçık başına: hangi model okudu, notlar ve yapay zekânın doldurduğu (henüz elle dokunulmamış) sorular. */
interface AiState {
  model: string
  notes: string[]
  filled: number[]
}

/** Bir kitapçığın kendi soruları: anahtar ve puanlar. Kitapçıkların soruları/sıraları farklıdır. */
interface BookletState {
  booklet: string
  answers: string[]
  points: number[]
}

export default function AnswerKeyStep({ exam, next, back, reason, needReason }: StepProps) {
  const rows = useQuery({ queryKey: ['optic-rows', exam.id], queryFn: () => api.get<OpticRow[]>(`/exams/${exam.id}/optic-rows`) })
  if (!rows.data) return <Spinner />
  return <Editor exam={exam} rows={rows.data} next={next} back={back} reason={reason} needReason={needReason} />
}

function initialBooklets(exam: ExamDetail, rows: OpticRow[]): BookletState[] {
  if (exam.answerKeys.length > 0)
    return exam.answerKeys.map((k) => ({
      booklet: k.booklet,
      answers: k.answers,
      points: exam.questions.filter((q) => q.booklet === k.booklet && !q.open).sort((a, b) => a.no - b.no).map((q) => q.points),
    }))
  // Anahtar satırı yoksa: optikteki kitapçıklar, soru sayısı en uzun cevap dizisi.
  const letters = [...new Set(rows.map((r) => r.booklet).filter(Boolean))].sort()
  return (letters.length ? letters : ['A']).map((b) => {
    const n = Math.max(1, ...rows.filter((r) => r.booklet === b).map((r) => r.answers.length))
    return { booklet: b, answers: Array(n).fill(''), points: distribute(exam.maxScore || 100, n) }
  })
}

function Editor({ exam, rows, next, back, reason, needReason }: StepProps & { rows: OpticRow[] }) {
  const mixed = exam.format === 'Mixed'
  const [maxScore, setMaxScore] = useState(exam.maxScore || 100)
  const [multi, setMulti] = useState(exam.allowMultipleCorrect)
  // Karma: çoktan seçmeli sorulardan sonra gelen klasik soruların puanları (bütün kitapçıklarda aynı).
  const [openPoints, setOpenPoints] = useState<number[]>(() => {
    const first = exam.answerKeys[0]?.booklet
    return exam.questions.filter((q) => q.open && q.booklet === first).sort((a, b) => a.no - b.no).map((q) => q.points)
  })
  // Karma: klasik soruların numaraları (puanlarıyla aynı sırada); çoktan seçmeli sorular kalan numaraları alır.
  const [openNos, setOpenNos] = useState<number[]>(() => {
    const first = exam.answerKeys[0]?.booklet
    return exam.questions.filter((q) => q.open && q.booklet === first).map((q) => q.no).sort((a, b) => a - b)
  })
  const openSum = openPoints.reduce((a, x) => a + x, 0)
  const mcMax = maxScore - openSum
  const [booklets, setBooklets] = useState<BookletState[]>(() => initialBooklets(exam, rows))
  const [dynamic, setDynamic] = useState(() => booklets.every((b) => b.points.every((p, i, a) => i === a.length - 1 || p === a[0])))
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  // "Uygula" sonrası doğru/yanlış tablosu; anahtar değişirse tekrar uygulanmalı.
  const [applied, setApplied] = useState<ExamStudent[] | null>(null)
  const fromOpticKey = exam.answerKeys.length > 0
  // Kayıtlı sınavı düzenlerken anahtar hiç değişmediyse "Uygula" beklemeden ilerlenebilir.
  const snapshot = JSON.stringify([maxScore, multi, openPoints, openNos, booklets])
  const initial = useRef(snapshot)
  const canSkip = exam.currentStep > 2 && snapshot === initial.current
  const [ai, setAi] = useState<Record<string, AiState>>({})
  const [aiBusy, setAiBusy] = useState('')
  const [aiError, setAiError] = useState<{ booklet: string; text: string } | null>(null)

  /** Yapay zekâ okur; okuduğu cevaplar ekrana dolar, okuyamadığı soru olduğu gibi kalır. Kayıt yine "Uygula" ile. */
  const readFromPaper = async (b: BookletState) => {
    setAiBusy(b.booklet)
    setAiError(null)
    try {
      const r = await api.post<KeyReading>(`/exams/${exam.id}/answer-key-suggestion?booklet=${encodeURIComponent(b.booklet)}&count=${b.answers.length}`)
      if (r.answers.some((a) => a.length > 1)) setMulti(true)
      update(b.booklet, (s) => ({ ...s, answers: s.answers.map((cur, i) => r.answers[i] || cur) }))
      setAi((all) => ({ ...all, [b.booklet]: { model: r.model, notes: r.notes, filled: r.answers.flatMap((a, i) => (a ? [i] : [])) } }))
    } catch (e) {
      setAiError({ booklet: b.booklet, text: errorMessage(e) })
    } finally {
      setAiBusy('')
    }
  }

  const update = (b: string, f: (s: BookletState) => BookletState) => {
    setApplied(null)
    setBooklets((all) => all.map((s) => (s.booklet === b ? f(s) : s)))
  }
  const setCount = (b: string, n: number) =>
    update(b, (s) => ({
      ...s,
      answers: Array.from({ length: n }, (_, i) => s.answers[i] ?? ''),
      points: dynamic ? distribute(mcMax, n) : Array.from({ length: n }, (_, i) => s.points[i] ?? 0),
    }))
  const setMax = (m: number) => {
    setApplied(null)
    setMaxScore(m)
    if (dynamic) setBooklets((all) => all.map((s) => ({ ...s, points: distribute(m - openSum, s.answers.length) })))
  }
  const setDyn = (d: boolean) => {
    setDynamic(d)
    if (d) setBooklets((all) => all.map((s) => ({ ...s, points: distribute(mcMax, s.answers.length) })))
  }
  /** Klasik soruları değiştirir; dinamik dağıtımda çoktan seçmeli puanlar kalan puana göre yeniden dağıtılır. */
  const setOpen = (points: number[], nos: number[]) => {
    setApplied(null)
    setOpenPoints(points)
    setOpenNos(nos)
    const rest = maxScore - points.reduce((a, x) => a + x, 0)
    if (dynamic) setBooklets((all) => all.map((s) => ({ ...s, points: distribute(rest, s.answers.length) })))
  }

  const toggle = (b: string, q: number, opt: string) => {
    if (ai[b]) setAi((all) => ({ ...all, [b]: { ...all[b], filled: all[b].filled.filter((i) => i !== q) } }))
    update(b, (s) => {
      const answers = [...s.answers]
      const cur = answers[q] ?? ''
      if (opt === CANCELLED) answers[q] = cur === CANCELLED ? '' : CANCELLED
      else if (multi && cur !== CANCELLED) answers[q] = cur.includes(opt) ? cur.replace(opt, '') : [...cur, opt].sort().join('')
      else answers[q] = cur === opt ? '' : opt
      return { ...s, answers }
    })
  }

  const fromOptic = (b: string, line: string) => {
    const row = rows.find((r) => `${r.booklet}:${r.line}` === line)
    if (row) update(b, (s) => ({ ...s, answers: s.answers.map((_, i) => (OPTIONS.includes(row.answers[i]) ? row.answers[i] : '')) }))
  }

  const addBooklet = () => {
    const letter = LETTERS.find((l) => !booklets.some((b) => b.booklet === l))
    if (!letter) return
    const n = booklets[0]?.answers.length ?? 20
    setApplied(null)
    setBooklets([...booklets, { booklet: letter, answers: Array(n).fill(''), points: distribute(mcMax, n) }])
  }

  const apply = async () => {
    setError('')
    if (mixed && openPoints.length === 0) {
      setError('Karma sınavda en az bir klasik soru tanımlayın.')
      return
    }
    const total = (booklets[0]?.answers.length ?? 0) + openPoints.length
    if (mixed && (new Set(openNos).size !== openNos.length || openNos.some((n) => !Number.isInteger(n) || n < 1 || n > total))) {
      setError(`Klasik soru numaraları 1 ile ${total} arasında ve birbirinden farklı olmalıdır.`)
      return
    }
    if (mixed && mcMax <= 0) {
      setError('Klasik soru puanları maksimum puanın tamamını kaplıyor; çoktan seçmeli sorulara puan kalmalı.')
      return
    }
    const wrong = booklets.find((b) => Math.abs(b.points.reduce((a, x) => a + x, 0) + openSum - maxScore) > 0.01)
    if (wrong) {
      setError(
        mixed
          ? `Kitapçık ${wrong.booklet}: çoktan seçmeli + klasik soru puanlarının toplamı maksimum puana (${maxScore}) eşit olmalıdır.`
          : `Kitapçık ${wrong.booklet}: soru puanlarının toplamı maksimum puana (${maxScore}) eşit olmalıdır.`,
      )
      return
    }
    setBusy(true)
    try {
      await api.put<ExamDetail>(`/exams/${exam.id}/answer-key`, {
        maxScore,
        allowMultipleCorrect: multi,
        booklets: booklets.map((b) => ({ booklet: b.booklet, answers: b.answers, points: b.points })),
        reason,
        openPoints: mixed ? openPoints : null,
        openNumbers: mixed ? openNos : null,
      })
      const students = await api.get<ExamStudent[]>(`/exams/${exam.id}/students`)
      setApplied(students.filter((s) => s.inOptic))
    } catch (e) {
      if (!needReason(e)) setError(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  return (
    <>
      <Card>
        <div className="flex flex-wrap items-end gap-6 border-b border-gray-200 pt-2 pb-6">
          <div className="w-40">
            <Input label="Maksimum Puan" type="number" min={1} value={maxScore} onChange={(e) => setMax(Number(e.target.value))} />
          </div>
          <label className="flex items-center gap-2 pb-2 text-sm font-semibold">
            <input type="checkbox" checked={dynamic} onChange={(e) => setDyn(e.target.checked)} className="size-4 accent-brand" /> Puanları Dinamik Dağıt
          </label>
          <label className="flex items-center gap-2 pb-2 text-sm font-semibold">
            <input type="checkbox" checked={multi} onChange={(e) => setMulti(e.target.checked)} className="size-4 accent-brand" /> Birden fazla şıkkı doğru kabul et
          </label>
        </div>
        {fromOpticKey && (
          <div className="mt-4">
            <Alert kind="success">
              Anahtar optikten alındı. Kontrol edip <b>Uygula</b>'ya basın.
            </Alert>
          </div>
        )}

        {mixed && (
          <OpenQuestions
            mcCount={booklets[0]?.answers.length ?? 0}
            nos={openNos}
            points={openPoints}
            onChange={setOpen}
            maxScore={maxScore}
          />
        )}

        <div className="mt-6 space-y-6">
          {booklets.map((b) => {
            const total = Math.round((b.points.reduce((a, x) => a + x, 0) + openSum) * 100) / 100
            const mcNos = mcNumbers(b.answers.length, openNos)
            return (
              <section key={b.booklet} className="rounded-2xl border border-gray-200 p-6">
                <div className="mb-4 flex flex-wrap items-center justify-between gap-3">
                  <h3 className="text-[15px]">Kitapçık {b.booklet}</h3>
                  <div className="flex items-center gap-3">
                    <label className="flex items-center gap-2 text-sm font-semibold">
                      Soru Sayısı
                      <input
                        type="number"
                        min={1}
                        max={200}
                        value={b.answers.length}
                        onChange={(e) => setCount(b.booklet, Math.max(1, Number(e.target.value)))}
                        className="w-20 rounded-lg border border-gray-200 bg-gray-50 px-2 py-1 text-right"
                      />
                    </label>
                    {booklets.length > 1 && (
                      <button onClick={() => { setApplied(null); setBooklets(booklets.filter((x) => x.booklet !== b.booklet)) }} className="text-gray-400 hover:text-red-600" aria-label="Kitapçığı kaldır">
                        <Trash2 className="size-4" />
                      </button>
                    )}
                  </div>
                </div>
                {exam.canEdit && (exam.documents.some((d) => d.booklet === b.booklet) || (booklets.length === 1 && exam.documents.length > 0)) && (
                  <div className="mb-5 rounded-xl border border-violet-200 bg-violet-50/40 p-4">
                    <div className="flex flex-wrap items-center justify-between gap-3">
                      <span className="text-xs text-gray-600">Kağıtta yazılı cevapları okur; kontrol edip Uygula'ya basın.</span>
                      <Button variant="secondary" onClick={() => readFromPaper(b)} loading={aiBusy === b.booklet} disabled={aiBusy !== ''}>
                        <Sparkles className="size-4" /> Soru Kağıdından Oku
                      </Button>
                    </div>
                    {aiError?.booklet === b.booklet && (
                      <div className="mt-3">
                        <Alert kind="error">{aiError.text}</Alert>
                      </div>
                    )}
                    {ai[b.booklet] && (
                      <div className="mt-3">
                        <Alert kind={ai[b.booklet].notes.length ? 'warn' : 'success'}>
                          {ai[b.booklet].model} · {ai[b.booklet].filled.length} soru okundu, kontrol bekliyor
                          {ai[b.booklet].notes.length > 0 && (
                            <ul className="mt-1 list-disc pl-5">
                              {ai[b.booklet].notes.map((n) => <li key={n}>{n}</li>)}
                            </ul>
                          )}
                        </Alert>
                      </div>
                    )}
                  </div>
                )}
                {!fromOpticKey && (
                  <div className="mb-5 rounded-xl border border-brand bg-brand-soft p-4">
                    <label className="block text-sm font-semibold">
                      Optikten seç
                      <select defaultValue="" onChange={(e) => fromOptic(b.booklet, e.target.value)} className="mt-2 w-full rounded-lg border border-brand bg-white px-3 py-2 text-sm font-normal">
                        <option value="">Satır seçin…</option>
                        {rows.filter((r) => r.booklet === b.booklet).map((r) => (
                          <option key={`${r.booklet}:${r.line}`} value={`${r.booklet}:${r.line}`}>
                            {r.line}. satır — {r.studentNo} {r.fullName}
                          </option>
                        ))}
                      </select>
                    </label>
                  </div>
                )}

                <div className="grid gap-3 lg:grid-cols-2">
                  {b.answers.map((cur, i) => (
                    <div
                      key={i}
                      className={`flex flex-wrap items-center justify-between gap-3 rounded-xl border px-4 py-3 ${ai[b.booklet]?.filled.includes(i) ? 'border-violet-400 ring-1 ring-violet-300' : 'border-gray-200'}`}
                    >
                      <span className="w-16 text-sm">
                        Soru {mcNos[i]}
                        {ai[b.booklet]?.filled.includes(i) && <span className="block text-[10px] font-semibold text-violet-600">YZ okudu</span>}
                      </span>
                      <div className="flex gap-1.5">
                        {OPTIONS.map((o) => (
                          <button
                            key={o}
                            onClick={() => toggle(b.booklet, i, o)}
                            className={`size-9 rounded-lg border text-sm font-semibold ${cur.includes(o) ? 'border-brand bg-brand' : 'border-gray-200 bg-gray-100 hover:bg-gray-200'}`}
                          >
                            {o}
                          </button>
                        ))}
                        <button
                          onClick={() => toggle(b.booklet, i, CANCELLED)}
                          title="İptal: herkes doğru sayılır"
                          className={`h-9 rounded-lg border px-2 text-xs font-semibold ${cur === CANCELLED ? 'border-red-300 bg-red-100 text-red-700' : 'border-gray-200 bg-gray-100 hover:bg-gray-200'}`}
                        >
                          İptal
                        </button>
                      </div>
                      <label className="flex items-center gap-2 text-sm font-semibold">
                        Puan
                        <input
                          type="number"
                          step="0.01"
                          value={b.points[i] ?? 0}
                          disabled={dynamic}
                          onChange={(e) => update(b.booklet, (s) => ({ ...s, points: s.points.map((p, j) => (j === i ? Number(e.target.value) : p)) }))}
                          className="w-20 rounded-lg border border-gray-200 bg-gray-50 px-2 py-1 text-right disabled:border-transparent disabled:bg-transparent"
                        />
                      </label>
                    </div>
                  ))}
                </div>
                <div className="mt-3 text-right text-sm text-gray-600">
                  {mixed && <span className="mr-2">Çoktan seçmeli + klasik ({fmt(openSum, 2)}) ·</span>}
                  Toplam puan: <b className={Math.abs(total - maxScore) > 0.01 ? 'text-red-600' : 'text-green-700'}>{total}</b> / {maxScore}
                </div>
              </section>
            )
          })}
        </div>
        {booklets.length < LETTERS.length && (
          <Button variant="secondary" className="mt-4" onClick={addBooklet}>
            <Plus className="size-4" /> Kitapçık Ekle
          </Button>
        )}
        {error && (
          <div className="mt-4">
            <Alert kind="error">{error}</Alert>
          </div>
        )}
      </Card>
      {applied && <Results students={applied} booklets={booklets} openNos={openNos} />}
      <div className="mt-6 flex justify-between">
        <Button variant="secondary" onClick={back}>
          <ChevronLeft className="size-4" /> Geri
        </Button>
        <div className="flex gap-3">
          <Button variant={applied ? 'secondary' : 'primary'} onClick={apply} loading={busy}>
            <Check className="size-4" /> Uygula
          </Button>
          <Button onClick={next} disabled={!applied && !canSkip}>
            İleri <ChevronRight className="size-4" />
          </Button>
        </div>
      </div>
    </>
  )
}

/** Çoktan seçmeli soruların gerçek numaraları: klasik sorulara ayrılan numaralar atlanır. */
function mcNumbers(count: number, openNos: number[]): number[] {
  const taken = new Set(openNos)
  const nos: number[] = []
  for (let no = 1; nos.length < count; no++) if (!taken.has(no)) nos.push(no)
  return nos
}

/** Karma sınavın klasik soruları: sayısı, numaraları (çoktan seçmelilerin arasında da olabilir) ve puanları; puan girişi sonraki adımda. */
function OpenQuestions({ mcCount, nos, points, onChange, maxScore }: { mcCount: number; nos: number[]; points: number[]; onChange: (p: number[], nos: number[]) => void; maxScore: number }) {
  const sum = Math.round(points.reduce((a, x) => a + x, 0) * 100) / 100
  // Yeni klasik sorular sona eklenir; numarası değiştirilebilir.
  const setCount = (n: number) => onChange(Array.from({ length: n }, (_, i) => points[i] ?? 10), Array.from({ length: n }, (_, i) => nos[i] ?? mcCount + i + 1))
  return (
    <section className="mt-6 rounded-2xl border border-indigo-200 bg-indigo-50/40 p-6">
      <div className="mb-3 flex flex-wrap items-center justify-between gap-3">
        <div>
          <h3 className="text-[15px]">Klasik Sorular</h3>
          <p className="mt-1 text-xs text-gray-600">Hangi numaralı sorular klasik ise onları seçin (1–{mcCount + points.length}); tüm kitapçıklarda aynıdır. Kalan numaralar çoktan seçmelidir.</p>
        </div>
        <label className="flex items-center gap-2 text-sm font-semibold">
          Klasik Soru Sayısı
          <input
            type="number"
            min={0}
            max={50}
            value={points.length}
            onChange={(e) => setCount(Math.max(0, Math.min(50, Number(e.target.value))))}
            className="w-20 rounded-lg border border-gray-200 bg-white px-2 py-1 text-right"
          />
        </label>
      </div>
      {points.length > 0 && (
        <div className="flex flex-wrap gap-3">
          {points.map((p, i) => (
            <div key={i} className="flex items-center gap-2 rounded-xl border border-gray-200 bg-white px-3 py-2 text-sm">
              Soru
              <input
                type="number"
                min={1}
                max={mcCount + points.length}
                value={nos[i] ?? ''}
                onChange={(e) => onChange(points, nos.map((x, j) => (j === i ? Number(e.target.value) : x)))}
                className="w-16 rounded-lg border border-gray-200 bg-gray-50 px-2 py-1 text-right"
                aria-label={`${i + 1}. klasik sorunun numarası`}
              />
              Puan
              <input
                type="number"
                step="0.01"
                min={0}
                value={p}
                onChange={(e) => onChange(points.map((x, j) => (j === i ? Number(e.target.value) : x)), nos)}
                className="w-20 rounded-lg border border-gray-200 bg-gray-50 px-2 py-1 text-right"
                aria-label={`${i + 1}. klasik sorunun puanı`}
              />
            </div>
          ))}
        </div>
      )}
      <p className="mt-3 text-right text-sm text-gray-600">
        Klasik toplam: <b>{sum}</b> · Çoktan seçmeli kısma kalan: <b>{Math.round((maxScore - sum) * 100) / 100}</b>
      </p>
    </section>
  )
}

/** Anahtar uygulandıktan sonra her öğrencinin kendi kitapçığına göre doğru/yanlış tablosu. */
function Results({ students, booklets, openNos }: { students: ExamStudent[]; booklets: BookletState[]; openNos: number[] }) {
  const max = Math.max(...booklets.map((b) => b.answers.length))
  const nos = mcNumbers(max, openNos) // i. çoktan seçmeli sütunun gerçek soru numarası
  const countOf = (s: ExamStudent) => (booklets.find((b) => b.booklet === s.booklet) ?? booklets[0]).answers.length
  return (
    <div className="mt-6">
      <Card title={`Uygulama Sonucu — ${students.length} öğrenci`}>
        <div className="mb-3 flex flex-wrap gap-4 text-xs text-gray-600">
          <span className="flex items-center gap-1.5"><span className="size-3 rounded bg-emerald-200" /> Doğru</span>
          <span className="flex items-center gap-1.5"><span className="size-3 rounded bg-red-200" /> Yanlış / geçersiz</span>
          <span className="flex items-center gap-1.5"><span className="size-3 rounded bg-gray-200" /> Boş</span>
          <span>Sütunlar her öğrencinin kendi kitapçığındaki soru numaralarıdır.</span>
        </div>
        <div className="max-h-[50vh] overflow-auto rounded-xl border border-gray-100">
          <table className="text-xs">
            <thead className="sticky top-0 z-10 bg-brand-soft">
              <tr>
                <th className="sticky left-0 bg-brand-soft px-3 py-2 text-left">Öğrenci</th>
                <th className="px-2 py-2">Kit.</th>
                <th className="px-2 py-2">D/Y/B</th>
                <th className="px-2 py-2">Puan</th>
                {Array.from({ length: max }, (_, i) => <th key={i} className="w-7 px-0.5 py-2 text-center">{nos[i]}</th>)}
              </tr>
            </thead>
            <tbody>
              {[...students].sort((a, b) => a.booklet.localeCompare(b.booklet) || a.studentNo.localeCompare(b.studentNo)).map((s) => {
                const n = countOf(s)
                const blank = Array.from({ length: n }, (_, i) => s.rawAnswers[i] ?? ' ').filter((c) => c === ' ').length
                const d = Array.from({ length: n }, (_, i) => (s.questionScores[nos[i]] ?? 0) > 0).filter(Boolean).length // yalnız optik soruları
                return (
                  <tr key={s.id} className="border-t border-gray-100">
                    <td className="sticky left-0 bg-white px-3 py-1.5 whitespace-nowrap">
                      <span className="font-mono">{s.studentNo}</span> <span className="font-semibold">{s.fullName}</span>
                    </td>
                    <td className="px-2 py-1.5 text-center font-semibold">{s.booklet || '-'}</td>
                    <td className="px-2 py-1.5 text-center whitespace-nowrap">
                      <span className="text-emerald-700">{d}</span>/<span className="text-red-600">{n - d - blank}</span>/<span className="text-gray-500">{blank}</span>
                    </td>
                    <td className="px-2 py-1.5 text-center font-semibold">{fmt(s.rawScore, 2)}</td>
                    {Array.from({ length: max }, (_, i) => {
                      if (i >= n) return <td key={i} />
                      const a = s.rawAnswers[i] ?? ' '
                      const ok = (s.questionScores[nos[i]] ?? 0) > 0
                      const tone = ok ? 'bg-emerald-100 text-emerald-800' : a === ' ' ? 'bg-gray-100 text-gray-400' : 'bg-red-100 text-red-700'
                      return (
                        <td key={i} className="p-0.5">
                          <span className={`block rounded text-center font-mono leading-6 ${tone}`}>{a === ' ' ? '·' : a}</span>
                        </td>
                      )
                    })}
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      </Card>
    </div>
  )
}
