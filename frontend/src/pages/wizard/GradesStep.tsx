import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowDown, ArrowUp, ArrowUpDown, ChevronLeft, ChevronRight, FileSpreadsheet, PencilLine, Plus, Search, Trash2 } from 'lucide-react'
import { useMemo, useRef, useState } from 'react'
import { api, projectKindLabel, type ExamComponent, type ExamStudent, type ProjectKind } from '../../api'
import { StudentInfoModal } from '../../components/StudentInfoModal'
import { Alert, Button, Card, Input, Modal, Spinner, errorMessage, fmt } from '../../components/ui'
import type { StepProps } from './ExamWizard'

/** Sabit sütunlar ya da ek not sütunu: `c<id>`. */
type SortKey = 'studentNo' | 'fullName' | 'rawScore' | 'finalScore' | `c${number}`
const isScoreKey = (k: SortKey) => k !== 'studentNo' && k !== 'fullName'

/** Puanın (100'e çevrilmiş) harf karşılığı; ölçek alt sınıra göre azalan sıralı gelir. */
const letterFor = (score100: number, scale: { letter: string; min: number }[]) =>
  scale.find((b) => score100 >= b.min)?.letter ?? scale.at(-1)?.letter ?? ''

type Exam = StepProps['exam']
const isAttended = (s: ExamStudent) => s.inOptic || Object.keys(s.questionScores).length > 0 || s.adjustedScore !== null || s.markedFailed

/** Sunucudaki ExamStudent.FinalScore'un aynısı; bonus ya da bir ek not değişirse sonucun ne olacağını önceden gösterir. */
function projectedFinal(s: ExamStudent, exam: Exam, over: { bonus?: number; adjusted?: number | null; comps?: Record<number, number> } = {}) {
  if (s.markedFailed) return 0
  const adjusted = over.adjusted !== undefined ? over.adjusted : s.adjustedScore
  const examScore = Math.min(exam.maxScore, adjusted ?? s.rawScore + (over.bonus ?? s.bonus))
  const parts = exam.components.filter((c) => c.weight > 0)
  if (parts.length === 0) return examScore
  const extra = parts.reduce((t, c) => t + ((over.comps?.[c.id] ?? s.componentScores[c.id] ?? 0) * exam.maxScore / 100 * c.weight) / 100, 0)
  return Math.round((examScore * (100 - parts.reduce((t, c) => t + c.weight, 0)) / 100 + extra) * 100) / 100
}

function letterOf(s: ExamStudent, final: number, exam: Exam) {
  const scale = exam.letterScale ?? []
  if (scale.length === 0 || !isAttended(s)) return '-'
  return s.markedFailed ? scale.at(-1)!.letter : letterFor(exam.maxScore > 0 ? (final / exam.maxScore) * 100 : 0, scale)
}

/** "BA → CB" gibi harf değişimi; değişen satır vurgulanır. */
function LetterChange({ before, after }: { before: string; after: string }) {
  if (before === after) return <span className="text-gray-500">{before}</span>
  return (
    <span className="font-bold text-emerald-700">
      {before} → {after}
    </span>
  )
}

export default function GradesStep({ exam, next, back, reason, needReason }: StepProps) {
  const qc = useQueryClient()
  const key = ['students', exam.id]
  const students = useQuery({ queryKey: key, queryFn: () => api.get<ExamStudent[]>(`/exams/${exam.id}/students`) })
  const scale = exam.letterScale ?? []
  const [search, setSearch] = useState('')
  const [onlyAbsent, setOnlyAbsent] = useState(false)
  const [editStudent, setEditStudent] = useState<ExamStudent | null>(null)
  const [sort, setSort] = useState<{ key: SortKey; asc: boolean }>({ key: 'studentNo', asc: true })
  const [selected, setSelected] = useState<Set<number>>(new Set())
  const [edits, setEdits] = useState<Record<number, string>>({})
  const [bonusOpen, setBonusOpen] = useState(false)
  const [fillFor, setFillFor] = useState<ExamComponent | null>(null)
  /** Ek not hücrelerinde elle yapılan değişiklikler: `${öğrenciId}-${ekNotId}` → yazılan değer. */
  const [compEdits, setCompEdits] = useState<Record<string, string>>({})
  /** Excel/toplu not/bonus öncesindeki sonuçlar; Harf sütunu "önce → sonra" bunlara göre gösterir. */
  const [baseline, setBaseline] = useState<Record<number, number> | null>(null)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<{ kind: 'success' | 'error' | 'warn'; text: string } | null>(null)
  const components = exam.components
  const totalWeight = components.reduce((t, c) => t + c.weight, 0)

  const attended = isAttended
  const value = (s: ExamStudent, k: SortKey): string | number | null =>
    k.startsWith('c') ? s.componentScores[Number(k.slice(1))] ?? null : s[k as 'studentNo' | 'fullName' | 'rawScore' | 'finalScore']

  const rows = useMemo(() => {
    const q = search.toLocaleLowerCase('tr-TR')
    const list = (students.data ?? []).filter((s) => (s.studentNo.includes(q) || s.fullName.toLocaleLowerCase('tr-TR').includes(q)) && (!onlyAbsent || !attended(s)))
    return [...list].sort((a, b) => {
      const va = value(a, sort.key)
      const vb = value(b, sort.key)
      // Notu olmayanlar (girmeyen, ek notu yok) her iki yönde de en altta.
      if (va === null || vb === null) return va === vb ? 0 : va === null ? 1 : -1
      const c = typeof va === 'number' ? va - (vb as number) : String(va).localeCompare(String(vb), 'tr')
      return sort.asc ? c : -c
    })
  }, [students.data, search, sort, onlyAbsent])

  if (!students.data) return <Spinner />

  const num = (v: string) => Number(v.replace(',', '.'))
  const okNum = (v: string | undefined) => v !== undefined && v.trim() !== '' && !Number.isNaN(num(v))
  /** Kaydedilmemiş hücre değişiklikleriyle birlikte sonuç (anlık önizleme). */
  const projected = (s: ExamStudent) => {
    const comps: Record<number, number> = {}
    for (const c of components) if (okNum(compEdits[`${s.id}-${c.id}`])) comps[c.id] = num(compEdits[`${s.id}-${c.id}`])
    const a = edits[s.id]
    return projectedFinal(s, exam, { comps, adjusted: a === undefined ? undefined : okNum(a) ? num(a) : null })
  }
  /** Toplu değişiklik öncesi sonuçları bir kez saklar (karşılaştırma sıfırlanana kadar). */
  const snapshot = () => setBaseline((b) => b ?? Object.fromEntries(students.data!.map((s) => [s.id, s.finalScore])))
  const dropCompEdits = (componentId: number) =>
    setCompEdits((p) => Object.fromEntries(Object.entries(p).filter(([k]) => !k.endsWith(`-${componentId}`))))

  // Puan sütunlarında ilk tıklama en yüksekten başlar.
  const toggleSort = (k: SortKey) => setSort((s) => ({ key: k, asc: s.key === k ? !s.asc : !isScoreKey(k) }))
  const allSelected = rows.length > 0 && rows.every((r) => selected.has(r.id))
  const refreshExam = () => qc.invalidateQueries({ queryKey: ['exam'] })

  const run = async (work: () => Promise<unknown>, success?: string) => {
    setMessage(null)
    try {
      await work()
      await Promise.all([refreshExam(), qc.invalidateQueries({ queryKey: key })])
      if (success) setMessage({ kind: 'success', text: success })
    } catch (e) {
      setMessage({ kind: 'error', text: errorMessage(e) })
    }
  }
  const addComponent = (kind: ProjectKind) => run(() => api.post(`/exams/${exam.id}/components`, { kind, name: null, weight: 0, reason }))
  const saveComponent = (c: ExamComponent) =>
    run(() => api.put(`/exams/${exam.id}/components/${c.id}`, { kind: c.kind, name: c.name, weight: c.weight, reason }), `${c.name} kaydedildi (pay %${c.weight}).`)
  const removeComponent = (c: ExamComponent) => run(() => api.del(`/exams/${exam.id}/components/${c.id}`, { reason }), `${c.name} ve notları kaldırıldı.`)

  const upload = async (c: ExamComponent, file: File) => {
    setMessage(null)
    const form = new FormData()
    form.append('file', file)
    if (reason) form.append('reason', reason)
    try {
      snapshot()
      const r = await api.post<{ updated: number; unknown: string[] }>(`/exams/${exam.id}/components/${c.id}/scores`, form)
      dropCompEdits(c.id)
      await qc.invalidateQueries({ queryKey: key })
      setMessage(
        r.unknown.length
          ? { kind: 'warn', text: `${c.name}: ${r.updated} öğrencinin notu yüklendi. Listede bulunamayan numaralar: ${r.unknown.join(', ')}` }
          : { kind: 'success', text: `${c.name}: ${r.updated} öğrencinin notu yüklendi.` },
      )
    } catch (e) {
      setMessage({ kind: 'error', text: errorMessage(e) })
    }
  }

  const applyFill = async (c: ExamComponent, score: number, studentIds: number[]) => {
    snapshot()
    await api.post(`/exams/${exam.id}/components/${c.id}/fill`, { studentIds, score, reason })
    setCompEdits((p) => Object.fromEntries(Object.entries(p).filter(([k]) => !(k.endsWith(`-${c.id}`) && studentIds.includes(Number(k.split('-')[0]))))))
    await qc.invalidateQueries({ queryKey: key })
    setFillFor(null)
    setMessage({ kind: 'success', text: `${c.name}: ${studentIds.length} öğrenciye ${fmt(score)} notu yazıldı.` })
  }

  const applyBonus = async (amount: number, studentIds: number[]) => {
    snapshot()
    await api.post(`/exams/${exam.id}/bonus`, { studentIds, bonus: amount, reason })
    await qc.invalidateQueries({ queryKey: key })
    setBonusOpen(false)
    setMessage({ kind: 'success', text: `${studentIds.length} öğrenciye ${fmt(amount)} bonus uygulandı.` })
  }

  const saveAndNext = async () => {
    setMessage(null)
    setBusy(true)
    try {
      const updates = Object.entries(edits).map(([id, v]) => {
        const s = students.data!.find((x) => x.id === Number(id))!
        return { studentId: Number(id), adjustedScore: v.trim() === '' ? null : Number(v.replace(',', '.')), bonus: s.bonus, reason }
      })
      if (updates.length) await api.put(`/exams/${exam.id}/students/scores`, updates)
      // Elle değiştirilen ek not hücreleri: aynı ek not + aynı not olanlar tek istekte yazılır.
      const groups = new Map<string, number[]>()
      for (const [k, v] of Object.entries(compEdits)) {
        const [sid, cid] = k.split('-').map(Number)
        const s = students.data!.find((x) => x.id === sid)
        if (!okNum(v) || !s || !components.some((c) => c.id === cid) || s.componentScores[cid] === num(v)) continue
        const g = `${cid}|${num(v)}`
        groups.set(g, [...(groups.get(g) ?? []), sid])
      }
      for (const [g, ids] of groups) {
        const [cid, score] = g.split('|').map(Number)
        await api.post(`/exams/${exam.id}/components/${cid}/fill`, { studentIds: ids, score, reason })
      }
      await api.post(`/exams/${exam.id}/grades/confirm`)
      next()
    } catch (e) {
      if (!needReason(e)) setMessage({ kind: 'error', text: errorMessage(e) })
    } finally {
      setBusy(false)
    }
  }

  const th = (k: SortKey, text: string, className = '') => {
    const Icon = sort.key !== k ? ArrowUpDown : sort.asc ? ArrowUp : ArrowDown
    return (
      <th key={k} className={`px-4 py-3 ${className}`}>
        <button onClick={() => toggleSort(k)} className="inline-flex items-center gap-1" title={isScoreKey(k) ? 'En yüksekten en düşüğe / tersi' : 'Sırala'}>
          {text} <Icon className={`size-3 ${sort.key === k ? 'text-gray-700' : 'text-gray-400'}`} />
        </button>
      </th>
    )
  }

  return (
    <>
      <Card
        title="Not Düzenleme"
        actions={
          <Button variant="secondary" onClick={() => setBonusOpen(true)}>
            Bonus Ekle {selected.size > 0 && `(${selected.size})`}
          </Button>
        }
      >
        <div className="relative mb-4">
          <Search className="absolute top-2.5 left-3 size-4 text-gray-400" />
          <Input placeholder="Öğrenci ara (numara veya isim)…" value={search} onChange={(e) => setSearch(e.target.value)} className="pl-9" />
        </div>
        <label className="mb-4 flex items-center gap-2 text-sm font-semibold">
          <input type="checkbox" checked={onlyAbsent} onChange={(e) => setOnlyAbsent(e.target.checked)} className="size-4 accent-brand" />
          Yalnız sınava girmeyenleri göster ({(students.data ?? []).filter((s) => !attended(s)).length})
        </label>

        <div className="mb-4 rounded-xl border border-gray-200 bg-gray-50 p-4">
          <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
            <div>
              <span className="font-semibold">Ek Notlar</span>
              <span className="ml-2 text-sm text-gray-500">
                Sınav %{100 - totalWeight}
                {components.map((c) => ` + ${c.name} %${c.weight}`).join('')}
              </span>
            </div>
            <div className="flex gap-2">
              {(Object.keys(projectKindLabel) as ProjectKind[]).map((k) => (
                <Button key={k} variant="secondary" className="px-3 py-1" onClick={() => addComponent(k)}>
                  <Plus className="size-4" /> {projectKindLabel[k]}
                </Button>
              ))}
            </div>
          </div>
          {components.length === 0 ? (
            <p className="text-sm text-gray-500">Ek not yok; sonuç yalnız sınav puanıdır. Proje, ödev ya da quiz eklemek için yukarıdaki düğmeleri kullanın (istediğiniz kadar).</p>
          ) : (
            <div className="space-y-2">
              {components.map((c) => (
                <ComponentRow key={`${c.id}-${c.kind}-${c.name}-${c.weight}`} component={c} onSave={saveComponent} onRemove={removeComponent} onUpload={(f) => upload(c, f)} onFill={() => setFillFor(c)} />
              ))}
            </div>
          )}
          <p className="mt-3 text-xs text-gray-500">
            Sonuç = sınav puanı × (100 − payların toplamı)% + her ek notun notu (100 üzerinden, sınavın {exam.maxScore} puanlık ölçeğine çevrilir) × kendi payı%. Notu olmayan öğrencide 0 sayılır.
            Excel: 1. sütun öğrenci no, 2. sütun not (başlık satırı olabilir). Quiz'de optik .txt de olur: tanımlı optik şablonlarıyla okunur, cevap anahtarı satırı dosyada olmalı; not = doğru / soru × 100.
          </p>
        </div>

        {message && (
          <div className="mb-4">
            <Alert kind={message.kind}>{message.text}</Alert>
          </div>
        )}
        {baseline && (
          <div className="mb-4 flex items-center justify-between rounded-lg bg-emerald-50 px-3 py-2 text-sm text-emerald-800">
            <span>
              Harf sütunu toplu değişiklik öncesi → şimdiki harfi gösteriyor; {students.data.filter((s) => letterOf(s, baseline[s.id] ?? s.finalScore, exam) !== letterOf(s, projected(s), exam)).length} öğrencinin harfi değişti.
            </span>
            <button className="underline" onClick={() => setBaseline(null)}>Karşılaştırmayı sıfırla</button>
          </div>
        )}
        <div className="max-h-[60vh] overflow-auto rounded-xl border border-gray-100">
          <table className="w-full text-sm">
            <thead className="sticky top-0 z-10 bg-brand-soft text-left">
              <tr>
                <th className="px-4 py-3">
                  <input
                    type="checkbox"
                    checked={allSelected}
                    onChange={() => setSelected(allSelected ? new Set() : new Set(rows.map((r) => r.id)))}
                    className="size-4 accent-brand"
                  />
                </th>
                {th('studentNo', 'Öğrenci No')}
                {th('fullName', 'Ad Soyad')}
                {th('rawScore', 'Ham Puan', 'text-center')}
                {components.map((c) => th(`c${c.id}`, c.name, 'text-center'))}
                <th className="px-4 py-3">Eklemeler</th>
                <th className="px-4 py-3 text-center">Düzeltilmiş Puan</th>
                {th('finalScore', 'Sonuç', 'text-center')}
                {scale.length > 0 && (
                  <th className="px-4 py-3 text-center" title="Sonuç puanının (100 üzerinden) notlandırma ölçeğindeki karşılığı. Dönem sonu harf notu vize/final ağırlıklı ortalamadan hesaplanır.">
                    Harf
                  </th>
                )}
              </tr>
            </thead>
            <tbody>
              {rows.map((s) => {
                const present = attended(s)
                return (
                  <tr key={s.id} className={`border-t border-gray-100 ${present ? '' : 'text-gray-400'}`}>
                    <td className="px-4 py-3">
                      <input
                        type="checkbox"
                        checked={selected.has(s.id)}
                        onChange={() => {
                          const n = new Set(selected)
                          if (n.has(s.id)) n.delete(s.id)
                          else n.add(s.id)
                          setSelected(n)
                        }}
                        className="size-4 accent-brand"
                      />
                    </td>
                    <td className="px-4 py-3 font-mono">{s.studentNo}</td>
                    <td className="px-4 py-3 font-semibold">
                      <button onClick={() => setEditStudent(s)} className="mr-2 align-middle text-gray-400 hover:text-gray-900" aria-label={`${s.studentNo} bilgisini düzelt`} title="Numara, ad, optik harfini düzelt">
                        <PencilLine className="size-3.5" />
                      </button>
                      {s.fullName}
                      {!present && <span className="ml-2 rounded bg-gray-100 px-1.5 py-0.5 text-xs font-normal">Girmedi</span>}
                      {s.markedFailed && <span className="ml-2 rounded bg-red-100 px-1.5 py-0.5 text-xs font-normal text-red-700">Kaldı</span>}
                      {s.inOptic && s.opticLine === null && <span className="ml-2 rounded bg-blue-100 px-1.5 py-0.5 text-xs font-normal text-blue-700">Elle girildi</span>}
                    </td>
                    <td className="px-4 py-3 text-center">
                      <span className="rounded-lg bg-gray-100 px-4 py-1">{fmt(s.rawScore, 2)}</span>
                    </td>
                    {components.map((c) => {
                      const k = `${s.id}-${c.id}`
                      return (
                        <td key={c.id} className="px-4 py-3 text-center">
                          <input
                            aria-label={`${s.studentNo} ${c.name} notu`}
                            value={compEdits[k] ?? (s.componentScores[c.id] != null ? String(s.componentScores[c.id]) : '')}
                            placeholder="-"
                            onChange={(e) => setCompEdits({ ...compEdits, [k]: e.target.value })}
                            className="w-16 rounded-lg border border-gray-200 px-2 py-1 text-center"
                            title={`${c.name} notu (0-100); Kaydet ve İlerle ile kaydedilir`}
                          />
                        </td>
                      )
                    })}
                    <td className="px-4 py-3 text-gray-500">{s.bonus > 0 ? `+${fmt(s.bonus)} bonus` : '-'}</td>
                    <td className="px-4 py-3 text-center">
                      <input
                        value={edits[s.id] ?? (s.adjustedScore !== null ? String(s.adjustedScore) : '')}
                        placeholder={fmt(Math.min(exam.maxScore, s.rawScore + s.bonus), 2)}
                        onChange={(e) => setEdits({ ...edits, [s.id]: e.target.value })}
                        className="w-20 rounded-lg border border-amber-200 bg-amber-50 px-2 py-1 text-center font-semibold text-amber-700 placeholder:text-amber-700"
                        title="Boş bırakılırsa ham puan + bonus kullanılır"
                      />
                    </td>
                    <td className="px-4 py-3 text-center font-semibold">{present ? fmt(projected(s), 2) : '-'}</td>
                    {scale.length > 0 && (
                      <td className="px-4 py-3 text-center whitespace-nowrap">
                        <LetterChange before={letterOf(s, baseline?.[s.id] ?? s.finalScore, exam)} after={letterOf(s, projected(s), exam)} />
                      </td>
                    )}
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
        <p className="mt-3 text-xs text-gray-500">
          Düzeltilmiş puan alanını boş bırakırsanız ham puan + bonus geçerli olur (maksimum {exam.maxScore}).
          {scale.length > 0 && ' Harf sütunu sonuç puanının ölçekteki karşılığıdır; değişiklik kaydedilince güncellenir. Dersin dönem sonu harf notu vize/final ağırlıklı ortalamadan hesaplanır.'}
        </p>
      </Card>
      <div className="mt-6 flex justify-between">
        <Button variant="secondary" onClick={back}>
          <ChevronLeft className="size-4" /> Geri
        </Button>
        <Button onClick={saveAndNext} loading={busy}>
          Kaydet ve İlerle <ChevronRight className="size-4" />
        </Button>
      </div>
      {editStudent && (
        <StudentInfoModal
          examId={exam.id}
          student={{ id: editStudent.id, studentNo: editStudent.studentNo, fullName: editStudent.fullName, booklet: editStudent.booklet, inOptic: editStudent.inOptic }}
          booklets={exam.answerKeys.map((k) => k.booklet)}
          reason={reason}
          onClose={() => setEditStudent(null)}
        />
      )}
      {fillFor && <FillModal exam={exam} component={fillFor} students={students.data} onClose={() => setFillFor(null)} onApply={(score, ids) => applyFill(fillFor, score, ids)} />}
      {bonusOpen && <BonusModal exam={exam} students={students.data} preselected={selected} onClose={() => setBonusOpen(false)} onApply={applyBonus} />}
    </>
  )
}

/** Bir ek not: tür, ad ve pay düzenlenir (Kaydet), notları dosyadan yüklenir, silinebilir. */
function ComponentRow({
  component,
  onSave,
  onRemove,
  onUpload,
  onFill,
}: {
  component: ExamComponent
  onSave: (c: ExamComponent) => void
  onRemove: (c: ExamComponent) => void
  onUpload: (file: File) => void
  onFill: () => void
}) {
  const [draft, setDraft] = useState(component)
  const fileInput = useRef<HTMLInputElement>(null)
  const changed = draft.kind !== component.kind || draft.name !== component.name || draft.weight !== component.weight
  return (
    <div className="flex flex-wrap items-center gap-2 rounded-lg border border-gray-200 bg-white p-2">
      <select
        aria-label={`${component.name} türü`}
        value={draft.kind}
        onChange={(e) => setDraft({ ...draft, kind: e.target.value as ProjectKind })}
        className="rounded-lg border border-gray-200 bg-white px-2 py-1.5 text-sm"
      >
        {(Object.keys(projectKindLabel) as ProjectKind[]).map((k) => (
          <option key={k} value={k}>{projectKindLabel[k]}</option>
        ))}
      </select>
      <input
        aria-label="Ek not adı"
        value={draft.name}
        onChange={(e) => setDraft({ ...draft, name: e.target.value })}
        className="w-40 rounded-lg border border-gray-200 px-2 py-1.5 text-sm"
      />
      <label className="flex items-center gap-1 text-sm text-gray-600">
        Pay %
        <input
          aria-label={`${component.name} payı`}
          type="number"
          min={0}
          max={100}
          value={draft.weight}
          onChange={(e) => setDraft({ ...draft, weight: Number(e.target.value) })}
          className="w-20 rounded-lg border border-gray-200 px-2 py-1.5"
        />
      </label>
      <Button variant="secondary" className="px-3 py-1" disabled={!changed} onClick={() => onSave(draft)}>
        Kaydet
      </Button>
      <input
        ref={fileInput}
        type="file"
        aria-label={`${component.name} not dosyası`}
        accept={component.kind === 'Quiz' ? '.xlsx,.txt' : '.xlsx'}
        hidden
        onChange={(e) => {
          const f = e.target.files?.[0]
          if (f) onUpload(f)
          e.target.value = ''
        }}
      />
      <Button variant="secondary" className="px-3 py-1" onClick={() => fileInput.current?.click()} disabled={changed} title={changed ? 'Önce değişikliği kaydedin' : undefined}>
        <FileSpreadsheet className="size-4" /> Notları Yükle ({component.kind === 'Quiz' ? 'Excel / optik .txt' : 'Excel'})
      </Button>
      <Button variant="secondary" className="px-3 py-1" onClick={onFill} disabled={changed} title={changed ? 'Önce değişikliği kaydedin' : 'Seçtiğiniz öğrencilere aynı notu yaz'}>
        Herkese Aynı Not
      </Button>
      <button onClick={() => onRemove(component)} className="ml-auto rounded-lg p-1.5 text-gray-400 hover:bg-red-50 hover:text-red-600" title="Ek notu ve notlarını kaldır">
        <Trash2 className="size-4" />
      </button>
    </div>
  )
}

/** Bir ek nottan, işareti kaldırılmayan tüm öğrencilere aynı not (100 üzerinden) yazılır. */
function FillModal({ exam, component, students, onClose, onApply }: { exam: Exam; component: ExamComponent; students: ExamStudent[]; onClose: () => void; onApply: (score: number, ids: number[]) => Promise<void> }) {
  return (
    <PickModal
      exam={exam}
      students={students}
      title={`${component.name}: Herkese Aynı Not`}
      subtitle="Not 100 üzerindendir. İşaretini kaldırdığınız öğrencilere dokunulmaz. Harfler girdiğiniz nota göre anlık hesaplanır."
      label="Not"
      initial="100"
      max={100}
      noValueLabel="Bu notu olmayanlar / 0 alanlar"
      hasValue={(s) => (s.componentScores[component.id] ?? 0) > 0}
      current={(s) => (s.componentScores[component.id] != null ? fmt(s.componentScores[component.id]) : null)}
      preview={(s, n) => projectedFinal(s, exam, { comps: { [component.id]: n } })}
      onClose={onClose}
      onApply={onApply}
    />
  )
}

/** Seçilen öğrencilere aynı bonus; Herkese Aynı Not penceresiyle aynı arama, filtre ve anlık harf önizlemesi. */
function BonusModal({ exam, students, preselected, onClose, onApply }: { exam: Exam; students: ExamStudent[]; preselected: Set<number>; onClose: () => void; onApply: (bonus: number, ids: number[]) => Promise<void> }) {
  return (
    <PickModal
      exam={exam}
      students={students}
      title="Bonus Ekle"
      subtitle="Bonus sınav puanına eklenir (en çok sınavın maksimum puanı). 0 girerek bonusu kaldırabilirsiniz. İşaretini kaldırdığınız öğrencilere dokunulmaz. Harfler anlık hesaplanır."
      label="Bonus Puan"
      initial="5"
      max={exam.maxScore}
      // Tabloda seçim yapıldıysa yalnız onlar işaretli gelir, yoksa herkes.
      initialSkip={preselected.size ? new Set(students.filter((s) => !preselected.has(s.id)).map((s) => s.id)) : new Set()}
      noValueLabel="Bonusu olmayanlar"
      hasValue={(s) => s.bonus > 0}
      current={(s) => (s.bonus > 0 ? `+${fmt(s.bonus)}` : null)}
      preview={(s, n) => projectedFinal(s, exam, { bonus: n })}
      onClose={onClose}
      onApply={onApply}
    />
  )
}

/** Toplu değer girme penceresi: arama, filtre, öğrenci seçimi ve "önce → sonra" harf önizlemesi. */
function PickModal({
  exam,
  students,
  title,
  subtitle,
  label,
  initial,
  max,
  initialSkip = new Set(),
  noValueLabel,
  hasValue,
  current,
  preview,
  onClose,
  onApply,
}: {
  exam: Exam
  students: ExamStudent[]
  title: string
  subtitle: string
  label: string
  initial: string
  max: number
  initialSkip?: Set<number>
  noValueLabel: string
  hasValue: (s: ExamStudent) => boolean
  current: (s: ExamStudent) => string | null
  preview: (s: ExamStudent, n: number) => number
  onClose: () => void
  onApply: (n: number, ids: number[]) => Promise<void>
}) {
  const [value, setValue] = useState(initial)
  const [skip, setSkip] = useState<Set<number>>(initialSkip)
  const [search, setSearch] = useState('')
  const [filter, setFilter] = useState<'all' | 'absent' | 'noValue'>('all')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const ids = students.filter((s) => !skip.has(s.id)).map((s) => s.id)
  const n = Number(value.replace(',', '.'))
  const invalid = value.trim() === '' || !(n >= 0 && n <= max)
  const q = search.toLocaleLowerCase('tr-TR')
  const shown = students.filter(
    (s) =>
      (s.studentNo.includes(q) || s.fullName.toLocaleLowerCase('tr-TR').includes(q)) &&
      (filter === 'all' || (filter === 'absent' ? !isAttended(s) : !hasValue(s))),
  )
  return (
    <Modal title={title} subtitle={subtitle} onClose={onClose}>
      <div className="space-y-4">
        <Input label={`${label} (0-${fmt(max)})`} type="number" min={0} max={max} value={value} onChange={(e) => setValue(e.target.value)} />
        <div className="flex flex-wrap gap-2">
          <div className="relative min-w-40 flex-1">
            <Search className="absolute top-2.5 left-3 size-4 text-gray-400" />
            <Input placeholder="Numara veya isim ara…" value={search} onChange={(e) => setSearch(e.target.value)} className="pl-9" />
          </div>
          <select aria-label="Liste filtresi" value={filter} onChange={(e) => setFilter(e.target.value as typeof filter)} className="rounded-lg border border-gray-200 bg-white px-2 text-sm">
            <option value="all">Tümü</option>
            <option value="absent">Sınava girmeyenler</option>
            <option value="noValue">{noValueLabel}</option>
          </select>
        </div>
        <div className="flex gap-3 text-xs">
          <button className="text-brand underline" onClick={() => setSkip((p) => { const x = new Set(p); shown.forEach((s) => x.delete(s.id)); return x })}>Görünenleri seç</button>
          <button className="text-brand underline" onClick={() => setSkip((p) => { const x = new Set(p); shown.forEach((s) => x.add(s.id)); return x })}>Görünenlerin seçimini kaldır</button>
        </div>
        <div className="max-h-64 overflow-auto rounded-lg border border-gray-200">
          {shown.map((s) => {
            const before = letterOf(s, s.finalScore, exam)
            const after = skip.has(s.id) || invalid ? before : letterOf(s, preview(s, n), exam)
            return (
              <label key={s.id} className="flex items-center gap-2 border-b border-gray-100 px-3 py-1.5 text-sm last:border-0">
                <input
                  type="checkbox"
                  className="size-4 accent-brand"
                  checked={!skip.has(s.id)}
                  onChange={() => setSkip((p) => { const x = new Set(p); if (!x.delete(s.id)) x.add(s.id); return x })}
                />
                <span className="font-mono">{s.studentNo}</span>
                <span className="flex-1">{s.fullName}</span>
                <span className="text-xs text-gray-400">{current(s) ?? '-'}</span>
                <span className="w-16 text-right"><LetterChange before={before} after={after} /></span>
              </label>
            )
          })}
          {shown.length === 0 && <p className="p-3 text-sm text-gray-500">Eşleşen öğrenci yok.</p>}
        </div>
        {error && <Alert kind="error">{error}</Alert>}
        <Button
          className="w-full"
          loading={busy}
          disabled={invalid || ids.length === 0}
          onClick={async () => {
            setBusy(true)
            setError('')
            try {
              await onApply(n, ids)
            } catch (e) {
              setError(errorMessage(e))
            } finally {
              setBusy(false)
            }
          }}
        >
          {ids.length} öğrenciye uygula
        </Button>
      </div>
    </Modal>
  )
}
