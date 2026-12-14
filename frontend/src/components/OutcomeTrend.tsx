import { useQuery } from '@tanstack/react-query'
import { api, type OutcomeComparison } from '../api'
import { Alert, fmt } from './ui'

/** Yıllar arası ÖÇ başarısı (hedefi sağlayan öğrenci oranı); tanımı değişen çıktılar uyarıyla belirtilir. En az iki yıl yoksa görünmez. */
export function OutcomeTrend({ courseId }: { courseId: number }) {
  const q = useQuery({ queryKey: ['outcome-comparison', courseId], queryFn: () => api.get<OutcomeComparison>(`/courses/${courseId}/outcome-comparison`) })
  const d = q.data
  if (!d || d.years.length < 2) return null
  return (
    <section className="mt-8 rounded-2xl border border-gray-200 bg-white">
      <header className="flex items-center justify-between border-b border-gray-100 px-5 py-4">
        <h2 className="font-semibold">Yıllar Arası Öğrenme Çıktısı Karşılaştırması</h2>
        <span className="text-sm text-gray-500">Hedefi sağlayan öğrenci oranı (dönem sonu)</span>
      </header>
      {d.changes.length > 0 && (
        <div className="px-5 pt-4">
          <Alert kind="warn">
            <p className="font-medium">Çıktı tanımları yıllar arasında değişmiş; ilgili yılların başarıları doğrudan karşılaştırılamayabilir:</p>
            <ul className="mt-1 list-disc pl-5">{d.changes.map((c) => <li key={c}>{c}</li>)}</ul>
          </Alert>
        </div>
      )}
      <div className="overflow-x-auto">
        <table className="w-full text-sm">
          <thead className="bg-brand-soft text-left">
            <tr>
              <th className="px-4 py-2">ÖÇ</th>
              {d.years.map((y) => <th key={y} className="px-4 py-2 text-center">{y}</th>)}
            </tr>
          </thead>
          <tbody>
            {d.outcomes.map((o) => (
              <tr key={o.description} className="border-t border-gray-100">
                <td className="px-4 py-2">{o.description}</td>
                {d.years.map((y) => {
                  const r = o.years.find((x) => x.academicYear === y)
                  return (
                    <td key={y} className="px-4 py-2 text-center" title={r ? `ÖÇ${r.orderNo}` : 'Bu yılda yok'}>
                      {!r ? <span className="text-gray-300">—</span> : r.rate === null ? <span className="text-gray-400">Ölçülmedi</span>
                        : <span className={r.targetMet ? 'text-green-700' : 'text-red-600'}>%{fmt(r.rate)}</span>}
                    </td>
                  )
                })}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  )
}
