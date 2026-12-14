import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ChevronLeft, ChevronRight, Download, FileSpreadsheet, Search } from 'lucide-react'
import { useState } from 'react'
import { api, download, type ExamStudent } from '../../api'
import { Alert, Button, Card, Input, Spinner, errorMessage, fmt } from '../../components/ui'
import type { StepProps } from './ExamWizard'

/**
 * Klasik soru puanları: açık uçlu sınavda bütün sorular, karmada optik dışındaki sorular. Puanlar tabloya tek tek
 * ya da şablondan doldurulan Excel'le girilir. Hiç puanı olmayan (karmada optikte de çıkmayan) öğrenci sınava girmemiş sayılır.
 */
export default function ScoreEntryStep({ exam, next, back, reason, needReason }: StepProps) {
  const students = useQuery({ queryKey: ['students', exam.id], queryFn: () => api.get<ExamStudent[]>(`/exams/${exam.id}/students`) })
  if (!students.data) return <Spinner />
  return (
    <>
      <ExcelImport exam={exam} reason={reason} />
      {/* Excel yüklenince tablo yeni puanlarla baştan kurulur. */}
      <Grid key={students.dataUpdatedAt} exam={exam} students={students.data} next={next} back={back} reason={reason} needReason={needReason} />
    </>
  )
}

function ExcelImport({ exam, reason }: Pick<StepProps, 'exam' | 'reason'>) {
  const qc = useQueryClient()
  const [busy, setBusy] = useState(false)
  const [msg, setMsg] = useState<{ kind: 'success' | 'warn' | 'error'; text: string } | null>(null)
  const upload = async (file: File) => {
    setBusy(true)
    setMsg(null)
    try {
      const form = new FormData()
      form.append('file', file)
      if (reason) form.append('reason', reason)
      const r = await api.post<{ updated: number; unknown: string[] }>(`/exams/${exam.id}/question-scores/excel`, form)
      setMsg({
        kind: r.unknown.length ? 'warn' : 'success',
        text: `${r.updated} öğrencinin puanları alındı.${r.unknown.length ? ` Listede bulunamayan numaralar: ${r.unknown.join(', ')}.` : ''}`,
      })
      await qc.invalidateQueries({ queryKey: ['students', exam.id] })
    } catch (e) {
      setMsg({ kind: 'error', text: errorMessage(e) })
    } finally {
      setBusy(false)
    }
  }
  return (
    <div className="mb-6">
      <Card title="Excel ile Puan Yükle">
        <p className="mb-4 text-sm text-gray-600">Şablonu indirin, doldurun, yükleyin. Boş hücre değiştirilmez.</p>
        <div className="flex flex-wrap items-center gap-3">
          <Button variant="secondary" onClick={() => download(`/exams/${exam.id}/question-scores/template`, `sinav-${exam.id}-puanlar.xlsx`)}>
            <Download className="size-4" /> Şablonu İndir
          </Button>
          <label className={`inline-flex cursor-pointer items-center gap-2 rounded-lg bg-brand px-4 py-2 text-sm font-semibold ${busy ? 'pointer-events-none opacity-60' : 'hover:brightness-95'}`}>
            <FileSpreadsheet className="size-4" /> {busy ? 'Yükleniyor…' : 'Excel Yükle (.xlsx)'}
            <input
              type="file"
              accept=".xlsx"
              className="hidden"
              onChange={(e) => {
                const f = e.target.files?.[0]
                e.target.value = ''
                if (f) upload(f)
              }}
            />
          </label>
        </div>
        {msg && (
          <div className="mt-4">
            <Alert kind={msg.kind}>{msg.text}</Alert>
          </div>
        )}
      </Card>
    </div>
  )
}

function Grid({ exam, students, next, back, reason, needReason }: StepProps & { students: ExamStudent[] }) {
  // Klasik sorular (karmada kitapçıkların klasik soru numaraları aynıdır).
  const firstBooklet = exam.questions.find((q) => q.open)?.booklet
  const questions = exam.questions.filter((q) => q.open && q.booklet === firstBooklet).sort((a, b) => a.no - b.no)
  const openNos = new Set(questions.map((q) => q.no))
  const mixed = exam.format === 'Mixed'
  const [values, setValues] = useState<Record<number, Record<number, string>>>(() =>
    Object.fromEntries(
      students.map((s) => [
        s.id,
        Object.fromEntries(Object.entries(s.questionScores).filter(([k]) => openNos.has(Number(k))).map(([k, v]) => [Number(k), String(v)])),
      ]),
    ),
  )
  const [search, setSearch] = useState('')
  const [onlyMissing, setOnlyMissing] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const q = search.toLocaleLowerCase('tr-TR')
  // Girmeyenler: optikte okunmayan (karma) ve hiçbir klasik puanı olmayan öğrenciler.
  const missing = (s: ExamStudent) => (!mixed || !s.inOptic) && Object.values(values[s.id] ?? {}).every((v) => v.trim() === '')
  const visible = students.filter((s) => (s.studentNo.includes(q) || s.fullName.toLocaleLowerCase('tr-TR').includes(q)) && (!onlyMissing || missing(s)))

  const set = (sid: number, no: number, v: string) => setValues((p) => ({ ...p, [sid]: { ...p[sid], [no]: v } }))
  const openTotal = (sid: number) => Object.values(values[sid] ?? {}).reduce((a, v) => a + (Number(v.replace(',', '.')) || 0), 0)
  // Karmada optikten gelen çoktan seçmeli puan (klasik sorular dışındaki soru puanları).
  const mcTotal = (s: ExamStudent) => Object.entries(s.questionScores).filter(([k]) => !openNos.has(Number(k))).reduce((a, [, v]) => a + v, 0)

  const save = async () => {
    setError('')
    setBusy(true)
    try {
      const updates = students
        .map((s) => ({
          studentId: s.id,
          // Daha önce puanı olup şimdi boşaltılan hücreler sunucudan da silinir.
          clear: Object.keys(values[s.id] ?? {})
            .map(Number)
            .filter((no) => values[s.id][no].trim() === '' && s.questionScores[no] !== undefined),
          scores: Object.fromEntries(
            Object.entries(values[s.id] ?? {})
              .filter(([, v]) => v.trim() !== '')
              .map(([k, v]) => [k, Number(v.replace(',', '.'))]),
          ),
          reason,
        }))
        .filter((u) => Object.keys(u.scores).length > 0 || u.clear.length > 0)
      await api.put(`/exams/${exam.id}/question-scores`, updates)
      next()
    } catch (e) {
      if (!needReason(e)) setError(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  return (
    <>
      <Card title={mixed ? 'Klasik Soru Puanları' : 'Puan Girişi'}>
        {questions.length === 0 ? (
          <Alert kind="warn">Önce {mixed ? 'Cevap Anahtarı adımında klasik soruları' : 'Soru Yapısı adımında soruları'} tanımlayın.</Alert>
        ) : (
          <>
            <div className="relative mb-4">
              <Search className="absolute top-2.5 left-3 size-4 text-gray-400" />
              <Input placeholder="Öğrenci ara (numara veya isim)…" value={search} onChange={(e) => setSearch(e.target.value)} className="pl-9" />
            </div>
            <label className="mb-4 flex items-center gap-2 text-sm font-semibold">
              <input type="checkbox" checked={onlyMissing} onChange={(e) => setOnlyMissing(e.target.checked)} className="size-4 accent-brand" />
              Yalnız girmeyenleri / puanı girilmeyenleri göster ({students.filter(missing).length})
            </label>
            <div className="max-h-[60vh] overflow-auto rounded-xl border border-gray-100">
              <table className="w-full text-sm">
                <thead className="sticky top-0 z-10 bg-brand-soft">
                  <tr>
                    <th className="px-3 py-3 text-left">Öğrenci No</th>
                    <th className="px-3 py-3 text-left">Ad Soyad</th>
                    {mixed && <th className="px-3 py-3 text-center">Optik</th>}
                    {questions.map((qq) => (
                      <th key={qq.no} className="px-2 py-3 text-center whitespace-nowrap">
                        S{qq.no} <span className="font-normal text-gray-500">/{qq.points}</span>
                      </th>
                    ))}
                    <th className="px-3 py-3 text-center">Toplam</th>
                  </tr>
                </thead>
                <tbody>
                  {visible.map((s) => (
                    <tr key={s.id} className="border-t border-gray-100">
                      <td className="px-3 py-2 font-mono">{s.studentNo}</td>
                      <td className="px-3 py-2 font-semibold whitespace-nowrap">{s.fullName}</td>
                      {mixed && <td className="px-3 py-2 text-center text-gray-600">{s.inOptic ? fmt(mcTotal(s), 2) : 'Girmedi'}</td>}
                      {questions.map((qq) => {
                        const v = values[s.id]?.[qq.no] ?? ''
                        const n = Number(v.replace(',', '.'))
                        const bad = v !== '' && (Number.isNaN(n) || n < 0 || n > qq.points)
                        return (
                          <td key={qq.no} className="px-1 py-2 text-center">
                            <input
                              value={v}
                              onChange={(e) => set(s.id, qq.no, e.target.value)}
                              aria-label={`${s.studentNo} Soru ${qq.no}`}
                              className={`w-14 rounded border px-1 py-1 text-center ${bad ? 'border-red-400 bg-red-50' : 'border-gray-200 bg-gray-50'}`}
                            />
                          </td>
                        )
                      })}
                      <td className="px-3 py-2 text-center font-semibold">{fmt(openTotal(s.id) + (mixed ? mcTotal(s) : 0), 2)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <p className="mt-3 text-xs text-gray-500">{mixed ? 'Optiği ve klasik puanı olmayan öğrenci girmedi sayılır.' : 'Puanı olmayan öğrenci girmedi sayılır.'}</p>
          </>
        )}
        {error && (
          <div className="mt-4">
            <Alert kind="error">{error}</Alert>
          </div>
        )}
      </Card>
      <div className="mt-6 flex justify-between">
        <Button variant="secondary" onClick={back}>
          <ChevronLeft className="size-4" /> Geri
        </Button>
        <Button onClick={save} loading={busy} disabled={questions.length === 0}>
          Kaydet ve İlerle <ChevronRight className="size-4" />
        </Button>
      </div>
    </>
  )
}
