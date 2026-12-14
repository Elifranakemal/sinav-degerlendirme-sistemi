import { useQueries, useQuery } from '@tanstack/react-query'
import { CheckCircle2, ExternalLink, Printer, TrendingUp, Users, XCircle } from 'lucide-react'
import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { Bar, BarChart, CartesianGrid, Legend, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { api, examTypeLabel, examTypes, type CourseDetail, type CourseHistoryRow, type ExamReport, type ExamType, type TermEvaluation, type TermRow } from '../api'
import { Layout } from '../components/Layout'
import { ReportDownloads } from '../components/ReportDownloads'
import { StudentResultsPanel, useLatestReports } from '../components/StudentResultsPanel'
import { Alert, Button, Spinner, StatTile, errorMessage, fmt } from '../components/ui'

type Tab = 'term' | ExamType | 'compare'
const pct = (v: number | null | undefined) => (v === null || v === undefined ? '—' : `%${fmt(v)}`)

export default function TermPage() {
  const { courseId } = useParams()
  const term = useQuery({ queryKey: ['term', courseId], queryFn: () => api.get<TermEvaluation>(`/courses/${courseId}/term-evaluation`) })
  const detail = useQuery({ queryKey: ['course', courseId], queryFn: () => api.get<CourseDetail>(`/courses/${courseId}`) })
  const { reports } = useLatestReports(detail.data?.exams)
  const [tab, setTab] = useState<Tab>('term')
  const [q, setQ] = useState('')
  const [picked, setPicked] = useState<TermRow | null>(null)

  if (term.isError)
    return (
      <Layout crumbs={[{ label: 'Ders', to: `/dersler/${courseId}` }, { label: 'Dönem Değerlendirme' }]}>
        <Alert kind="error">{errorMessage(term.error)}</Alert>
      </Layout>
    )
  if (!term.data) return <Layout><Spinner /></Layout>
  const t = term.data
  const passed = t.rows.filter((r) => r.passed).length
  const conditional = t.rows.filter((r) => r.conditional).length
  const dist = Object.entries(t.letterDistribution).map(([letter, count]) => ({ letter, count }))
  const fold = (x: string) => x.toLocaleLowerCase('tr-TR')
  const rows = t.rows.filter((r) => !q.trim() || r.studentNo.includes(q.trim()) || fold(r.fullName).includes(fold(q.trim())))
  const tabs: { id: Tab; label: string; show: boolean }[] = [
    { id: 'term', label: 'Dönem Sonu', show: true },
    ...examTypes.map((x) => ({ id: x as Tab, label: examTypeLabel[x], show: !!reports[x] })),
    { id: 'compare', label: 'Yıllar Arası Karşılaştırma', show: true },
  ]

  return (
    <Layout crumbs={[{ label: t.courseName, to: `/dersler/${courseId}` }, { label: 'Dönem Değerlendirme' }]}>
      <div className="mx-auto max-w-6xl space-y-5">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div>
            <h1 className="text-2xl font-semibold">Dönem Değerlendirme</h1>
            <p className="text-sm text-gray-500">
              {t.courseCode} — {t.courseName} · Vize %{t.midtermWeight} + Final %{t.finalWeight} (bütünleme yalnız DC ve altı alanlarda finalin yerine geçer; vizeler ortalanır) · DC/DD şartlıdır: dönem ortalaması 2,5 ve üstüyse geçer
            </p>
          </div>
          <div className="no-print flex flex-col items-end gap-2">
            <Button variant="secondary" onClick={() => window.print()}>
              <Printer className="size-4" /> Yazdır
            </Button>
            <ReportDownloads path={`courses/${courseId}/term`} name={`${t.courseCode}-donem-degerlendirme`} label="Dönem raporu" />
            <ReportDownloads path={`courses/${courseId}/outcomes`} name={`${t.courseCode}-ogrenme-ciktilari`} label="Öğrenme çıktısı raporu" />
          </div>
        </div>

        <div className="no-print flex flex-wrap gap-2 border-b border-gray-200">
          {tabs.filter((x) => x.show).map((x) => (
            <button
              key={x.id}
              onClick={() => setTab(x.id)}
              className={`-mb-px border-b-2 px-4 py-2 text-sm font-semibold ${tab === x.id ? 'border-amber-500 text-gray-900' : 'border-transparent text-gray-500 hover:text-gray-800'}`}
            >
              {x.label}
            </button>
          ))}
        </div>

        {tab !== 'term' && tab !== 'compare' && reports[tab] && <ExamTab r={reports[tab]!} />}
        {tab === 'compare' && <CompareTab courseId={Number(courseId)} />}

        {tab === 'term' && (
        <>
        <div className="grid grid-cols-2 gap-3 md:grid-cols-5">
          <StatTile label="Öğrenci" value={t.rows.length} icon={<Users className="size-4 text-blue-500" />} tone="bg-blue-50" />
          <StatTile label="Ortalama" value={fmt(t.stats.mean)} icon={<TrendingUp className="size-4 text-indigo-500" />} tone="bg-indigo-50" />
          <StatTile label="Geçen" value={passed} icon={<CheckCircle2 className="size-4 text-emerald-500" />} tone="bg-emerald-50" />
          <StatTile label="Şartlı (DC/DD)" value={conditional} icon={<CheckCircle2 className="size-4 text-amber-500" />} tone="bg-amber-50" />
          <StatTile label="Kalan" value={t.rows.length - passed - conditional} icon={<XCircle className="size-4 text-rose-500" />} tone="bg-rose-50" />
        </div>

        <section className="rounded-2xl border border-gray-200 bg-white p-5">
          <h2 className="mb-3 font-semibold">Harf Notu Dağılımı</h2>
          <div className="h-56">
            <ResponsiveContainer>
              <BarChart data={dist} margin={{ left: -20 }}>
                <CartesianGrid strokeDasharray="3 3" vertical={false} />
                <XAxis dataKey="letter" />
                <YAxis allowDecimals={false} />
                <Tooltip formatter={(v) => [v, 'Öğrenci']} />
                <Bar dataKey="count" fill="#3b82f6" radius={[4, 4, 0, 0]} />
              </BarChart>
            </ResponsiveContainer>
          </div>
        </section>

        {t.outcomes.length > 0 && (
          <section className="overflow-x-auto rounded-2xl border border-gray-200 bg-white p-5">
            <h2 className="font-semibold">Öğrenme Çıktıları (Dönem)</h2>
            <p className="mb-3 text-xs text-gray-500">
              Öğrenci bazında: vize %{t.midtermWeight} + final (bütünlemeye giren için bütünleme) %{t.finalWeight}. Bir sınavda ölçülmeyen ÖÇ'nün ağırlığı ölçüldüğü
              sınavlara dağıtılır. Sağlandı: dönem ÖÇ puanı {t.passThreshold} ve üstü olan öğrenciler en az %{t.outcomeTarget}.
            </p>
            <table className="w-full text-sm">
              <thead className="text-left text-xs text-gray-500">
                <tr>
                  {['Çıktı', 'Vize', 'Final', 'Bütünleme', 'Dönem', 'Sağlayan', 'Durum'].map((h) => (
                    <th key={h} className="px-3 py-2">{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {t.outcomes.map((o) => (
                  <tr key={o.id} className="border-t border-gray-100">
                    <td className="px-3 py-2.5">
                      <b className="mr-1">ÖÇ{o.orderNo}.</b>
                      {o.description}
                    </td>
                    {[o.midterm, o.final, o.makeup].map((v, i) => (
                      <td key={i} className="px-3 py-2.5 whitespace-nowrap text-gray-600">{v === null ? '—' : `%${fmt(v)}`}</td>
                    ))}
                    <td className="px-3 py-2.5 font-semibold whitespace-nowrap">{o.term === null ? '—' : `%${fmt(o.term)}`}</td>
                    <td className="px-3 py-2.5 whitespace-nowrap">{o.measuredCount > 0 ? `${o.achievedCount}/${o.measuredCount} (%${fmt(o.achievedRate)})` : '—'}</td>
                    <td className="px-3 py-2.5 whitespace-nowrap">
                      <span
                        className={`rounded-full px-2 py-0.5 text-xs font-semibold ${
                          o.targetMet === null ? 'bg-gray-100 text-gray-600' : o.targetMet ? 'bg-emerald-100 text-emerald-800' : 'bg-red-100 text-red-700'
                        }`}
                      >
                        {o.targetMet === null ? 'Ölçülmedi' : o.targetMet ? 'Sağlandı' : 'Sağlanmadı'}
                      </span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </section>
        )}

        <section className="overflow-x-auto rounded-2xl border border-gray-200 bg-white">
          <div className="no-print flex flex-wrap items-center justify-between gap-3 px-4 py-3">
            <h2 className="font-semibold">Öğrenciler</h2>
            <div className="flex items-center gap-3">
              <input
                value={q}
                onChange={(e) => setQ(e.target.value)}
                placeholder="Öğrenci no ya da ad ara…"
                className="w-56 rounded-lg border border-gray-200 px-3 py-1.5 text-sm"
                aria-label="Öğrenci ara"
              />
              <span className="text-sm text-gray-500">{rows.length}/{t.rows.length} · ayrıntı için öğrenciye tıklayın</span>
            </div>
          </div>
          <table className="w-full text-sm">
            <thead className="bg-brand-soft text-left">
              <tr>
                {['Öğrenci No', 'Ad Soyad', 'Vize', 'Final', 'Bütünleme', 'Ortalama', 'Harf', 'Durum'].map((h) => (
                  <th key={h} className="px-4 py-3">{h}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.studentNo} onClick={() => setPicked(r)} className="cursor-pointer border-t border-gray-100 hover:bg-amber-50">
                  <td className="px-4 py-2.5 font-mono">{r.studentNo}</td>
                  <td className="px-4 py-2.5 font-semibold">{r.fullName}</td>
                  <td className="px-4 py-2.5">{fmt(r.midterm)}</td>
                  <td className="px-4 py-2.5">{fmt(r.final)}</td>
                  <td className="px-4 py-2.5" title={r.makeupIgnored ? 'Vize+final sonucu DC üstü: bütünleme hakkı yok, puan hesaba katılmadı' : undefined}>
                    {r.makeupIgnored ? <span className="text-gray-400 line-through">{fmt(r.makeup)}</span> : fmt(r.makeup)}
                  </td>
                  <td className="px-4 py-2.5 font-semibold">{fmt(r.average, 2)}</td>
                  <td className="px-4 py-2.5">
                    <span className="rounded-full bg-gray-100 px-2.5 py-0.5 font-semibold">{r.letter}</span>
                  </td>
                  <td
                    className={`px-4 py-2.5 font-semibold ${r.passed ? 'text-emerald-600' : r.conditional ? 'text-amber-600' : 'text-rose-600'}`}
                    title={r.conditional ? 'Dönem ortalaması 4 üzerinden 2,5 ve üstüyse geçer' : undefined}
                  >
                    {r.passed ? 'Geçti' : r.conditional ? 'Şartlı Geçer' : r.average === null ? 'Girmedi' : 'Kaldı'}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
        </>
        )}
      </div>
      {picked && detail.data && (
        <StudentResultsPanel studentNo={picked.studentNo} fullName={picked.fullName} exams={detail.data.exams} termRow={picked} onClose={() => setPicked(null)} />
      )}
    </Layout>
  )
}

/** Tek sınavın (vize/final/bütünleme) analiz özeti; ayrıntı sınav raporunda. */
function ExamTab({ r }: { r: ExamReport }) {
  const questions = r.questions.map((x) => ({ name: `${r.booklets.length > 1 ? x.booklet : ''}S${x.no}`, rate: x.successRate }))
  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 className="text-lg font-semibold">{examTypeLabel[r.type]} analizi</h2>
        <Link to={`/sinavlar/${r.examId}/rapor`} className="inline-flex items-center gap-1 text-sm font-semibold text-gray-600 hover:text-gray-900">
          Tam raporu aç <ExternalLink className="size-4" />
        </Link>
      </div>
      <div className="grid grid-cols-2 gap-3 md:grid-cols-5">
        <StatTile label="Katılan" value={`${r.attendedCount}/${r.enrolledCount}`} icon={<Users className="size-4 text-blue-500" />} tone="bg-blue-50" />
        <StatTile label="Ortalama" value={`${fmt(r.stats.mean, 2)} / ${fmt(r.maxScore)}`} icon={<TrendingUp className="size-4 text-indigo-500" />} tone="bg-indigo-50" />
        <StatTile label="Başarı" value={pct(r.passRate)} icon={<CheckCircle2 className="size-4 text-emerald-500" />} tone="bg-emerald-50" />
        <StatTile label="En yüksek" value={fmt(r.stats.max, 2)} icon={<TrendingUp className="size-4 text-emerald-500" />} tone="bg-emerald-50" />
        <StatTile label="En düşük" value={fmt(r.stats.min, 2)} icon={<XCircle className="size-4 text-rose-500" />} tone="bg-rose-50" />
      </div>
      <section className="rounded-2xl border border-gray-200 bg-white p-5">
        <h3 className="mb-3 font-semibold">Soru başarıları</h3>
        <div className="h-56">
          <ResponsiveContainer>
            <BarChart data={questions} margin={{ left: -20 }}>
              <CartesianGrid strokeDasharray="3 3" vertical={false} />
              <XAxis dataKey="name" />
              <YAxis domain={[0, 100]} />
              <Tooltip formatter={(v) => [`%${fmt(Number(v))}`, 'Başarı']} />
              <Bar dataKey="rate" fill="#f59e0b" radius={[4, 4, 0, 0]} />
            </BarChart>
          </ResponsiveContainer>
        </div>
      </section>
      {r.outcomes.length > 0 && (
        <section className="overflow-x-auto rounded-2xl border border-gray-200 bg-white p-5">
          <h3 className="mb-3 font-semibold">Öğrenme çıktıları</h3>
          <table className="w-full text-sm">
            <thead className="text-left text-xs text-gray-500">
              <tr>
                {['Çıktı', 'Başarı', 'Sağlayan', 'Durum'].map((h) => (
                  <th key={h} className="px-3 py-2">
                    {h}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {r.outcomes.map((o) => (
                <tr key={o.id} className="border-t border-gray-100">
                  <td className="px-3 py-2">
                    <b className="mr-1">ÖÇ{o.orderNo}.</b>
                    {o.description}
                  </td>
                  <td className="px-3 py-2 whitespace-nowrap">{pct(o.successRate)}</td>
                  <td className="px-3 py-2 whitespace-nowrap">{o.measuredCount > 0 ? `${o.achievedCount}/${o.measuredCount}` : '—'}</td>
                  <td className="px-3 py-2 whitespace-nowrap">{o.targetMet === null ? 'Ölçülmedi' : o.targetMet ? 'Sağlandı' : 'Sağlanmadı'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
      )}
    </div>
  )
}

/** Aynı ders kodunun yıllara göre sonuçları: sınav ortalama/başarıları, dönem sonu ve ÖÇ dönem başarıları yan yana. */
function CompareTab({ courseId }: { courseId: number }) {
  const history = useQuery({ queryKey: ['course-history', String(courseId)], queryFn: () => api.get<CourseHistoryRow[]>(`/courses/${courseId}/history`) })
  const years = history.data ?? []
  const terms = useQueries({
    queries: years.map((y) => ({
      queryKey: ['term', String(y.courseId)],
      queryFn: () => api.get<TermEvaluation>(`/courses/${y.courseId}/term-evaluation`),
      retry: false, // en az iki sınavı tamamlanmamış yılın dönem değerlendirmesi yok
    })),
  })
  if (history.isError) return <Alert kind="error">{errorMessage(history.error)}</Alert>
  if (!history.data) return <Spinner />
  if (years.length < 2) return <Alert kind="info">Karşılaştırma için bu dersin en az iki akademik yılda sonucu olmalı; şu an yalnız {years.length} yıl var.</Alert>

  const exam = (y: CourseHistoryRow, t: ExamType) => y.exams.find((e) => e.type === t)
  const chart = years.map((y) => ({ year: y.academicYear, Vize: exam(y, 'Midterm')?.mean ?? null, Final: exam(y, 'Final')?.mean ?? null, Dönem: y.termAverage }))
  // ÖÇ'ler yıllar arasında açıklamasıyla eşlenir (her yılın dersi kendi ÖÇ kayıtlarını taşır).
  const outcomeRows = new Map<string, Record<string, number | null>>()
  years.forEach((y, i) =>
    terms[i]?.data?.outcomes.forEach((o) => {
      const row = outcomeRows.get(o.description) ?? {}
      row[y.academicYear] = o.term
      outcomeRows.set(o.description, row)
    }),
  )

  return (
    <div className="space-y-5">
      <section className="rounded-2xl border border-gray-200 bg-white p-5">
        <h3 className="mb-3 font-semibold">Yıllara göre ortalamalar</h3>
        <div className="h-64">
          <ResponsiveContainer>
            <BarChart data={chart} margin={{ left: -20 }}>
              <CartesianGrid strokeDasharray="3 3" vertical={false} />
              <XAxis dataKey="year" />
              <YAxis domain={[0, 100]} />
              <Tooltip formatter={(v) => fmt(Number(v), 2)} />
              <Legend />
              <Bar dataKey="Vize" fill="#93c5fd" radius={[4, 4, 0, 0]} />
              <Bar dataKey="Final" fill="#3b82f6" radius={[4, 4, 0, 0]} />
              <Bar dataKey="Dönem" fill="#f59e0b" radius={[4, 4, 0, 0]} />
            </BarChart>
          </ResponsiveContainer>
        </div>
      </section>
      <section className="overflow-x-auto rounded-2xl border border-gray-200 bg-white p-5">
        <h3 className="mb-3 font-semibold">Karşılaştırma tablosu</h3>
        <table className="w-full text-sm">
          <thead className="text-left text-xs text-gray-500">
            <tr>
              {['Yıl', 'Öğretim elemanı', 'Vize ort. / başarı', 'Final ort. / başarı', 'Bütünleme ort. / başarı', 'Dönem öğrenci', 'Dönem ort.', 'Geçme'].map((h) => (
                <th key={h} className="px-3 py-2">
                  {h}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {years.map((y) => (
              <tr key={y.courseId} className={`border-t border-gray-100 ${y.courseId === courseId ? 'bg-amber-50 font-semibold' : ''}`}>
                <td className="px-3 py-2 whitespace-nowrap">{y.academicYear}</td>
                <td className="px-3 py-2">{y.instructorName}</td>
                {examTypes.map((t) => {
                  const e = exam(y, t)
                  return (
                    <td key={t} className="px-3 py-2 whitespace-nowrap">
                      {e ? `${fmt(e.mean, 2)} / ${pct(e.passRate)}` : '—'}
                    </td>
                  )
                })}
                <td className="px-3 py-2">{y.termStudentCount || '—'}</td>
                <td className="px-3 py-2">{fmt(y.termAverage, 2)}</td>
                <td className="px-3 py-2">{pct(y.termPassRate)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      {outcomeRows.size > 0 && (
        <section className="overflow-x-auto rounded-2xl border border-gray-200 bg-white p-5">
          <h3 className="mb-1 font-semibold">Öğrenme çıktıları — dönem başarısı</h3>
          <p className="mb-3 text-xs text-gray-500">Dönem değerlendirmesi olan yıllar; ÖÇ'ler açıklamasıyla eşlenir.</p>
          <table className="w-full text-sm">
            <thead className="text-left text-xs text-gray-500">
              <tr>
                <th className="px-3 py-2">Çıktı</th>
                {years.map((y) => (
                  <th key={y.courseId} className="px-3 py-2 whitespace-nowrap">
                    {y.academicYear}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {[...outcomeRows.entries()].map(([d, row]) => (
                <tr key={d} className="border-t border-gray-100">
                  <td className="px-3 py-2">{d}</td>
                  {years.map((y) => (
                    <td key={y.courseId} className="px-3 py-2 whitespace-nowrap">
                      {pct(row[y.academicYear])}
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </section>
      )}
    </div>
  )
}

