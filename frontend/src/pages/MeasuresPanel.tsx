import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Plus, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { api, type Measure, type MeasureStatus, type OutcomeStat } from '../api'
import { Alert, Button, errorMessage, fmt } from '../components/ui'

/**
 * Kararlaştırılan iyileştirme önlemleri (MÜDEK): her önlem metin, hedeflenen öğrenme çıktısı ve durumdan oluşur.
 * Etki elle girilmez; hedef çıktının bu yıldaki başarısı ile aynı dersin sonraki ilk ölçülen yılındaki başarısı yan yana gösterilir.
 */
export function MeasuresPanel({ examId, canEdit, outcomes }: { examId: number; canEdit: boolean; outcomes: OutcomeStat[] }) {
  const qc = useQueryClient()
  const key = ['measures', examId]
  const list = useQuery({ queryKey: key, queryFn: () => api.get<Measure[]>(`/exams/${examId}/measures`) })
  const [text, setText] = useState('')
  const [outcomeId, setOutcomeId] = useState('')
  const done = (data: Measure[]) => qc.setQueryData(key, data)
  const add = useMutation({
    mutationFn: () => api.post<Measure[]>(`/exams/${examId}/measures`, { text, outcomeId: outcomeId ? Number(outcomeId) : null }),
    onSuccess: (d) => {
      done(d)
      setText('')
      setOutcomeId('')
    },
  })
  const setStatus = useMutation({
    mutationFn: (v: { m: Measure; status: MeasureStatus }) => api.put<Measure[]>(`/exams/${examId}/measures/${v.m.id}`, { text: v.m.text, outcomeId: v.m.outcomeId, status: v.status }),
    onSuccess: done,
  })
  const remove = useMutation({ mutationFn: (id: number) => api.del<Measure[]>(`/exams/${examId}/measures/${id}`), onSuccess: done })
  const rows = list.data ?? []
  if (!canEdit && rows.length === 0) return null

  const effect = (m: Measure) => {
    if (m.outcomeNo === null) return <span className="text-gray-400">Çıktı seçilmedi</span>
    if (m.before === null) return <span className="text-gray-400">ÖÇ{m.outcomeNo}: bu yıl ölçülmedi</span>
    if (m.after === null || !m.afterYear) return <span className="text-gray-500">ÖÇ{m.outcomeNo}: %{fmt(m.before)} → sonraki yıl henüz ölçülmedi</span>
    const d = Math.round((m.after - m.before) * 10) / 10
    return (
      <span>
        ÖÇ{m.outcomeNo}: %{fmt(m.before)} → %{fmt(m.after)} ({m.afterYear}){' '}
        <b className={d > 0 ? 'text-green-600' : d < 0 ? 'text-red-600' : 'text-gray-500'}>
          {d > 0 ? '▲' : d < 0 ? '▼' : '='} {fmt(Math.abs(d))}
        </b>
      </span>
    )
  }

  return (
    <section className="rounded-xl border border-emerald-200 bg-emerald-50/30 p-4">
      <h3 className="text-sm font-semibold">Alınan iyileştirme önlemleri</h3>
      <p className="mb-3 text-xs text-gray-600">Önlemi hedeflediği öğrenme çıktısıyla kaydedin; sonraki yıllarda o çıktının başarısındaki değişim burada otomatik görünür.</p>
      {rows.length === 0 && <p className="mb-3 text-sm text-gray-500">Henüz önlem kaydedilmedi.</p>}
      <ul className="space-y-2">
        {rows.map((m) => (
          <li key={m.id} className="flex flex-wrap items-start justify-between gap-3 rounded-lg bg-white px-3 py-2 text-sm">
            <div className="min-w-0 flex-1">
              <div>{m.text}</div>
              <div className="mt-1 text-xs text-gray-600">{effect(m)}</div>
            </div>
            {canEdit ? (
              <div className="no-print flex shrink-0 items-center gap-2">
                <select
                  value={m.status}
                  onChange={(e) => setStatus.mutate({ m, status: e.target.value as MeasureStatus })}
                  aria-label="Önlem durumu"
                  className="rounded-lg border border-gray-200 bg-white px-2 py-1 text-xs"
                >
                  <option value="Planned">Planlandı</option>
                  <option value="Applied">Uygulandı</option>
                </select>
                <button onClick={() => confirm('Önlem silinsin mi?') && remove.mutate(m.id)} className="text-gray-400 hover:text-red-600" aria-label="Önlemi sil">
                  <Trash2 className="size-4" />
                </button>
              </div>
            ) : (
              <span className="shrink-0 rounded-full bg-gray-100 px-2 py-0.5 text-xs">{m.status === 'Applied' ? 'Uygulandı' : 'Planlandı'}</span>
            )}
          </li>
        ))}
      </ul>
      {canEdit && (
        <div className="no-print mt-3 flex flex-wrap items-end gap-2">
          <input
            value={text}
            onChange={(e) => setText(e.target.value)}
            maxLength={600}
            placeholder="Önlem (ör. 2. soru konusu ek derste yeniden anlatılacak)"
            aria-label="Önlem metni"
            className="min-w-64 flex-1 rounded-lg border border-gray-200 bg-white px-3 py-2 text-sm"
          />
          <select value={outcomeId} onChange={(e) => setOutcomeId(e.target.value)} aria-label="Hedef öğrenme çıktısı" className="rounded-lg border border-gray-200 bg-white px-2 py-2 text-sm">
            <option value="">Hedef çıktı (isteğe bağlı)</option>
            {outcomes.map((o) => (
              <option key={o.id} value={o.id}>
                ÖÇ{o.orderNo} · {o.description.slice(0, 50)}
              </option>
            ))}
          </select>
          <Button onClick={() => add.mutate()} loading={add.isPending} disabled={!text.trim()}>
            <Plus className="size-4" /> Ekle
          </Button>
        </div>
      )}
      {(add.isError || setStatus.isError || remove.isError) && (
        <div className="mt-2">
          <Alert kind="error">{errorMessage(add.error ?? setStatus.error ?? remove.error)}</Alert>
        </div>
      )}
    </section>
  )
}
