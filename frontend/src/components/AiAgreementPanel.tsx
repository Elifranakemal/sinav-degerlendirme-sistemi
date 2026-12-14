import { useQuery } from '@tanstack/react-query'
import { api, examTypeLabel, type AiAgreement, type AiAgreementRow } from '../api'
import { fmt } from './ui'

const pct = (n: number, of: number) => (of === 0 ? '—' : `%${fmt((n / of) * 100)}`)

/**
 * Yapay zekâ ÖÇ önerisinin isabeti: tamamlanmış sınavlarda son öneri ile öğretim elemanının kaydettiği eşleşme.
 * Henüz karşılaştırılacak öneri yoksa hiç görünmez.
 */
export function AiAgreementPanel({ courseId }: { courseId: number }) {
  const data = useQuery({ queryKey: ['ai-agreement', courseId], queryFn: () => api.get<AiAgreement>(`/courses/${courseId}/ai-agreement`) }).data
  if (!data || data.total.questions === 0) return null

  const row = (label: string, r: AiAgreementRow, strong = false) => (
    <tr key={label} className={`border-t border-gray-100 ${strong ? 'font-semibold' : ''}`}>
      <td className="px-4 py-2.5">{label}</td>
      <td className="px-4 py-2.5">{r.questions}</td>
      <td className="px-4 py-2.5">{r.primaryHits} ({pct(r.primaryHits, r.questions)})</td>
      <td className="px-4 py-2.5">{r.exactMatches} ({pct(r.exactMatches, r.questions)})</td>
      <td className="px-4 py-2.5">{r.kappa === null ? '—' : fmt(r.kappa, 2)}</td>
    </tr>
  )

  return (
    <section className="mt-8 rounded-2xl border border-gray-200 bg-white">
      <header className="border-b border-gray-100 px-5 py-4">
        <h2 className="font-semibold">Yapay Zekâ Önerisi İsabeti</h2>
        <p className="mt-1 text-xs text-gray-500">
          Tamamlanmış sınavlarda yapay zekânın son ÖÇ önerisi ile öğretim elemanının kaydettiği eşleşme. Birincil isabet: önerilen birincil ÖÇ hocanın seçtikleri
          arasında. Tam eşleşme: önerilen ÖÇ'ler hocanınkilerle birebir aynı. κ: her soru–ÖÇ çifti için "bağlı mı" kararlarının şans düzeltilmiş uyumu (1 tam
          uyum, 0 şans düzeyi). Model: {data.models.join(', ')}
        </p>
      </header>
      <div className="overflow-x-auto">
        <table className="w-full text-sm">
          <thead className="bg-brand-soft text-left">
            <tr>
              {['Sınav', 'Soru', 'Birincil isabet', 'Tam eşleşme', 'Cohen κ'].map((h) => (
                <th key={h} className="px-4 py-3">{h}</th>
              ))}
            </tr>
          </thead>
          <tbody>
            {data.exams.map((r) => row(r.type ? examTypeLabel[r.type] : '-', r))}
            {data.exams.length > 1 && row('Toplam', data.total, true)}
          </tbody>
        </table>
      </div>
    </section>
  )
}
