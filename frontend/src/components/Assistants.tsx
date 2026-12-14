import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Plus, UserCheck, UserMinus } from 'lucide-react'
import { useState } from 'react'
import { api, type CourseAssistant, type Instructor } from '../api'
import { Alert, Button, errorMessage } from './ui'

/**
 * Yardımcı öğretim elemanları: herkes görür; sorumlu öğretim elemanı araştırma görevlisini onaysız atar ve kaldırır, işlem kayıtlarına yazılır.
 * Dersin öğretim elemanı (owner) yardımcıyı ikinci sorumlu yapabilir ve geri alabilir.
 */
export function Assistants({ courseId, responsible, owner = false, coInstructor = null }: {
  courseId: number
  responsible: boolean
  owner?: boolean
  coInstructor?: { id: number; name: string } | null
}) {
  const qc = useQueryClient()
  const key = ['assistants', courseId]
  const list = useQuery({ queryKey: key, queryFn: () => api.get<CourseAssistant[]>(`/courses/${courseId}/assistants`) })
  const candidates = useQuery({
    queryKey: ['assistant-candidates', courseId],
    queryFn: () => api.get<Instructor[]>(`/courses/${courseId}/assistant-candidates`),
    enabled: responsible,
  })
  const [pick, setPick] = useState('')
  const [note, setNote] = useState('')
  const done = (data: CourseAssistant[]) => {
    setNote('')
    qc.setQueryData(key, data)
    qc.invalidateQueries({ queryKey: ['assistant-candidates', courseId] })
    setPick('')
  }
  const add = useMutation({ mutationFn: () => api.post<CourseAssistant[]>(`/courses/${courseId}/assistants`, { userId: Number(pick), note }), onSuccess: done })
  const lead = useMutation({
    mutationFn: (userId: number | null) => api.put(`/courses/${courseId}/co-instructor`, { instructorId: userId }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: key })
      qc.invalidateQueries({ queryKey: ['assistant-candidates', courseId] })
      qc.invalidateQueries({ queryKey: ['course'] })
      qc.invalidateQueries({ queryKey: ['courses'] })
    },
  })
  const remove = useMutation({ mutationFn: (userId: number) => api.del<CourseAssistant[]>(`/courses/${courseId}/assistants/${userId}`, { note }), onSuccess: done })
  
  return (
    <section id="yardimcilar" className="mt-8 scroll-mt-6 rounded-2xl border border-gray-200 bg-white">
      <header className="flex items-center justify-between border-b border-gray-100 px-5 py-4">
        <h2 className="font-semibold">Yardımcı Öğretim Elemanları</h2>
        <span className="text-sm text-gray-500">Bu derste sınav, puanlama, eşleştirme ve raporlama yapabilirler</span>
      </header>
      <div className="space-y-3 p-5">
        {owner && coInstructor?.name.startsWith('Arş. Gör.') && (
          <div className="flex items-center justify-between rounded-xl border border-amber-200 bg-amber-50 px-4 py-2 text-sm">
            <span><b>{coInstructor.name}</b> <span className="text-gray-600">· dersin ikinci sorumlusu (sizinle aynı yetkide)</span></span>
            <Button variant="secondary" loading={lead.isPending && lead.variables === null} onClick={() => confirm(`${coInstructor.name} ders sorumluluğundan alınsın mı?`) && lead.mutate(null)}>
              <UserMinus className="size-4" /> Sorumluluğu Geri Al
            </Button>
          </div>
        )}
        {list.data?.length === 0 && <p className="text-sm text-gray-500">Bu derse atanmış yardımcı yok.</p>}
        {list.data?.map((a) => (
          <div key={a.userId} className="flex items-center justify-between rounded-xl border border-gray-100 px-4 py-2 text-sm">
            <span>
              <b>{a.fullName}</b>{' '}
              <span className="text-gray-500">· {a.email} · {new Date(a.assignedAt).toLocaleDateString('tr-TR')} tarihinde atandı</span>
            </span>
            <span className="flex gap-2">
            {owner && !coInstructor && (
              <Button variant="secondary" loading={lead.isPending && lead.variables === a.userId} onClick={() => confirm(`${a.fullName} dersin ikinci sorumlusu olsun mu? Sizinle aynı yetkiyi alır.`) && lead.mutate(a.userId)}>
                <UserCheck className="size-4" /> Sorumlu Yap
              </Button>
            )}
            {responsible && (
              <Button variant="secondary" loading={remove.isPending && remove.variables === a.userId} onClick={() => confirm(`${a.fullName} bu dersten kaldırılsın mı?`) && remove.mutate(a.userId)}>
                <UserMinus className="size-4" /> Kaldır
              </Button>
            )}
            </span>
          </div>
        ))}
        {responsible && (
          <input
            value={note}
            onChange={(e) => setNote(e.target.value)}
            maxLength={500}
            placeholder="Gerekçe (isteğe bağlı) — atama ya da kaldırmayla işlem kayıtlarına yazılır"
            aria-label="Gerekçe"
            className="w-full rounded-lg border border-gray-200 bg-gray-50 px-3 py-2 text-sm"
          />
        )}
        {responsible && (
          <div className="flex flex-wrap items-center gap-3 pt-2">
            <select
              value={pick}
              onChange={(e) => setPick(e.target.value)}
              aria-label="Yardımcı olarak atanacak öğretim elemanı"
              className="min-w-64 rounded-lg border border-gray-200 bg-gray-50 px-3 py-2 text-sm"
            >
              <option value="">Bölümünüzden araştırma görevlisi seçin…</option>
              {candidates.data?.map((c) => <option key={c.id} value={c.id}>{c.fullName}</option>)}
            </select>
            <Button disabled={!pick} loading={add.isPending} onClick={() => add.mutate()}>
              <Plus className="size-4" /> Ata
            </Button>
            {candidates.data?.length === 0 && <span className="text-xs text-gray-500">Bölümünüzde atanabilecek araştırma görevlisi yok; sistem yöneticisi hesap açabilir.</span>}
          </div>
        )}
        {(add.isError || remove.isError || lead.isError) && <Alert kind="error">{errorMessage(add.error ?? remove.error ?? lead.error)}</Alert>}
      </div>
    </section>
  )
}
