import { useQuery } from '@tanstack/react-query'
import { Award, CheckCircle2, XCircle } from 'lucide-react'
import { useState } from 'react'
import { api, type MudekReport, type Overview } from '../api'
import { useAuth } from '../auth'
import { CourseLink } from '../components/CourseLink'
import { Layout } from '../components/Layout'
import { Spinner, StatTile, fmt } from '../components/ui'
import { ReportDownloads } from '../components/ReportDownloads'
import { rateColor } from './ReportPage'

/** MÜDEK: program çıktısı (PÇ) başarısı. Ders ÖÇ sonuçları Bologna'daki ÖÇ×PÇ ilişkisiyle PÇ'ye taşınır; öğrenci kimliği içermez. */
export default function MudekPage() {
  const { user } = useAuth()
  const years = useQuery({ queryKey: ['years'], queryFn: () => api.get<string[]>('/courses/years') })
  const [pickedYear, setYear] = useState<string | null>(null)
  const [department, setDepartment] = useState<number | ''>('')
  const year = pickedYear ?? years.data?.[0] ?? ''
  const isHead = user?.role === 'DepartmentHead'
  // Bölüm listesi için genel bakış yanıtı kullanılır (dekan: fakültesinin bölümleri, admin: hepsi).
  const depts = useQuery({
    queryKey: ['overview', year, ''],
    queryFn: () => api.get<Overview>(`/overview?year=${encodeURIComponent(year)}`),
    enabled: year !== '' && !isHead,
  })
  const query = `year=${encodeURIComponent(year)}${isHead || department === '' ? '' : `&departmentId=${department}`}`
  const data = useQuery({
    queryKey: ['mudek', year, department],
    queryFn: () => api.get<MudekReport>(`/mudek?${query}`),
    enabled: year !== '' && (isHead || department !== ''),
    placeholderData: (prev) => prev,
  })
  const r = data.data
  const met = r?.programOutcomes.filter((p) => p.targetMet === true).length ?? 0
  const missed = r?.programOutcomes.filter((p) => p.targetMet === false).length ?? 0

  return (
    <Layout crumbs={[{ label: 'MÜDEK Raporu' }]}>
      <div className="mb-6 flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="text-2xl font-semibold">{r?.department ?? 'MÜDEK Raporu'}</h1>
          <p className="text-sm text-gray-500">Program çıktılarının başarısı · ders öğrenme çıktılarının Bologna'daki ÖÇ×PÇ ilişkisiyle toplanması</p>
        </div>
        <div className="flex flex-wrap gap-3">
          <select value={year} onChange={(e) => setYear(e.target.value)} className="rounded-lg border border-gray-200 bg-white px-3 py-2 text-sm">
            {years.data?.map((y) => <option key={y}>{y}</option>)}
          </select>
          {!isHead && (
            <select value={department} onChange={(e) => setDepartment(e.target.value ? Number(e.target.value) : '')} className="rounded-lg border border-gray-200 bg-white px-3 py-2 text-sm">
              <option value="">Bölüm seçin</option>
              {depts.data?.departments.map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
            </select>
          )}
          {r && <ReportDownloads path="mudek" name={`mudek-${year}`} query={query} />}
        </div>
      </div>

      {!isHead && department === '' ? (
        <p className="rounded-2xl border border-dashed border-gray-300 bg-white py-10 text-center text-sm text-gray-500">Raporu görmek için bir bölüm seçin.</p>
      ) : !r ? (
        <Spinner />
      ) : (
        <div className="space-y-6">
          <div className="grid grid-cols-2 gap-3 md:grid-cols-4">
            <StatTile label="Program Çıktısı" value={r.programOutcomes.length} icon={<Award className="size-4 text-blue-500" />} tone="bg-blue-50" />
            <StatTile label={`Hedef sağlandı (%${r.target})`} value={met} icon={<CheckCircle2 className="size-4 text-emerald-500" />} tone="bg-emerald-50" />
            <StatTile label="Hedef sağlanmadı" value={missed} icon={<XCircle className="size-4 text-rose-500" />} tone="bg-rose-50" />
            <StatTile label="Değerlendirilen ders" value={`${r.evaluatedCourseCount}/${r.courseCount}`} icon={<Award className="size-4 text-amber-500" />} tone="bg-amber-50" />
          </div>

          {r.warnings.length > 0 && (
            <ul className="space-y-1 rounded-2xl border border-amber-200 bg-amber-50 px-5 py-3 text-sm text-amber-900">
              {r.warnings.map((w) => <li key={w}>{w}</li>)}
            </ul>
          )}

          <section className="overflow-x-auto rounded-2xl border border-gray-200 bg-white">
            <header className="border-b border-gray-100 px-5 py-4 font-semibold">
              Program Çıktıları <span className="ml-2 text-sm font-normal text-gray-500">Katkı veren dersleri görmek için satıra tıklayın.</span>
            </header>
            <table className="w-full text-sm">
              <thead className="bg-gray-50 text-left">
                <tr>{['PÇ', 'Program Çıktısı', 'Ölçülen ÖÇ', 'Başarı', 'Durum'].map((h) => <th key={h} className="px-4 py-2">{h}</th>)}</tr>
              </thead>
              {r.programOutcomes.map((p) => (
                <tbody key={p.no} className="group border-t border-gray-100">
                  <tr className="cursor-pointer align-top hover:bg-gray-50" onClick={(e) => e.currentTarget.nextElementSibling?.classList.toggle('hidden')}>
                    <td className="px-4 py-2 font-semibold whitespace-nowrap">PÇ{p.no}</td>
                    <td className="px-4 py-2">{p.description}</td>
                    <td className="px-4 py-2 whitespace-nowrap">{p.measuredCount}/{p.contributions.length}</td>
                    <td className="px-4 py-2 whitespace-nowrap">
                      {p.rate === null ? '—' : <span className="font-semibold" style={{ color: rateColor(p.rate) }}>%{fmt(p.rate)}</span>}
                    </td>
                    <td className="px-4 py-2 whitespace-nowrap">
                      {p.targetMet === null ? <span className="text-gray-400">Ölçülmedi</span> : p.targetMet ? <span className="font-semibold text-emerald-600">Sağlandı</span> : <span className="font-semibold text-rose-600">Sağlanmadı</span>}
                    </td>
                  </tr>
                  <tr className="hidden bg-gray-50">
                    <td />
                    <td colSpan={4} className="px-4 py-3">
                      {p.contributions.length === 0 ? (
                        <span className="text-gray-500">Bu çıktıya katkı veren ders yok.</span>
                      ) : (
                        <table className="w-full text-xs">
                          <tbody>
                            {p.contributions.map((x) => (
                              <tr key={`${x.courseId}-${x.outcomeNo}`} className="border-t border-gray-200 first:border-0">
                                <td className="py-1 pr-3 whitespace-nowrap">
                                  <CourseLink id={x.courseId} className="font-semibold hover:underline">{x.courseCode} {x.courseName}</CourseLink>
                                </td>
                                <td className="py-1 pr-3"><b>ÖÇ{x.outcomeNo}</b> {x.outcomeDescription}</td>
                                <td className="py-1 whitespace-nowrap">{x.achievedRate === null ? 'Ölçülmedi' : `%${fmt(x.achievedRate)} (${x.measuredCount} öğrenci)`}</td>
                              </tr>
                            ))}
                          </tbody>
                        </table>
                      )}
                    </td>
                  </tr>
                </tbody>
              ))}
            </table>
          </section>
          <p className="text-xs text-gray-500">
            PÇ başarısı, ona katkı veren ve ölçülen ÖÇ'lerin "hedef eşiğini sağlayan öğrenci oranı" ortalamasıdır (her ÖÇ eşit ağırlıkta). Final ya da bütünleme sonucu olmayan dersler hesaba girmez.
          </p>
        </div>
      )}
    </Layout>
  )
}
