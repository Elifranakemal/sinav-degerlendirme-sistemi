import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Check, FileText, Plus, Sparkles, X } from 'lucide-react'
import { useState } from 'react'
import { Bar, BarChart, CartesianGrid, Cell, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { api, examTypeLabel, type ExamDetail, type ExamType, type OutcomeStat, type PreviousEvaluation, type QuestionStat } from '../api'
import { fmt } from '../components/ui'
import { MeasuresPanel } from './MeasuresPanel'
import { Alert, Button, errorMessage } from '../components/ui'

interface Suggestion {
  basis: string
  suggestion: string
}
interface Suggestions {
  model: string
  suggestions: Suggestion[]
}

/**
 * Sınav değerlendirmesi ve iyileştirme planı. Yapay zekâ anonim başarı verisinden öneri getirir; her önerinin dayanağı (soru, oran, ÖÇ)
 * sistemce hesaplanır. Öğretim elemanı öneriyi metne ekler, düzenler ya da kendi değerlendirmesini yazar; kalıcı olan yalnız kaydettiği metin.
 */
/** Aynı dersin önceki sınavlarının (önceki yıllar ve önceki hoca dahil) değerlendirme ve iyileştirme planları. */
export interface CurrentResult {
  type: ExamType
  meanPercent: number
  passRate: number
}

/** Önceki plandaki önlemlerin etkisi: o sınavın sonucu ile bu sınavın sonucu (aynı tür sınavlarda fark gösterilir). */
function Effect({ p, current }: { p: PreviousEvaluation; current?: CurrentResult }) {
  if (p.meanPercent === null && p.passRate === null) return null
  const delta = (now: number, then: number | null) => (then === null ? '' : ` (${now - then >= 0 ? '+' : ''}${fmt(now - then)})`)
  const comparable = current && current.type === p.type
  return (
    <div className="mb-1 text-xs text-gray-600">
      O sınavda: ortalama %{fmt(p.meanPercent)} · geçme %{fmt(p.passRate)}
      {comparable && (
        <>
          {' '}→ bu sınavda: ortalama %{fmt(current.meanPercent)}
          {delta(current.meanPercent, p.meanPercent)} · geçme %{fmt(current.passRate)}
          {delta(current.passRate, p.passRate)}
        </>
      )}
    </div>
  )
}

function PreviousEvaluations({ examId, current }: { examId: number; current?: CurrentResult }) {
  const prev = useQuery({ queryKey: ['previous-evaluations', examId], queryFn: () => api.get<PreviousEvaluation[]>(`/exams/${examId}/previous-evaluations`) })
  if (!prev.data?.length) return null
  return (
    <details open className="no-print rounded-xl border border-amber-200 bg-amber-50/40 p-4">
      <summary className="cursor-pointer text-sm font-semibold">Önceki sınavların değerlendirme ve iyileştirme planı ({prev.data.length})</summary>
      <div className="mt-3 space-y-3">
        {prev.data.map((p) => (
          <div key={p.examId} className="rounded-lg bg-white px-4 py-3">
            <div className="mb-1 text-xs font-semibold text-amber-800">
              {p.academicYear} · {examTypeLabel[p.type]} · {p.instructorName}
            </div>
            <Effect p={p} current={current} />
            <p className="text-sm whitespace-pre-wrap">{p.note}</p>
          </div>
        ))}
      </div>
    </details>
  )
}

/** Soru zorluk dağılımı: soruların başarı oranına göre sayısı; sınavın (ölçme aracının) dengesini gösterir. Eşikler yapay zekâ istemindekiyle aynı. */
const DIFFICULTY = [
  { label: 'Çok zor (<%25)', max: 25, color: '#dc2626' },
  { label: 'Zor (%25-50)', max: 50, color: '#f97316' },
  { label: 'Orta (%50-75)', max: 75, color: '#2563eb' },
  { label: 'Kolay (%75-85)', max: 85, color: '#16a34a' },
  { label: 'Çok kolay (≥%85)', max: Infinity, color: '#a3a3a3' },
]

function DifficultyChart({ questions }: { questions: QuestionStat[] }) {
  const data = DIFFICULTY.map((d, i) => ({
    ...d,
    count: questions.filter((q) => q.successRate < d.max && (i === 0 || q.successRate >= DIFFICULTY[i - 1].max)).length,
  }))
  return (
    <div>
      <div className="mb-1 text-sm font-semibold">Soru zorluk dağılımı ({questions.length} soru)</div>
      <div className="h-56">
        <ResponsiveContainer>
          <BarChart data={data} margin={{ left: -20 }}>
            <CartesianGrid strokeDasharray="3 3" vertical={false} />
            <XAxis dataKey="label" tick={{ fontSize: 11 }} interval={0} />
            <YAxis allowDecimals={false} tick={{ fontSize: 12 }} />
            <Tooltip formatter={(v) => [v, 'Soru']} />
            <Bar dataKey="count" radius={[4, 4, 0, 0]}>
              {data.map((d) => <Cell key={d.label} fill={d.color} />)}
            </Bar>
          </BarChart>
        </ResponsiveContainer>
      </div>
    </div>
  )
}

/** Sınavın kendisinin (sonuçların değil) değerlendirmesi: zorluk grafiği + hocanın notu ve önerilerden yapay zekânın yazdığı kısa metin. */
function ExamEvaluation({ exam, note, questions, onAppend }: { exam: ExamDetail; note: string; questions: QuestionStat[]; onAppend?: (text: string) => void }) {
  const evaluate = useMutation({ mutationFn: () => api.post<{ model: string; text: string }>(`/exams/${exam.id}/exam-evaluation`, { note }) })
  if (questions.length === 0) return null
  return (
    <div className="space-y-3 rounded-xl border border-gray-200 p-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <div className="font-semibold">Sınav Değerlendirmesi</div>
          <div className="text-xs text-gray-500">Öğrenci başarısı değil, sınavın kendisi: zorluk dengesi, ayırt edicilik, güvenirlik, ÖÇ kapsaması.</div>
        </div>
        {onAppend && (
          <Button variant="secondary" className="no-print" onClick={() => evaluate.mutate()} loading={evaluate.isPending}>
            <Sparkles className="size-4" /> Değerlendirme Metni Oluştur
          </Button>
        )}
      </div>
      <DifficultyChart questions={questions} />
      {evaluate.isError && <Alert kind="error">{errorMessage(evaluate.error)}</Alert>}
      {evaluate.data && (
        <div className="rounded-lg bg-violet-50/50 px-4 py-3">
          <p className="text-sm whitespace-pre-wrap">{evaluate.data.text}</p>
          <div className="no-print mt-2 flex flex-wrap items-center justify-between gap-2 text-xs text-gray-500">
            <span>{evaluate.data.model} · notunuz ve önerilerinize göre yazıldı; kontrol edin.</span>
            <Button variant="secondary" onClick={() => onAppend?.(evaluate.data!.text)}>
              <FileText className="size-4" /> Değerlendirmeye Ekle
            </Button>
          </div>
        </div>
      )}
    </div>
  )
}

export function ImprovementPanel({ exam, current, outcomes = [], questions = [] }: { exam: ExamDetail; current?: CurrentResult; outcomes?: OutcomeStat[]; questions?: QuestionStat[] }) {
  const qc = useQueryClient()
  const [note, setNote] = useState(exam.improvementNote ?? '')
  const [ai, setAi] = useState<Suggestions | null>(null)
  const [saved, setSaved] = useState(false)

  const suggest = useMutation({
    mutationFn: () => api.post<Suggestions>(`/exams/${exam.id}/improvement-suggestions`),
    onSuccess: setAi,
  })
  const save = useMutation({
    mutationFn: () => api.put<ExamDetail>(`/exams/${exam.id}/improvement-note`, { note }),
    onSuccess: (d) => {
      qc.setQueryData(['exam', String(exam.id)], d)
      // Analiz Gönderme paneli (hasNote) ayrı sorgudan okur; yenilenmezse düğme sayfa yenilenene dek pasif kalır.
      qc.invalidateQueries({ queryKey: ['analysis-course'] })
      setSaved(true)
    },
  })

  const drop = (s: Suggestion) => {
    const rest = ai!.suggestions.filter((x) => x !== s)
    setAi(rest.length ? { ...ai!, suggestions: rest } : null)
  }
  const accept = (s: Suggestion) => {
    setNote((n) => `${n.trimEnd()}${n.trim() ? '\n' : ''}• ${s.suggestion} (${s.basis})`)
    setSaved(false)
    drop(s)
  }

  if (!exam.canEdit)
    return (
      <div className="space-y-4">
        <PreviousEvaluations examId={exam.id} current={current} />
        {exam.improvementNote ? (
          <p className="text-sm whitespace-pre-wrap">{exam.improvementNote}</p>
        ) : (
          <p className="py-4 text-center text-sm text-gray-500">Öğretim elemanı henüz değerlendirme yazmamış.</p>
        )}
        <ExamEvaluation exam={exam} note={exam.improvementNote ?? ''} questions={questions} />
        <MeasuresPanel examId={exam.id} canEdit={false} outcomes={outcomes} />
      </div>
    )

  return (
    <div className="space-y-4">
      <PreviousEvaluations examId={exam.id} current={current} />
      <div className="no-print flex flex-wrap items-center justify-between gap-3 rounded-xl border border-violet-200 bg-violet-50/40 p-4">
        <span className="text-xs text-gray-600">
          Yapay zekâ (Google Gemini) yalnız anonim istatistikleri görür: soru ve ÖÇ başarı oranları, şık dağılımları. Öğrenci adı/numarası gönderilmez. Önerinin
          yanındaki oranlar sistemce hesaplanır.
        </span>
        <Button variant="secondary" onClick={() => suggest.mutate()} loading={suggest.isPending}>
          <Sparkles className="size-4" /> Yapay Zekâdan Öneri Al
        </Button>
      </div>
      {suggest.isError && <Alert kind="error">{errorMessage(suggest.error)}</Alert>}
      {ai && (
        <div className="no-print space-y-2">
          <div className="flex flex-wrap items-center justify-between gap-2 text-xs text-gray-500">
            <span>
              {ai.model} · {ai.suggestions.length} öneri
            </span>
            <Button variant="secondary" onClick={() => setAi(null)}>
              Vazgeç
            </Button>
          </div>
          {ai.suggestions.length === 0 && <Alert kind="info">Yapay zekâ veriye dayalı bir öneri bulmadı.</Alert>}
          {ai.suggestions.map((s) => (
            <div key={s.suggestion} className="flex items-start justify-between gap-3 rounded-xl border border-violet-100 px-4 py-3">
              <div className="text-sm">
                <div>{s.suggestion}</div>
                <div className="mt-1 text-xs font-semibold text-violet-700">{s.basis}</div>
              </div>
              <div className="flex shrink-0 gap-2">
                <button onClick={() => accept(s)} className="text-emerald-600 hover:text-emerald-800" aria-label="Öneriyi değerlendirmeye ekle" title="Değerlendirmeye ekle">
                  <Plus className="size-4" />
                </button>
                <button onClick={() => drop(s)} className="text-gray-400 hover:text-red-600" aria-label="Öneriyi sil" title="Sil">
                  <X className="size-4" />
                </button>
              </div>
            </div>
          ))}
        </div>
      )}
      <label className="block text-sm font-semibold">
        Değerlendirme ve iyileştirme planı
        <textarea
          value={note}
          onChange={(e) => {
            setNote(e.target.value)
            setSaved(false)
          }}
          rows={6}
          maxLength={8000}
          placeholder="Sınavın genel değerlendirmesi, sonraki dönem için yapılacaklar… Önerileri + ile buraya ekleyip düzenleyebilirsiniz."
          className="mt-1.5 w-full rounded-xl border border-gray-200 px-3 py-2 font-normal"
        />
      </label>
      <ExamEvaluation
        exam={exam}
        note={note}
        questions={questions}
        onAppend={(text) => {
          setNote((n) => `${n.trimEnd()}${n.trim() ? '\n\n' : ''}Sınav değerlendirmesi:\n${text}`)
          setSaved(false)
        }}
      />
      <MeasuresPanel examId={exam.id} canEdit outcomes={outcomes} />
      <div className="no-print flex items-center justify-end gap-3">
        {saved && (
          <span className="flex items-center gap-1 text-sm text-emerald-700">
            <Check className="size-4" /> Kaydedildi
          </span>
        )}
        {save.isError && <span className="text-sm text-red-600">{errorMessage(save.error)}</span>}
        <Button onClick={() => save.mutate()} loading={save.isPending} disabled={note === (exam.improvementNote ?? '')}>
          Kaydet
        </Button>
      </div>
    </div>
  )
}
