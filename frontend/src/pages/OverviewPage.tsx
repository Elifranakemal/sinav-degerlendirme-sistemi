import { useQuery } from '@tanstack/react-query'
import { BookOpen, CheckCircle2, Download, GraduationCap, TrendingUp, Users } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api, download, examTypeLabel, type Overview } from '../api'
import { useAuth } from '../auth'
import { CourseLink } from '../components/CourseLink'
import { Layout } from '../components/Layout'
import { Button, Spinner, StatTile, fmt } from '../components/ui'
import { ReportDownloads } from '../components/ReportDownloads'
import { rateColor } from './ReportPage'

/** Dekan ve bölüm başkanı için salt okunur kapsam özeti. */
export default function OverviewPage() {
  const { user } = useAuth()
  const years = useQuery({ queryKey: ['years'], queryFn: () => api.get<string[]>('/courses/years') })
  const [pickedYear, setYear] = useState<string | null>(null)
  const [department, setDepartment] = useState<number | ''>('')
  const year = pickedYear ?? years.data?.[0] ?? ''
  const data = useQuery({
    queryKey: ['overview', year, department],
    queryFn: () => api.get<Overview>(`/overview?year=${encodeURIComponent(year)}${department ? `&departmentId=${department}` : ''}`),
    enabled: year !== '',
    placeholderData: (prev) => prev, // bölüm/yıl değişirken sayfa boşalmasın
  })

  const o = data.data
  const depts = o?.departments.filter((d) => department === '' || d.id === department) ?? []
  const sum = (f: (d: (typeof depts)[number]) => number) => depts.reduce((a, d) => a + f(d), 0)
  // Dekan/admin dersleri bölüm bölüm görür: ortak dersler (ör. TÜRK DİLİ) her bölümde ayrı derstir, hocası farklı olabilir.
  const pickFirst = user?.role !== 'DepartmentHead' && department === '' && (o?.departments.length ?? 0) > 1

  return (
    <Layout crumbs={[{ label: 'Genel Bakış' }]}>
      <div className="mb-6 flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="text-2xl font-semibold">{o?.scope ?? ' '}</h1>
          <p className="text-sm text-gray-500">Salt okunur görünüm · sınav sonuçları, analizler, dersler ve öğretim elemanları</p>
        </div>
        <div className="flex flex-wrap gap-3">
          <select value={year} onChange={(e) => setYear(e.target.value)} className="rounded-lg border border-gray-200 bg-white px-3 py-2 text-sm">
            {years.data?.map((y) => <option key={y}>{y}</option>)}
          </select>
          <ReportDownloads path="overview" name={`rapor-${year}`} query={`year=${encodeURIComponent(year)}${department === '' ? '' : `&departmentId=${department}`}`} />
          <Button variant="secondary" onClick={() => download(`/overview/export.xlsx?year=${encodeURIComponent(year)}${department === '' ? '' : `&departmentId=${department}`}`, `rapor-${year}-ayrintili.xlsx`)}>
            <Download className="size-4" /> Ayrıntılı Excel
          </Button>
          {user?.role !== 'DepartmentHead' && (
            <select value={department} onChange={(e) => setDepartment(e.target.value ? Number(e.target.value) : '')} className="rounded-lg border border-gray-200 bg-white px-3 py-2 text-sm">
              <option value="">Tüm bölümler (karşılaştırma)</option>
              {o?.departments.map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
            </select>
          )}
        </div>
      </div>

      {!o ? (
        <Spinner />
      ) : (
        <div className="space-y-6">
          <div className="grid grid-cols-2 gap-3 md:grid-cols-4">
            <StatTile label="Ders" value={sum((d) => d.courseCount)} icon={<BookOpen className="size-4 text-blue-500" />} tone="bg-blue-50" />
            <StatTile label="Öğretim Elemanı" value={sum((d) => d.instructorCount)} icon={<GraduationCap className="size-4 text-indigo-500" />} tone="bg-indigo-50" />
            <StatTile label="Öğrenci" value={sum((d) => d.studentCount)} icon={<Users className="size-4 text-amber-500" />} tone="bg-amber-50" />
            <StatTile label="Bölüm" value={depts.length} icon={<TrendingUp className="size-4 text-emerald-500" />} tone="bg-emerald-50" />
          </div>

          {depts.length > 1 && (
            <section className="overflow-x-auto rounded-2xl border border-gray-200 bg-white">
              <header className="border-b border-gray-100 px-5 py-4">
                <span className="font-semibold">Bölüm Karşılaştırması</span>
                <span className="ml-2 text-sm text-gray-500">Derslerini görmek için bir bölüme tıklayın.</span>
              </header>
              <table className="w-full text-sm">
                <thead className="bg-gray-50 text-left">
                  <tr>
                    {['Bölüm', 'Ders', 'Öğretim Elemanı', 'Öğrenci', 'Ortalama (100)', 'Başarı Oranı'].map((h) => <th key={h} className="px-4 py-2">{h}</th>)}
                  </tr>
                </thead>
                <tbody>
                  {depts.map((d) => (
                    <tr key={d.id} className="border-t border-gray-100 hover:bg-gray-50">
                      <td className="px-4 py-2 font-semibold">
                        <button type="button" onClick={() => setDepartment(d.id)} className="text-left hover:underline">
                          {d.name}
                        </button>
                      </td>
                      <td className="px-4 py-2">{d.courseCount}</td>
                      <td className="px-4 py-2">{d.instructorCount}</td>
                      <td className="px-4 py-2">{d.studentCount}</td>
                      <td className="px-4 py-2">{fmt(d.meanScore)}</td>
                      <td className="px-4 py-2">{d.passRate === null ? '-' : <RateBar value={d.passRate} />}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </section>
          )}

          {pickFirst ? (
            <p className="rounded-2xl border border-dashed border-gray-300 bg-white py-10 text-center text-sm text-gray-500">
              Dersleri görmek için yukarıdan ya da tablodan bir bölüm seçin.
            </p>
          ) : (
          <section className="overflow-x-auto rounded-2xl border border-gray-200 bg-white">
            <header className="border-b border-gray-100 px-5 py-4 font-semibold">
              Dersler ({o.courses.length}){depts.length === 1 && <span className="ml-2 font-normal text-gray-500">· {depts[0].name}</span>}
            </header>
            {o.courses.length === 0 ? (
              <p className="py-10 text-center text-sm text-gray-500">Bu akademik yılda ders kaydı yok.</p>
            ) : (
              <table className="w-full text-sm">
                <thead className="bg-gray-50 text-left">
                  <tr>
                    {['Ders', 'Öğretim Elemanı', 'Öğrenci', 'Sınavlar (ortalama · başarı)'].map((h) => <th key={h} className="px-4 py-2">{h}</th>)}
                  </tr>
                </thead>
                <tbody>
                  {o.courses.map((c) => (
                    <tr key={c.id} className="border-t border-gray-100 align-top">
                      <td className="px-4 py-3">
                        <CourseLink id={c.id} className="font-semibold hover:underline">
                          {c.code} {c.name}
                        </CourseLink>
                      </td>
                      <td className="px-4 py-3">{c.instructorName}</td>
                      <td className="px-4 py-3">{c.studentCount}</td>
                      <td className="px-4 py-3">
                        <div className="flex flex-wrap gap-2">
                          {c.exams.length === 0 && <span className="text-gray-400">Sınav girişi yok</span>}
                          {c.exams.map((e) => {
                            // Tekrar sınavı açılmışsa sıra numarasıyla: Final, Final 2…
                            const n = c.exams.filter((x) => x.type === e.type && x.createdAt <= e.createdAt).length
                            const label = `${examTypeLabel[e.type]}${n > 1 ? ` ${n}` : ''}`
                            return e.isCompleted ? (
                              <Link key={e.id} to={`/sinavlar/${e.id}/rapor`} className="rounded-lg border border-gray-200 px-2 py-1 hover:bg-gray-50">
                                <b>{label}</b> {fmt(e.mean)} · <span style={{ color: rateColor(e.passRate ?? 0) }}>%{fmt(e.passRate)}</span>
                              </Link>
                            ) : (
                              <span key={e.id} className="rounded-lg border border-dashed border-gray-200 px-2 py-1 text-gray-400">
                                {label} · adım {e.currentStep}/5
                              </span>
                            )
                          })}
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </section>
          )}
          <p className="flex items-center gap-2 text-xs text-gray-500">
            <CheckCircle2 className="size-4" /> Ders verileri yalnız dersin öğretim elemanı tarafından değiştirilebilir; bu ekran salt okunurdur.
          </p>
        </div>
      )}
    </Layout>
  )
}

function RateBar({ value }: { value: number }) {
  return (
    <div className="flex items-center gap-2">
      <div className="h-2 w-24 overflow-hidden rounded-full bg-gray-100">
        <div className="h-full rounded-full" style={{ width: `${Math.min(100, value)}%`, background: rateColor(value) }} />
      </div>
      <span>%{fmt(value)}</span>
    </div>
  )
}
