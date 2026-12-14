import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api, examTypeLabel, examTypes, type AnalysisInboxRow } from '../api'
import { useAuth } from '../auth'
import { Layout } from '../components/Layout'
import { Alert, Spinner, errorMessage } from '../components/ui'

const day = (iso: string) => new Date(iso).toLocaleDateString('tr-TR')

/**
 * Bölüm başkanı / dekan: derslerin analiz durumu. Öğretim elemanlarının gönderdiği analizler, henüz gönderilmeyenler ve açık talepler;
 * analiz talebi bu sayfadan yapılır. Öğrenci düzeyinde bilgi (ad, numara, puan) hiçbir yerde görünmez.
 */
export default function AnalysisInboxPage() {
  const isHead = useAuth().user?.role === 'DepartmentHead'
  const years = useQuery({ queryKey: ['course-years'], queryFn: () => api.get<string[]>('/courses/years') })
  const [year, setYear] = useState<string | null>(null)
  const selected = year ?? years.data?.[0] ?? ''
  const inbox = useQuery({
    queryKey: ['analysis-inbox', selected],
    queryFn: () => api.get<AnalysisInboxRow[]>(`/analysis/inbox?year=${selected}`),
    enabled: selected !== '',
  })
  const qc = useQueryClient()
  const refresh = () => qc.invalidateQueries({ queryKey: ['analysis-inbox'] })
  const request = useMutation({ mutationFn: (courseId: number) => api.post('/analysis/requests', { courseId, type: null, note: null }), onSuccess: refresh })
  const cancel = useMutation({ mutationFn: (id: number) => api.del(`/analysis/requests/${id}`), onSuccess: refresh })
  const [q, setQ] = useState('')
  const [status, setStatus] = useState<'all' | 'sent' | 'unsent'>('all')
  const [order, setOrder] = useState<'course' | 'newest' | 'oldest'>('course')
  const all = inbox.data ?? []
  const missing = all.filter((r) => r.exams.every((e) => !e.sentAt)).length
  // Satırın son gönderim zamanı (gönderilmemişse 0).
  const lastSent = (r: AnalysisInboxRow) => Math.max(0, ...r.exams.map((e) => (e.sentAt ? new Date(e.sentAt).getTime() : 0)))
  const needle = q.trim().toLocaleLowerCase('tr-TR')
  const rows = all
    .filter((r) => `${r.code} ${r.name} ${r.instructor}`.toLocaleLowerCase('tr-TR').includes(needle))
    .filter((r) => status === 'all' || (status === 'sent') === (lastSent(r) > 0))
    .sort((a, b) => {
      if (order === 'course') return 0
      // Gönderilmeyenler tarih sıralamasında hep sonda.
      if (!lastSent(a) || !lastSent(b)) return (lastSent(a) ? 0 : 1) - (lastSent(b) ? 0 : 1)
      return order === 'newest' ? lastSent(b) - lastSent(a) : lastSent(a) - lastSent(b)
    })

  return (
    <Layout crumbs={[{ label: 'Analiz Durumu' }]}>
      <div className="mx-auto max-w-6xl space-y-6">
        <div className="flex flex-wrap items-end justify-between gap-3">
          <div>
            <h1 className="text-2xl font-semibold">Analiz Durumu</h1>
            <p className="mt-1 text-sm text-gray-600">
              Öğretim elemanlarının gönderdiği sınav analizleri.{isHead && ' Analizi eksik bir ders için satırdan analiz isteyebilirsiniz.'} Öğrenci adı, numarası ve puanları gösterilmez.
            </p>
          </div>
          <label className="text-sm font-semibold text-gray-600">
            Akademik yıl
            <select value={selected} onChange={(e) => setYear(e.target.value)} className="ml-2 rounded-lg border border-gray-200 bg-white px-3 py-2">
              {years.data?.map((y) => (
                <option key={y}>{y}</option>
              ))}
            </select>
          </label>
        </div>
        <div className="flex flex-wrap gap-3 text-sm">
          <input
            type="search"
            value={q}
            onChange={(e) => setQ(e.target.value)}
            placeholder="Ders kodu, ders adı veya öğretim elemanı ara…"
            className="min-w-64 flex-1 rounded-lg border border-gray-200 bg-white px-3 py-2"
          />
          <select value={status} onChange={(e) => setStatus(e.target.value as typeof status)} className="rounded-lg border border-gray-200 bg-white px-3 py-2">
            <option value="all">Tümü</option>
            <option value="sent">Gönderilenler</option>
            <option value="unsent">Gönderilmeyenler</option>
          </select>
          <select value={order} onChange={(e) => setOrder(e.target.value as typeof order)} className="rounded-lg border border-gray-200 bg-white px-3 py-2">
            <option value="course">Sıralama: Ders</option>
            <option value="newest">Gönderim: en yeni önce</option>
            <option value="oldest">Gönderim: en eski önce</option>
          </select>
        </div>
        {inbox.isError && <Alert kind="error">{errorMessage(inbox.error)}</Alert>}
        {inbox.isLoading && <Spinner />}
        {inbox.data && (
          <section className="rounded-2xl border border-gray-200 bg-white">
            <header className="flex items-center justify-between border-b border-gray-100 px-5 py-4">
              <h2 className="font-semibold">{selected} dersleri</h2>
              <span className="text-sm text-gray-500">
                {rows.length}/{all.length} ders · {missing} dersin analizi henüz gelmedi
              </span>
            </header>
            {rows.length === 0 ? (
              <p className="py-8 text-center text-sm text-gray-500">{all.length === 0 ? 'Bu yılda onaylı ders yok.' : 'Aramaya uyan ders yok.'}</p>
            ) : (
              <div className="overflow-x-auto">
                <table className="w-full text-sm">
                  <thead className="bg-brand-soft text-left">
                    <tr>
                      <th className="px-4 py-2.5">Ders</th>
                      <th className="px-4 py-2.5">Öğretim elemanı</th>
                      {examTypes.map((t) => (
                        <th key={t} className="px-4 py-2.5">
                          {examTypeLabel[t]}
                        </th>
                      ))}
                      <th className="px-4 py-2.5">Talep</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-gray-100">
                    {rows.map((r) => (
                      <tr key={r.courseId}>
                        <td className="px-4 py-2.5">
                          <span className="font-semibold text-brand-dark">
                            {r.code} {r.name}
                          </span>
                        </td>
                        <td className="px-4 py-2.5 text-gray-600">{r.instructor}</td>
                        {examTypes.map((t) => {
                          const e = r.exams.filter((x) => x.type === t && x.isCompleted).at(-1)
                          return (
                            <td key={t} className="px-4 py-2.5">
                              {!e ? (
                                <span className="text-gray-400">—</span>
                              ) : e.sentAt ? (
                                <Link to={`/sinavlar/${e.examId}/rapor`} className="text-green-700 hover:underline" title={e.sentNote ?? ''}>
                                  Gönderildi · {day(e.sentAt)}
                                </Link>
                              ) : (
                                <span className="text-amber-700">Gönderilmedi</span>
                              )}
                            </td>
                          )
                        })}
                        <td className="px-4 py-2.5">
                          {r.openRequests.length > 0 ? (
                            <span className="rounded-full bg-amber-100 px-2 py-0.5 text-xs text-amber-800" title={r.openRequests.map((x) => x.note ?? '').join(' · ')}>
                              {r.openRequests.length} açık talep
                            </span>
                          ) : isHead ? (
                            <button className="text-brand-dark hover:underline" onClick={() => request.mutate(r.courseId)} disabled={request.isPending}>
                              Analiz iste
                            </button>
                          ) : (
                            <span className="text-gray-400">—</span>
                          )}
                          {isHead && r.openRequests.length > 0 && (
                            <button className="ml-2 text-xs text-gray-500 hover:underline" onClick={() => cancel.mutate(r.openRequests[0].id)} disabled={cancel.isPending}>
                              geri çek
                            </button>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>
        )}
      </div>
    </Layout>
  )
}
