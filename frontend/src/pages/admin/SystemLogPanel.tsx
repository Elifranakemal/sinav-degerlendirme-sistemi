import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api, type RequestLog } from '../../api'
import { Alert, Spinner, errorMessage } from '../../components/ui'
import { Box } from './Box'

/** Sistem günlüğü: API'ye gelen her istek (kim, rol, uç, sonuç, süre, IP). Yalnız admin görür; işlem kayıtlarından ayrıdır. */
export function SystemLogPanel() {
  const [q, setQ] = useState('')
  const [writesOnly, setWritesOnly] = useState(false)
  const params = new URLSearchParams({ q, writesOnly: String(writesOnly) })
  const logs = useQuery({ queryKey: ['request-logs', q, writesOnly], queryFn: () => api.get<RequestLog[]>(`/logs?${params}`) })
  return (
    <Box title="Sistem Günlüğü">
      <p className="-mt-2 mb-4 text-sm text-gray-600">
        Sisteme yapılan her istek: kullanıcı, panel, adres, sonuç kodu, süre, IP ve tarayıcı. İstek içeriği (şifre, not) yazılmaz. En yeni 1000 kayıt; eskisi için aramayı daraltın.
      </p>
      <div className="mb-4 flex flex-wrap items-center gap-3">
        <input
          value={q}
          onChange={(e) => setQ(e.target.value)}
          placeholder="Ara: kişi, adres, IP, POST…"
          aria-label="Günlükte ara"
          className="w-72 rounded-lg border border-gray-200 bg-white px-3 py-2 text-sm"
        />
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={writesOnly} onChange={(e) => setWritesOnly(e.target.checked)} className="size-4 accent-amber-500" />
          Yalnız değişiklik istekleri (GET hariç)
        </label>
      </div>
      {logs.isError && <Alert kind="error">{errorMessage(logs.error)}</Alert>}
      {logs.isLoading ? <Spinner /> : (
        <div className="max-h-[640px] overflow-auto rounded-lg border border-gray-200">
          <table className="w-full text-xs">
            <thead className="sticky top-0 bg-gray-50 text-left text-gray-600">
              <tr>
                <th className="px-2 py-2">Zaman</th>
                <th className="px-2 py-2">Kullanıcı</th>
                <th className="px-2 py-2">Panel</th>
                <th className="px-2 py-2">İstek</th>
                <th className="px-2 py-2">Sonuç</th>
                <th className="px-2 py-2">Süre</th>
                <th className="px-2 py-2">IP</th>
              </tr>
            </thead>
            <tbody>
              {logs.data?.map((l) => (
                <tr key={l.id} className="border-t border-gray-100" title={l.userAgent ?? undefined}>
                  <td className="whitespace-nowrap px-2 py-1.5">{new Date(l.at).toLocaleString('tr-TR')}</td>
                  <td className="px-2 py-1.5">{l.userName ?? <span className="text-gray-400">oturumsuz</span>}</td>
                  <td className="px-2 py-1.5">{l.role ?? '—'}</td>
                  <td className="px-2 py-1.5 font-mono break-all"><b>{l.method}</b> {l.path}</td>
                  <td className={`px-2 py-1.5 font-semibold ${l.status >= 500 ? 'text-red-700' : l.status >= 400 ? 'text-amber-700' : 'text-green-700'}`}>{l.status}</td>
                  <td className="px-2 py-1.5">{l.durationMs} ms</td>
                  <td className="px-2 py-1.5">{l.ip ?? '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </Box>
  )
}
