import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { api, roleLabel, type ResetRequest, type ResetStatus } from '../api'
import { Alert, Button, errorMessage } from './ui'

/** Şifre sıfırlama talepleri: bölüm başkanı (öğretim elemanları), dekan (bölüm başkanları), admin (tümü). */
export function ResetRequests({ hint }: { hint: string }) {
  const qc = useQueryClient()
  const [status, setStatus] = useState<ResetStatus>('Pending')
  const list = useQuery({ queryKey: ['resets', status], queryFn: () => api.get<ResetRequest[]>(`/auth/password-resets?status=${status}`) })
  const [message, setMessage] = useState<{ kind: 'success' | 'error'; text: string } | null>(null)
  const act = useMutation({
    mutationFn: (v: { id: number; action: 'approve' | 'reject' }) => api.post(`/auth/password-resets/${v.id}/${v.action}`),
    onSuccess: (_, v) => {
      setMessage({ kind: 'success', text: v.action === 'approve' ? 'Talep onaylandı; kullanıcı belirlediği yeni şifreyle giriş yapabilir.' : 'Talep reddedildi.' })
      qc.invalidateQueries({ queryKey: ['resets'] })
    },
    onError: (e) => setMessage({ kind: 'error', text: errorMessage(e) }),
  })

  return (
    <>
      <div className="mb-4 flex gap-2">
        {(
          [
            ['Pending', 'Bekleyenler'],
            ['Approved', 'Onaylananlar'],
            ['Rejected', 'Reddedilenler'],
          ] as const
        ).map(([s, label]) => (
          <Button key={s} variant={status === s ? 'primary' : 'secondary'} onClick={() => setStatus(s)}>
            {label}
          </Button>
        ))}
      </div>
      {status === 'Pending' && (
        <div className="mb-4">
          <Alert kind="info">Onaylamadan önce talebi kişinin kendisinin açtığını yüz yüze ya da telefonla teyit edin; onaylanan şifreyi talebi açan kişi belirlemiştir.
            Aynı hesap için birden çok talep görürseniz yalnız kişinin teyit ettiğini onaylayın (onaylanınca diğerleri düşer). Talepler 3 gün sonra kendiliğinden geçersiz olur.</Alert>
        </div>
      )}
      {message && (
        <div className="mb-4">
          <Alert kind={message.kind}>{message.text}</Alert>
        </div>
      )}
      <div className="overflow-x-auto">
        <table className="w-full text-sm">
          <thead className="text-left">
            <tr className="border-b border-gray-200">
              {['Ad Soyad', 'E-posta', 'Rol / Bölüm', 'Tarih / IP', status === 'Pending' ? 'İşlem' : 'Sonuçlandıran'].map((h) => (
                <th key={h} className="px-2 py-3">{h}</th>
              ))}
            </tr>
          </thead>
          <tbody>
            {list.data?.length === 0 && (
              <tr>
                <td colSpan={5} className="py-6 text-center text-gray-500">Bu filtrede talep bulunamadı.</td>
              </tr>
            )}
            {list.data?.map((r) => (
              <tr key={r.id} className="border-b border-gray-100">
                <td className="px-2 py-3 font-semibold">{r.fullName}</td>
                <td className="px-2 py-3">{r.email}</td>
                <td className="px-2 py-3">
                  {roleLabel[r.role]}
                  {r.departmentName && <span className="text-gray-500"> · {r.departmentName}</span>}
                </td>
                <td className="px-2 py-3">
                  {new Date(r.createdAt).toLocaleString('tr-TR')}
                  {r.requestIp && <span className="block font-mono text-xs text-gray-500">IP {r.requestIp}</span>}
                </td>
                <td className="px-2 py-3">
                  {r.status === 'Pending' ? (
                    <div className="flex gap-2">
                      <Button className="px-3 py-1" onClick={() => act.mutate({ id: r.id, action: 'approve' })}>Onayla</Button>
                      <Button variant="secondary" className="px-3 py-1" onClick={() => act.mutate({ id: r.id, action: 'reject' })}>Reddet</Button>
                    </div>
                  ) : (
                    <span className="text-gray-600">{r.resolvedBy ?? '-'}{r.resolvedAt && ` · ${new Date(r.resolvedAt).toLocaleDateString('tr-TR')}`}</span>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <div className="mt-6">
        <Alert kind="info">{hint}</Alert>
      </div>
    </>
  )
}
