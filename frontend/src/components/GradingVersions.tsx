import { useQuery } from '@tanstack/react-query'
import { api, type AuditLog } from '../api'
import { Spinner } from './ui'

/** Notlandırma kuralı sürümleri: her değişiklik tarihi, yapanı, eski/yeni değeri ve yürürlük notuyla (işlem kaydından). */
export function GradingVersions() {
  const log = useQuery({
    queryKey: ['grading-versions'],
    queryFn: () => api.get<AuditLog[]>(`/audit?action=${encodeURIComponent('Notlandırma yönetmeliği değişti')}`),
  })
  return (
    <section className="mt-6 rounded-2xl border border-gray-200 bg-white">
      <header className="border-b border-gray-100 px-5 py-4">
        <h2 className="font-semibold">Kural Sürümleri</h2>
        <p className="mt-1 text-xs text-gray-500">
          Her değişiklik yürürlük tarihiyle kaydedilir. Kapatılan ya da arşivlenen dönemlerin kuralı o dönemde dondurulur, sonraki değişikliklerden etkilenmez.
        </p>
      </header>
      {!log.data ? (
        <div className="p-5">
          <Spinner />
        </div>
      ) : log.data.length === 0 ? (
        <p className="p-5 text-sm text-gray-500">Henüz değişiklik yapılmamış; geçerli kural varsayılandır.</p>
      ) : (
        <ul className="divide-y divide-gray-100 text-sm">
          {log.data.map((a) => (
            <li key={a.id} className="px-5 py-3">
              <div className="font-semibold">
                {new Date(a.at).toLocaleString('tr-TR', { dateStyle: 'medium', timeStyle: 'short' })} · {a.subject} · {a.userName}
              </div>
              <div className="mt-1 text-gray-600">Önce: {a.oldValue}</div>
              <div className="text-gray-900">Sonra: {a.newValue}</div>
              {a.reason && <div className="mt-1 text-xs text-gray-500">{a.reason}</div>}
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
