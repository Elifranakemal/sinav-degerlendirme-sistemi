import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { api, type AssistantRequest, type OpticChange, type OpticSettings } from '../api'
import { Layout } from '../components/Layout'
import { ResetRequests } from '../components/ResetRequests'
import { Alert, Button, Input, Modal, errorMessage } from '../components/ui'
import { opticFields } from './admin/SettingsPanels'

export default function ApprovalsPage() {
  const who = 'bölümünüzdeki öğretim elemanlarının'
  return (
    <Layout crumbs={[{ label: 'Onay Talepleri' }]}>
      <div className="mx-auto max-w-5xl space-y-6">
        <AssistantList />
        <section className="rounded-2xl border border-gray-200 bg-white p-6">
          <h1 className="mb-4 text-[17px]">Şifre Sıfırlama Talepleri</h1>
          <ResetRequests
            hint={`Burada ${who} e-postasına erişemediği için açtığı şifre taleplerini görürsünüz (diğerleri e-postadaki bağlantıyla kendisi sıfırlar). Kullanıcı yeni şifresini talep sırasında belirler; kişiyle teyit edip onayladığınızda bu şifre geçerli olur. Şifreyi siz göremezsiniz.`}
          />
        </section>
      </div>
    </Layout>
  )
}

/** Bölüm başkanı: bölümündeki derslerin yardımcıları (öğretim elemanları onaysız atar); gerekirse gerekçeyle kaldırır. */
function AssistantList() {
  const qc = useQueryClient()
  const list = useQuery({ queryKey: ['assistant-board'], queryFn: () => api.get<AssistantRequest[]>('/courses/assistant-board') })
  const [message, setMessage] = useState<{ kind: 'success' | 'error'; text: string } | null>(null)
  const [notes, setNotes] = useState<Record<string, string>>({})
  const rowKey = (r: AssistantRequest) => `${r.courseId}-${r.userId}`
  const remove = useMutation({
    mutationFn: (r: AssistantRequest) => api.del(`/courses/${r.courseId}/assistants/${r.userId}`, { note: notes[rowKey(r)] ?? '' }),
    onSuccess: () => {
      setMessage({ kind: 'success', text: 'Yardımcı kaldırıldı.' })
      qc.invalidateQueries({ queryKey: ['assistant-board'] })
    },
    onError: (e) => setMessage({ kind: 'error', text: errorMessage(e) }),
  })
  const rows = list.data ?? []
  return (
    <section className="rounded-2xl border border-gray-200 bg-white p-6">
      <h1 className="mb-1 text-[17px]">Ders Yardımcıları</h1>
      <p className="mb-4 text-sm text-gray-600">
        Öğretim elemanları derslerine araştırma görevlisini onay beklemeden atar; atama ve kaldırmalar işlem kayıtlarındadır.
      </p>
      {message && <div className="mb-4"><Alert kind={message.kind}>{message.text}</Alert></div>}
      {rows.length === 0 ? (
        <p className="text-sm text-gray-500">Bölümünüzde atanmış yardımcı yok.</p>
      ) : (
        <table className="w-full text-sm">
          <tbody>
            {rows.map((r) => (
              <tr key={rowKey(r)} className="border-b border-gray-100">
                <td className="px-2 py-2">{r.courseCode} {r.courseName} <span className="text-xs text-gray-500">{r.academicYear}</span></td>
                <td className="px-2 py-2">{r.instructor}</td>
                <td className="px-2 py-2 font-semibold">{r.fullName}</td>
                <td className="px-2 py-2">
                  <div className="flex flex-wrap items-center justify-end gap-2">
                    <input
                      value={notes[rowKey(r)] ?? ''}
                      onChange={(e) => setNotes({ ...notes, [rowKey(r)]: e.target.value })}
                      maxLength={500}
                      placeholder="Gerekçe (isteğe bağlı)"
                      aria-label="Gerekçe"
                      className="w-44 rounded-lg border border-gray-200 bg-white px-2 py-1 text-xs"
                    />
                    <Button className="px-3 py-1" variant="secondary" onClick={() => confirm(`${r.fullName}, ${r.courseCode} dersinden kaldırılsın mı?`) && remove.mutate(r)}>
                      Kaldır
                    </Button>
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  )
}

function range(o: OpticSettings | null, start: keyof OpticSettings, end?: keyof OpticSettings) {
  if (!o) return '—'
  const s = o[start] as number
  if (s < 0) return 'yok'
  return end ? `${s} – ${o[end]}` : `${s} → satır sonu`
}

/** Admin'in önerdiği optik form düzeni; dekan onaylayınca yeni yüklemeler bu düzene göre okunur. */
export function OpticRequests() {
  const qc = useQueryClient()
  const list = useQuery({ queryKey: ['optic-requests'], queryFn: () => api.get<OpticChange[]>('/optic-requests') })
  const [message, setMessage] = useState<{ kind: 'success' | 'error'; text: string } | null>(null)
  const act = useMutation({
    mutationFn: (v: { id: number; action: 'approve' | 'reject' }) => api.post(`/optic-requests/${v.id}/${v.action}`),
    onSuccess: (_, v) => {
      setMessage({ kind: 'success', text: v.action === 'approve' ? 'Optik form şablonu onaylandı ve uygulandı.' : 'Öneri reddedildi; mevcut şablonlar geçerli.' })
      qc.invalidateQueries({ queryKey: ['optic-requests'] })
      qc.invalidateQueries({ queryKey: ['optic'] })
    },
    onError: (e) => setMessage({ kind: 'error', text: errorMessage(e) }),
  })

  return (
    <section className="rounded-2xl border border-gray-200 bg-white p-6">
      <h1 className="mb-4 text-[17px]">Optik Form Değişiklik Talepleri</h1>
      {message && (
        <div className="mb-4">
          <Alert kind={message.kind}>{message.text}</Alert>
        </div>
      )}
      {list.data?.length === 0 && <p className="text-sm text-gray-500">Bekleyen optik form değişikliği yok.</p>}
      {list.data?.map((r) => (
        <div key={r.id} className="space-y-4">
          <p className="text-sm text-gray-600">
            <span className="font-semibold text-gray-900">{r.current ? `"${r.current.name}" şablonunda değişiklik` : `Yeni şablon: "${r.proposed.name}"`}</span>
            {' '}· {r.requestedBy} · {new Date(r.requestedAt).toLocaleString('tr-TR')} — sütun aralıkları 0 tabanlı, uçları dahil.
          </p>
          <table className="w-full text-sm">
            <thead className="text-left">
              <tr className="border-b border-gray-200">
                <th className="px-2 py-2">Alan</th>
                <th className="px-2 py-2">Şu an</th>
                <th className="px-2 py-2">Önerilen</th>
              </tr>
            </thead>
            <tbody>
              {opticFields.map((f) => {
                const now = range(r.current, f.start, f.end)
                const next = range(r.proposed, f.start, f.end)
                return (
                  <tr key={f.label} className={`border-b border-gray-100 ${now !== next ? 'bg-amber-50 font-semibold' : ''}`}>
                    <td className="px-2 py-2">{f.label}</td>
                    <td className="px-2 py-2">{now}</td>
                    <td className="px-2 py-2">{next}</td>
                  </tr>
                )
              })}
              {([
                ['Şablon adı', (o: OpticSettings) => o.name],
                ['İlk satır cevap anahtarı', (o: OpticSettings) => (o.firstLineIsAnswerKey ? 'Evet' : 'Hayır')],
                ['Anahtar satırı numarası', (o: OpticSettings) => o.answerKeyStudentNo ?? 'yok'],
                ['Aktif format', (o: OpticSettings) => (o.isActive ? 'Evet' : 'Hayır')],
                ['Ek alan adı / türü', (o: OpticSettings) => `${o.extraLabel ?? '—'} / ${o.extraKind ?? 'serbest'}`],
              ] as const).map(([label, show]) => {
                const now = r.current ? show(r.current) : '—'
                const next = show(r.proposed)
                return (
                  <tr key={label} className={`border-b border-gray-100 ${now !== next ? 'bg-amber-50 font-semibold' : ''}`}>
                    <td className="px-2 py-2">{label}</td>
                    <td className="px-2 py-2">{now}</td>
                    <td className="px-2 py-2">{next}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
          <div className="flex gap-2">
            <Button onClick={() => act.mutate({ id: r.id, action: 'approve' })} loading={act.isPending}>Onayla</Button>
            <Button variant="secondary" onClick={() => act.mutate({ id: r.id, action: 'reject' })}>Reddet</Button>
          </div>
        </div>
      ))}
    </section>
  )
}

/** Bölüm başkanı kendi bölümüne öğretim elemanı ekler; şifre girilmez, geçici şifre e-postayla gider. */
export function AddInstructorModal({ onClose, onDone }: { onClose: () => void; onDone: (text: string) => void }) {
  const [fullName, setFullName] = useState('')
  const [email, setEmail] = useState('')
  const add = useMutation({
    mutationFn: () => api.post('/courses/instructors', { fullName, email, role: 'Instructor' }),
    onSuccess: () => onDone(`${fullName} eklendi; geçici şifre ${email} adresine gönderildi. İlk girişte kendi şifresini belirleyecek.`),
  })
  return (
    <Modal title="Öğretim Elemanı Ekle" subtitle="Hesap bölümünüze açılır. Geçici şifre kişinin e-postasına gönderilir." onClose={onClose}>
      <form onSubmit={(e) => { e.preventDefault(); add.mutate() }} className="space-y-4">
        <Input label="Ad Soyad" value={fullName} onChange={(e) => setFullName(e.target.value)} required autoFocus />
        <Input label="Kurumsal E-posta" type="email" placeholder="ad.soyad@selcuk.edu.tr" value={email} onChange={(e) => setEmail(e.target.value)} required />
        {add.isError && <Alert kind="error">{errorMessage(add.error)}</Alert>}
        <Button type="submit" loading={add.isPending} className="w-full">Ekle ve E-posta Gönder</Button>
      </form>
    </Modal>
  )
}
