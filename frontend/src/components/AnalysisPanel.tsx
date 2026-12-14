import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Send } from 'lucide-react'
import { useState } from 'react'
import { api, examTypeLabel, examTypes, type AnalysisInboxRow, type ExamType } from '../api'
import { useAuth } from '../auth'
import { Alert, Button, errorMessage } from './ui'

const day = (iso: string) => new Date(iso).toLocaleDateString('tr-TR')

/**
 * Ders sayfasında analiz gönderme: öğretim elemanı/yardımcı analizi bölüm başkanına gönderir; bölüm başkanı eksik analizi ister.
 * Açık talepler herkese (öğretim elemanı, yardımcı, başkan, dekan) görünür.
 */
export function AnalysisPanel({ courseId, canEdit }: { courseId: number; canEdit: boolean }) {
  const qc = useQueryClient()
  const role = useAuth().user?.role
  const q = useQuery({ queryKey: ['analysis-course', courseId], queryFn: () => api.get<AnalysisInboxRow>(`/analysis/courses/${courseId}`) })
  const [note, setNote] = useState('')
  const [type, setType] = useState<ExamType | ''>('')
  const [msg, setMsg] = useState<{ kind: 'success' | 'error'; text: string } | null>(null)
  const done = (text: string) => {
    setMsg({ kind: 'success', text })
    setNote('')
    qc.invalidateQueries({ queryKey: ['analysis-course', courseId] })
    qc.invalidateQueries({ queryKey: ['analysis-inbox'] })
    qc.invalidateQueries({ queryKey: ['audit'] })
  }
  const fail = (e: unknown) => setMsg({ kind: 'error', text: errorMessage(e) })
  const send = useMutation({
    mutationFn: (examId: number) => api.post(`/analysis/exams/${examId}/send`, { note }),
    onSuccess: () => done('Analiz bölüm başkanına gönderildi.'),
    onError: fail,
  })
  const request = useMutation({
    mutationFn: () => api.post('/analysis/requests', { courseId, type: type || null, note }),
    onSuccess: () => done('Analiz talebi öğretim elemanına iletildi.'),
    onError: fail,
  })
  const cancel = useMutation({ mutationFn: (id: number) => api.del(`/analysis/requests/${id}`), onSuccess: () => done('Talep geri çekildi.'), onError: fail })
  const a = q.data
  if (!a) return null
  // Tekrar girişlerde analizde en son tamamlanan kullanılır: tür başına yalnız o gösterilir.
  const exams = examTypes.flatMap((t) => a.exams.filter((e) => e.type === t && e.isCompleted).slice(-1))
  const isHead = role === 'DepartmentHead'
  // Öğretim elemanına/yardımcıya sade görünüm: gönderilecek bir şey ya da açık talep yoksa panel hiç görünmez.
  if (!isHead && exams.length === 0 && a.openRequests.length === 0) return null

  return (
    <section className="mt-8 rounded-2xl border border-gray-200 bg-white" id="analiz-gonder">
      <header className="flex items-center justify-between border-b border-gray-100 px-5 py-4">
        <h2 className="font-semibold">Analiz Gönderme</h2>
        <span className="text-sm text-gray-500">{isHead ? 'Dersin analizi ve talepler' : 'Analizinizi bölüm başkanına iletin'}</span>
      </header>
      <div className="space-y-4 px-5 py-4 text-sm">
        {a.openRequests.map((r) => (
          <Alert key={r.id} kind="warn">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <span>
                <b>{r.requestedBy}</b> {day(r.requestedAt)} tarihinde {r.type ? <b>{examTypeLabel[r.type]}</b> : 'bu dersin'} analizini talep etti
                {r.note ? <>: “{r.note}”</> : '.'}
              </span>
              {isHead && (
                <Button variant="secondary" onClick={() => cancel.mutate(r.id)} loading={cancel.isPending}>
                  Talebi geri çek
                </Button>
              )}
            </div>
          </Alert>
        ))}
        {exams.length > 0 && (
          <ul className="divide-y divide-gray-100">
            {exams.map((e) => (
              <li key={e.examId} className="flex flex-wrap items-center justify-between gap-3 py-2.5">
                <span>
                  <b>{examTypeLabel[e.type]}</b>{' '}
                  {e.sentAt ? <span className="text-green-700">· {day(e.sentAt)} tarihinde gönderildi{e.sentNote ? ` (“${e.sentNote}”)` : ''}</span> : <span className="text-amber-700">· henüz gönderilmedi</span>}
                  {!e.hasNote && !e.sentAt && <span className="ml-2 text-xs text-gray-500">(önce sınav değerlendirmesini ve iyileştirme planını yazın)</span>}
                </span>
                {canEdit && (
                  <Button onClick={() => send.mutate(e.examId)} loading={send.isPending} disabled={!e.hasNote}>
                    <Send className="size-4" /> {e.sentAt ? 'Yeniden Gönder' : 'Analizi Gönder'}
                  </Button>
                )}
              </li>
            ))}
          </ul>
        )}
        {(canEdit || isHead) && (
          <div className="flex flex-wrap items-end gap-3">
            {isHead && (
              <label className="text-xs font-semibold text-gray-600">
                Sınav
                <select value={type} onChange={(e) => setType(e.target.value as ExamType | '')} className="mt-1 block rounded-lg border border-gray-200 bg-white px-3 py-2 text-sm font-normal">
                  <option value="">Herhangi biri</option>
                  {examTypes.map((t) => (
                    <option key={t} value={t}>
                      {examTypeLabel[t]}
                    </option>
                  ))}
                </select>
              </label>
            )}
            <label className="min-w-64 flex-1 text-xs font-semibold text-gray-600">
              {isHead ? 'Talep notu (isteğe bağlı)' : 'Bölüm başkanına not (isteğe bağlı)'}
              <input value={note} onChange={(e) => setNote(e.target.value)} maxLength={500} className="mt-1 block w-full rounded-lg border border-gray-200 px-3 py-2 text-sm font-normal" />
            </label>
            {isHead && (
              <Button onClick={() => request.mutate()} loading={request.isPending}>
                Analiz İste
              </Button>
            )}
          </div>
        )}
        {msg && <Alert kind={msg.kind}>{msg.text}</Alert>}
      </div>
    </section>
  )
}
