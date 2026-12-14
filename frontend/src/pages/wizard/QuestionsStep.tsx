import { ChevronLeft, ChevronRight } from 'lucide-react'
import { useEffect, useState } from 'react'
import { api } from '../../api'
import { Alert, Button, Card, Input, errorMessage } from '../../components/ui'
import { distribute } from './points'
import type { StepProps } from './ExamWizard'

/** Açık uçlu sınav: soru sayısı ve her sorunun puanı. */
export default function QuestionsStep({ exam, next, back, reason, needReason }: StepProps) {
  const [maxScore, setMaxScore] = useState(exam.maxScore || 100)
  const [count, setCount] = useState(exam.questions.length || 5)
  const [dynamic, setDynamic] = useState(exam.questions.length === 0)
  const [points, setPoints] = useState<number[]>(exam.questions.length ? exam.questions.map((q) => q.points) : distribute(maxScore, count))
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    if (dynamic) setPoints(distribute(maxScore, count))
    else setPoints((p) => Array.from({ length: count }, (_, i) => p[i] ?? 0))
  }, [dynamic, maxScore, count])

  const total = Math.round(points.reduce((a, b) => a + b, 0) * 100) / 100

  const save = async () => {
    setError('')
    if (Math.abs(total - maxScore) > 0.01) {
      setError(`Soru puanlarının toplamı (${total}) maksimum puana (${maxScore}) eşit olmalıdır.`)
      return
    }
    setBusy(true)
    try {
      await api.put(`/exams/${exam.id}/questions`, { maxScore, points, reason })
      next()
    } catch (e) {
      if (!needReason(e)) setError(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  return (
    <>
      <Card title="Soru Yapısı">
        <div className="flex flex-wrap items-end gap-6 border-b border-gray-200 pb-6">
          <div className="w-40">
            <Input label="Maksimum Puan" type="number" min={1} value={maxScore} onChange={(e) => setMaxScore(Number(e.target.value))} />
          </div>
          <div className="w-40">
            <Input label="Soru Sayısı" type="number" min={1} max={50} value={count} onChange={(e) => setCount(Math.max(1, Number(e.target.value)))} />
          </div>
          <label className="flex items-center gap-2 pb-2 text-sm font-semibold">
            <input type="checkbox" checked={dynamic} onChange={(e) => setDynamic(e.target.checked)} className="size-4 accent-brand" /> Puanları Eşit Dağıt
          </label>
        </div>
        <div className="mt-6 grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          {points.map((p, i) => (
            <label key={i} className="flex items-center justify-between rounded-xl border border-gray-200 px-4 py-3 text-sm">
              Soru {i + 1}
              <input
                type="number"
                step="0.5"
                value={p}
                disabled={dynamic}
                onChange={(e) => setPoints(points.map((x, j) => (j === i ? Number(e.target.value) : x)))}
                className="w-20 rounded-lg border border-gray-200 bg-gray-50 px-2 py-1 text-right disabled:border-transparent disabled:bg-transparent"
              />
            </label>
          ))}
        </div>
        <div className="mt-4 text-right text-sm text-gray-600">
          Toplam puan: <b className={Math.abs(total - maxScore) > 0.01 ? 'text-red-600' : 'text-green-700'}>{total}</b> / {maxScore}
        </div>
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
        <Button onClick={save} loading={busy}>
          Kaydet ve İlerle <ChevronRight className="size-4" />
        </Button>
      </div>
    </>
  )
}
