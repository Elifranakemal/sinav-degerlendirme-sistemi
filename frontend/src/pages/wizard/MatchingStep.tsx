import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { CheckCircle2, ChevronLeft, ChevronRight, Info, Link2, PartyPopper, PencilLine, Search, Users } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { api, type MatchRow } from '../../api'
import { StudentInfoModal } from '../../components/StudentInfoModal'
import { Alert, Button, Card, Modal, Spinner, errorMessage } from '../../components/ui'
import type { StepProps } from './ExamWizard'

const FAILED = '__kaldi'
const ANSWERS = '__cevap'
const choiceOf = (r: MatchRow) =>
  r.markedFailed ? FAILED : r.manual ? ANSWERS : ''

export default function MatchingStep({ exam, next, back, reason }: StepProps) {
  const qc = useQueryClient()
  const key = ['matching', exam.id]
  const rows = useQuery({ queryKey: key, queryFn: () => api.get<MatchRow[]>(`/exams/${exam.id}/matching`) })
  const [legend, setLegend] = useState(false)
  const [picks, setPicks] = useState<Record<number, string>>({})
  // Optik satırı başına: listedeki öğrenciyi numara ya da adla ara.
  const [rowSearch, setRowSearch] = useState<Record<number, string>>({})
  // Numara ya da adla arama: sınava girmeyenler listesini ve eşleştirme seçeneklerini süzer.
  const [search, setSearch] = useState('')
  const [editInfo, setEditInfo] = useState<MatchRow | null>(null)

  const fix = useMutation({
    mutationFn: (v: { opticStudentId: number; listStudentId: number }) => api.post<MatchRow[]>(`/exams/${exam.id}/matching/fix`, v),
    onSuccess: (data) => qc.setQueryData(key, data),
  })
  // Bütün öneriler tek tıkla; sırayla, çünkü her eşleştirme listeyi değiştirir.
  const fixAll = useMutation({
    mutationFn: async (list: MatchRow[]) => {
      for (const r of list) qc.setQueryData(key, await api.post<MatchRow[]>(`/exams/${exam.id}/matching/fix`, { opticStudentId: r.studentId, listStudentId: r.suggestedStudentId }))
    },
  })
  const manual = useMutation({
    mutationFn: (v: { studentId: number; booklet?: string; answers: string | null; markedFailed: boolean }) =>
      api.put<MatchRow[]>(`/exams/${exam.id}/students/${v.studentId}/manual`, { ...v, reason }),
    onSuccess: (data) => {
      qc.setQueryData(key, data)
      qc.invalidateQueries({ queryKey: ['students', exam.id] })
      setEntering(null)
    },
  })
  const [entering, setEntering] = useState<MatchRow | null>(null)
  const choose = (r: MatchRow, v: string) => {
    if (v === ANSWERS) setEntering(r)
    else if (v === FAILED) manual.mutate({ studentId: r.studentId, answers: null, markedFailed: true })
    else manual.mutate({ studentId: r.studentId, answers: null, markedFailed: false })
  }
  const confirm = useMutation({
    mutationFn: () => api.post(`/exams/${exam.id}/matching/confirm`),
    onSuccess: next,
  })

  if (!rows.data) return <Spinner />
  const opticOnly = rows.data.filter((r) => r.status === 'OnlyInOptic')
  const listOnly = rows.data.filter((r) => r.status === 'OnlyInList')
  const matched = rows.data.filter((r) => r.status === 'Matched')
  // Optikte çıkmayanlar ve sonradan elle girilenler: hoca burada düzeltir.
  const needle = search.trim().toLocaleLowerCase('tr-TR')
  const hit = (r: MatchRow) => !needle || r.studentNo.includes(needle) || r.fullName.toLocaleLowerCase('tr-TR').includes(needle)
  // Vizeye girip girmeyenler en üstte.
  const absentRows = rows.data.filter((r) => (r.status === 'OnlyInList' || r.manual) && hit(r)).sort((a, b) => Number(b.priorAttended) - Number(a.priorAttended))
  const suspicious = rows.data.filter((r) => r.warning)
  const unexplained = rows.data.filter((r) => r.priorAttended).length
  const mc = exam.format !== 'OpenEnded' // karmada da çoktan seçmeli kısmın işaretlemeleri girilir
  const perfect = opticOnly.length === 0 && listOnly.length === 0

  return (
    <>
      <Card
        title="Veri Eşleştirme"
        actions={
          <button onClick={() => setLegend(!legend)} className="flex items-center gap-1 text-sm">
            <Info className="size-4" /> Renk Kodları
          </button>
        }
      >
        {legend && (
          <div className="mb-4 flex flex-wrap gap-4 rounded-xl bg-gray-50 p-3 text-xs">
            <span className="flex items-center gap-2"><span className="size-3 rounded-full bg-green-500" /> Optik ve listede eşleşti</span>
            <span className="flex items-center gap-2"><span className="size-3 rounded-full bg-red-500" /> Optikte var, listede yok (numara hatalı kodlanmış olabilir)</span>
            <span className="flex items-center gap-2"><span className="size-3 rounded-full bg-gray-400" /> Listede var, optikte yok (sınava girmemiş)</span>
          </div>
        )}

        {opticOnly.length === 0 ? (
          <div className="flex flex-col items-center py-8 text-center">
            <div className="relative">
              <span className="flex size-24 items-center justify-center rounded-full bg-emerald-400 shadow-lg shadow-emerald-200">
                <CheckCircle2 className="size-12 text-white" />
              </span>
              <span className="absolute -top-2 -right-2 flex size-8 items-center justify-center rounded-full bg-brand"><PartyPopper className="size-4" /></span>
              <span className="absolute -bottom-1 -left-3 flex size-7 items-center justify-center rounded-full bg-blue-200"><Users className="size-4" /></span>
            </div>
            <p className="mt-6 text-gray-500">{perfect ? 'Herkes eşleşti.' : `Optikteki herkes eşleşti · ${listOnly.length} öğrenci girmedi`}</p>
            <span className="mt-3 rounded-full border border-emerald-300 bg-emerald-50 px-4 py-1.5 text-sm font-semibold text-emerald-700">✓ Tamamlandı</span>
          </div>
        ) : (
          <div className="space-y-4">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <span className="text-sm font-semibold">{opticOnly.length} optik kaydı listede yok</span>
              {opticOnly.some((r) => r.suggestedStudentId) && (
                <Button loading={fixAll.isPending} onClick={() => fixAll.mutate(opticOnly.filter((r) => r.suggestedStudentId))}>
                  <Link2 className="size-4" /> Önerileri Onayla ({opticOnly.filter((r) => r.suggestedStudentId).length})
                </Button>
              )}
            </div>
            <div className="overflow-x-auto">
              <table className="w-full text-sm">
                <thead className="bg-brand-soft text-left">
                  <tr>
                    <th className="px-4 py-3">Optik Satırı</th>
                    <th className="px-4 py-3">Optikteki No</th>
                    <th className="px-4 py-3">Optikteki Ad</th>
                    <th className="px-4 py-3">Listedeki Öğrenci</th>
                    <th className="px-4 py-3" />
                  </tr>
                </thead>
                <tbody>
                  {opticOnly.map((r) => {
                    const rs = (rowSearch[r.studentId] ?? '').trim().toLocaleLowerCase('tr-TR')
                    const rowHit = (l: MatchRow) => !rs || l.studentNo.includes(rs) || l.fullName.toLocaleLowerCase('tr-TR').includes(rs)
                    const found = listOnly.filter((l) => hit(l) && rowHit(l))
                    // Aramada tek öğrenci kalırsa o seçilir.
                    const pick = picks[r.studentId] ?? (rs && found.length === 1 ? String(found[0].studentId) : r.suggestedStudentId ? String(r.suggestedStudentId) : '')
                    return (
                    <tr key={r.studentId} className="border-t border-gray-100">
                      <td className="px-4 py-3">{r.opticLine}</td>
                      <td className="px-4 py-3 font-mono text-red-600">{r.studentNo}</td>
                      <td className="px-4 py-3">{r.fullName}</td>
                      <td className="px-4 py-3">
                        <input
                          value={rowSearch[r.studentId] ?? ''}
                          onChange={(e) => {
                            setRowSearch({ ...rowSearch, [r.studentId]: e.target.value })
                            setPicks(({ [r.studentId]: _drop, ...rest }) => rest) // yeni aramada eski seçim bırakılır
                          }}
                          placeholder="Numara ya da ad ile ara…"
                          aria-label={`${r.studentNo} için listede ara`}
                          className="mb-1 w-full rounded-lg border border-gray-200 bg-white px-2 py-1.5 text-sm"
                        />
                        <select
                          value={pick}
                          onChange={(e) => setPicks({ ...picks, [r.studentId]: e.target.value })}
                          className="w-full rounded-lg border border-gray-200 bg-gray-50 px-2 py-1.5"
                        >
                          <option value="">Öğrenci seçin…</option>
                          {listOnly.filter((l) => (hit(l) && rowHit(l)) || String(l.studentId) === pick).map((l) => (
                            <option key={l.studentId} value={l.studentId}>
                              {l.studentNo} — {l.fullName}
                            </option>
                          ))}
                        </select>
                        {r.suggestionReason && pick === String(r.suggestedStudentId) && (
                          <span className="mt-1 block text-xs text-amber-500">Öneri: {r.suggestionReason}</span>
                        )}
                      </td>
                      <td className="px-4 py-3 text-right">
                        <button onClick={() => setEditInfo(r)} className="mr-2 text-gray-500 hover:text-gray-900" aria-label={`${r.studentNo} bilgisini düzelt`} title="Numara, ad, optik harfini düzelt">
                          <PencilLine className="inline size-4" />
                        </button>
                        <Button
                          variant="secondary"
                          disabled={!pick}
                          loading={fix.isPending && fix.variables?.opticStudentId === r.studentId}
                          onClick={() => fix.mutate({ opticStudentId: r.studentId, listStudentId: Number(pick) })}
                        >
                          <Link2 className="size-4" /> Eşleştir
                        </Button>
                      </td>
                    </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>
            {fix.isError && <Alert kind="error">{errorMessage(fix.error)}</Alert>}
            {fixAll.isError && <Alert kind="error">{errorMessage(fixAll.error)}</Alert>}
          </div>
        )}

        {(opticOnly.length > 0 || listOnly.length > 0) && (
          <label className="relative mt-6 block">
            <Search className="pointer-events-none absolute top-2.5 left-3 size-4 text-gray-400" />
            <input
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Sınava girmeyenlerde numara ya da adla ara…"
              aria-label="Öğrenci ara"
              className="w-full rounded-lg border border-gray-200 bg-gray-50 py-2 pr-3 pl-9 text-sm outline-none focus:border-brand focus:ring-2 focus:ring-brand/30"
            />
          </label>
        )}
        <div className="mt-4 grid gap-3 text-center text-sm sm:grid-cols-3">
          <Count tone="bg-green-50 text-green-700" label="Eşleşen" value={matched.length} />
          <Count tone="bg-red-50 text-red-700" label="Listede bulunamayan" value={opticOnly.length} />
          <Count tone="bg-gray-100 text-gray-600" label="Sınava girmeyen" value={listOnly.length} />
        </div>
        {suspicious.length > 0 && (
          <div className="mt-6">
            <Alert kind="warn">
              <b>{suspicious.length} eşleşme şüpheli:</b> optikteki ad listedeki adla uyuşmuyor. Yanlış öğrenciye bağlanmış olabilir.
              <ul className="mt-2 space-y-1">
                {suspicious.map((r) => (
                  <li key={r.studentId} className="flex items-center gap-2">
                    <span className="font-mono">{r.studentNo}</span> {r.fullName} — {r.warning}
                    <button onClick={() => setEditInfo(r)} className="text-gray-600 hover:text-gray-900" aria-label={`${r.studentNo} bilgisini düzelt`}><PencilLine className="size-4" /></button>
                  </li>
                ))}
              </ul>
            </Alert>
          </div>
        )}
        {unexplained > 0 && (
          <div className="mt-6">
            <Alert kind="warn">
              <b>{unexplained} öğrenci vizeye girdi ama bu sınava girmedi.</b> Gerekirse aşağıda Kaldı ya da Cevapları gir… seçebilirsiniz.
            </Alert>
          </div>
        )}
        {absentRows.length > 0 && (
          <div className="mt-6">
            <h3 className="mb-1 text-[15px] font-semibold">Sınava Girmeyenler</h3>
            <p className="mb-3 text-xs text-gray-500">"Kaldı" seçilirse puan 0, dönem notu FF olur.</p>
            <div className="max-h-[360px] overflow-auto rounded-xl border border-gray-100">
              <table className="w-full text-sm">
                <thead className="sticky top-0 bg-gray-50 text-left">
                  <tr>
                    <th className="px-4 py-2">Öğrenci No</th>
                    <th className="px-4 py-2">Ad Soyad</th>
                    <th className="px-4 py-2">Durum</th>
                    <th className="px-4 py-2" />
                  </tr>
                </thead>
                <tbody>
                  {absentRows.map((r) => (
                    <tr key={r.studentId} className="border-t border-gray-100">
                      <td className="px-4 py-2 font-mono">{r.studentNo}</td>
                      <td className="px-4 py-2">{r.fullName}</td>
                      <td className="px-4 py-2">
                        {r.priorAttended && <span className="mr-2 rounded-full bg-amber-100 px-2 py-0.5 text-xs font-semibold text-amber-700">Vizeye girdi</span>}
                        {r.markedFailed ? (
                          <span className="rounded-full bg-red-100 px-2 py-0.5 text-xs text-red-700">Kaldı</span>
                        ) : r.manual ? (
                          <span className="rounded-full bg-blue-100 px-2 py-0.5 text-xs text-blue-700">Elle girildi · Kitapçık {r.booklet}</span>
                        ) : (
                          <span className="rounded-full bg-gray-100 px-2 py-0.5 text-xs text-gray-600">
                            Girmedi
                          </span>
                        )}
                      </td>
                      <td className="px-4 py-2">
                        <div className="flex flex-wrap items-center justify-end gap-2">
                          <select
                            aria-label={`${r.studentNo} sınav durumu`}
                            value={choiceOf(r)}
                            disabled={manual.isPending}
                            onChange={(e) => choose(r, e.target.value)}
                            className="rounded-lg border border-gray-200 bg-white px-2 py-1.5 text-sm"
                          >
                            <option value="">Girmedi</option>
                            <option value={FAILED}>Kaldı</option>
                            {mc && <option value={ANSWERS}>Cevapları gir…</option>}
                          </select>
                          {r.status === 'OnlyInList' && opticOnly.length > 0 && (
                            <select
                              aria-label={`${r.studentNo} için optik kaydı seç`}
                              value=""
                              disabled={fix.isPending}
                              onChange={(e) => e.target.value && fix.mutate({ opticStudentId: Number(e.target.value), listStudentId: r.studentId })}
                              className="max-w-52 rounded-lg border border-amber-200 bg-amber-50 px-2 py-1.5 text-sm"
                            >
                              <option value="">Optik kaydıyla eşleştir…</option>
                              {opticOnly.map((o) => <option key={o.studentId} value={o.studentId}>{o.studentNo} — {o.fullName || `satır ${o.opticLine}`}</option>)}
                            </select>
                          )}
                          <button onClick={() => setEditInfo(r)} className="text-gray-500 hover:text-gray-900" aria-label={`${r.studentNo} bilgisini düzelt`} title="Numara, ad, optik harfini düzelt">
                            <PencilLine className="size-4" />
                          </button>
                          {r.manual && mc && (
                            <Button variant="secondary" className="px-3 py-1" onClick={() => setEntering(r)}>
                              <PencilLine className="size-4" /> Düzenle
                            </Button>
                          )}
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {manual.isError && !entering && (
              <div className="mt-3">
                <Alert kind="error">{errorMessage(manual.error)}</Alert>
              </div>
            )}
          </div>
        )}
      </Card>
      <div className="mt-6 flex justify-between">
        <Button variant="secondary" onClick={back}>
          <ChevronLeft className="size-4" /> Geri
        </Button>
        <Button onClick={() => confirm.mutate()} loading={confirm.isPending}>
          {opticOnly.length > 0 ? 'Eşleşmeyenlerle Devam Et' : 'İleri'} <ChevronRight className="size-4" />
        </Button>
      </div>
      {confirm.isError && <div className="mt-3"><Alert kind="error">{errorMessage(confirm.error)}</Alert></div>}
      {editInfo && (
        <StudentInfoModal
          examId={exam.id}
          student={{ id: editInfo.studentId, studentNo: editInfo.studentNo, fullName: editInfo.fullName, booklet: editInfo.booklet, inOptic: editInfo.status !== 'OnlyInList' || editInfo.manual }}
          booklets={exam.answerKeys.map((k) => k.booklet)}
          reason={reason}
          onClose={() => setEditInfo(null)}
        />
      )}
      {entering && (
        <AnswersModal
          row={entering}
          booklets={exam.answerKeys.map((k) => ({ booklet: k.booklet, count: k.answers.length }))}
          busy={manual.isPending}
          error={manual.isError ? errorMessage(manual.error) : ''}
          onClose={() => setEntering(null)}
          onSave={(booklet, answers) => manual.mutate({ studentId: entering.studentId, booklet, answers, markedFailed: false })}
        />
      )}
    </>
  )
}

/**
 * Optikte çıkmayan öğrencinin kitapçığı ve işaretlemeleri, klavyeyle: seçili soruda A-E işaretler ve sonraki soruya geçer,
 * boşluk soruyu boş bırakıp geçer, başka tuşlar yok sayılır (soru seçili kalır). ← → ile sorular arasında gezilir.
 */
export function AnswersModal({
  row,
  booklets,
  busy,
  error,
  onClose,
  onSave,
}: {
  row: MatchRow
  booklets: { booklet: string; count: number }[]
  busy: boolean
  error: string
  onClose: () => void
  onSave: (booklet: string, answers: string) => void
}) {
  const [booklet, setBooklet] = useState(booklets.some((b) => b.booklet === row.booklet) ? row.booklet : booklets[0]?.booklet ?? 'A')
  const count = booklets.find((b) => b.booklet === booklet)?.count ?? 0
  const [answers, setAnswers] = useState<string[]>(() => Array(count).fill(''))
  const [active, setActive] = useState(0)
  const boxes = useRef<(HTMLButtonElement | null)[]>([])
  const saveButton = useRef<HTMLDivElement>(null)
  // done: son soru da işaretlendi, odak kaydet düğmesinde (Enter ile kaydedilir).
  const [done, setDone] = useState(false)
  useEffect(() => {
    if (done) saveButton.current?.querySelector('button')?.focus()
    else boxes.current[active]?.focus()
  }, [active, done, booklet])

  const mark = (v: string) => {
    setAnswers((a) => a.map((x, k) => (k === active ? v : x)))
    if (active < count - 1) setActive(active + 1)
    else setDone(true)
  }
  const onKey = (e: React.KeyboardEvent) => {
    const k = e.key.toLocaleUpperCase('tr-TR')
    if (['A', 'B', 'C', 'D', 'E'].includes(k) && !e.ctrlKey && !e.metaKey && !e.altKey) {
      e.preventDefault()
      mark(k)
    } else if (e.key === ' ') {
      e.preventDefault()
      mark('')
    } else if (e.key === 'ArrowRight' && active < count - 1) {
      e.preventDefault()
      setActive(active + 1)
    } else if (e.key === 'ArrowLeft' && active > 0) {
      e.preventDefault()
      setActive(active - 1)
    } else if (e.key.length === 1) e.preventDefault() // başka harf: soru seçili kalır
  }
  return (
    <Modal title={`${row.studentNo} ${row.fullName}`} subtitle="Bir soruya tıklayın ve klavyeden şıkkı (A-E) yazın; otomatik sonraki soruya geçer. Boşluk tuşu soruyu boş bırakıp geçer." onClose={onClose} wide>
      <div className="space-y-4">
        <label className="block text-sm">
          <span className="mb-1 block font-semibold">Kitapçık</span>
          <select
            value={booklet}
            onChange={(e) => {
              setBooklet(e.target.value)
              setAnswers(Array(booklets.find((b) => b.booklet === e.target.value)?.count ?? 0).fill(''))
              setActive(0)
              setDone(false)
            }}
            className="rounded-lg border border-gray-200 bg-white px-3 py-2"
          >
            {booklets.map((b) => (
              <option key={b.booklet} value={b.booklet}>{b.booklet} ({b.count} soru)</option>
            ))}
          </select>
        </label>
        <div className="grid grid-cols-2 gap-2 sm:grid-cols-5" onKeyDown={onKey}>
          {answers.map((a, i) => {
            const on = i === active && !done
            return (
              <div key={i} className="flex items-center gap-2 text-sm">
                <span className={`w-8 text-right ${on ? 'font-semibold text-gray-900' : 'text-gray-500'}`}>{i + 1}.</span>
                <button
                  type="button"
                  ref={(el) => {
                    boxes.current[i] = el
                  }}
                  aria-label={`Soru ${i + 1}: ${a || 'boş'}`}
                  aria-current={on}
                  onClick={() => {
                    setDone(false)
                    setActive(i)
                  }}
                  className={`h-9 w-16 rounded-lg border text-center font-mono font-semibold outline-none ${
                    on ? 'border-gray-900 bg-brand ring-2 ring-gray-900/20' : a ? 'border-gray-300 bg-white' : 'border-gray-200 bg-gray-50 text-gray-400'
                  }`}
                >
                  {a || '–'}
                </button>
              </div>
            )
          })}
        </div>
        <p className="text-xs text-gray-500">
          {done ? 'Son soru da girildi; kontrol edip Enter ile kaydedin ya da düzeltmek için bir soruya tıklayın.' : `Soru ${active + 1} seçili · A-E: işaretle · Boşluk: boş bırak · ← →: soru değiştir`}
        </p>
        {error && <Alert kind="error">{error}</Alert>}
        <div ref={saveButton}>
          <Button className="w-full" loading={busy} onClick={() => onSave(booklet, answers.map((a) => a || ' ').join(''))}>
            Kaydet ve Puanla
          </Button>
        </div>
      </div>
    </Modal>
  )
}

function Count({ label, value, tone }: { label: string; value: number; tone: string }) {
  return (
    <div className={`rounded-xl px-4 py-3 ${tone}`}>
      <div className="text-2xl font-semibold">{value}</div>
      <div>{label}</div>
    </div>
  )
}
