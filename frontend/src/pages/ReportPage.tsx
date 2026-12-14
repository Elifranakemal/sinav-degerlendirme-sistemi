import { useQuery, useQueryClient } from '@tanstack/react-query'
import { BarChart3, CheckCircle2, ChevronLeft, FileText, Printer, Target, TrendingUp, Users } from 'lucide-react'
import { useState } from 'react'
import { useNavigate, useParams } from 'react-router-dom'
import { Bar, BarChart, CartesianGrid, Cell, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { AnalysisPanel } from '../components/AnalysisPanel'
import { ReportDownloads } from '../components/ReportDownloads'
import { api, download, examFormatLabel, examTypeLabel, type ExamDetail, type ExamReport } from '../api'
import { useAuth } from '../auth'
import { Layout } from '../components/Layout'
import { ImprovementPanel } from './ImprovementPanel'
import { binRange, StudentReview, type ScoreRange } from './StudentReview'
import PaperDrawer from '../components/PaperDrawer'
import PaperViewer from '../components/PaperViewer'
import { Alert, Button, Modal, Spinner, StatTile, fmt } from '../components/ui'

export const rateColor = (r: number) => (r < 40 ? '#ef4444' : r < 70 ? '#f59e0b' : '#10b981')

/** Ayırt edicilik yorumu (Türkiye'de yaygın, Ebel'e dayandırılan ölçek). */
function discriminationLabel(d: number) {
  if (d >= 0.4) return { text: 'Çok iyi', tone: 'text-emerald-700' }
  if (d >= 0.3) return { text: 'İyi', tone: 'text-emerald-600' }
  if (d >= 0.2) return { text: 'Düzeltilmeli', tone: 'text-amber-600' }
  return { text: 'Zayıf', tone: 'text-red-600' }
}

export function Ring({ value, size = 64 }: { value: number; size?: number }) {
  const r = (size - 8) / 2
  const c = 2 * Math.PI * r
  return (
    <svg width={size} height={size} className="-rotate-90">
      <circle cx={size / 2} cy={size / 2} r={r} fill="none" stroke="#e2e8f0" strokeWidth={6} />
      <circle
        cx={size / 2}
        cy={size / 2}
        r={r}
        fill="none"
        stroke={rateColor(value)}
        strokeWidth={6}
        strokeDasharray={`${(c * Math.min(100, value)) / 100} ${c}`}
        strokeLinecap="round"
      />
      <text x="50%" y="50%" dominantBaseline="central" textAnchor="middle" className="rotate-90 fill-gray-800 text-xs font-semibold" style={{ transformOrigin: 'center' }}>
        %{Math.round(value)}
      </text>
    </svg>
  )
}

export default function ReportPage() {
  const { user } = useAuth()
  const { examId } = useParams()
  const report = useQuery({ queryKey: ['report', examId], queryFn: () => api.get<ExamReport>(`/exams/${examId}/report`) })
  const exam = useQuery({ queryKey: ['exam', examId], queryFn: () => api.get<ExamDetail>(`/exams/${examId}`) }).data
  const qc = useQueryClient()
  const navigate = useNavigate()
  const [booklet, setBooklet] = useState('')
  const [questionNo, setQuestionNo] = useState<number | null>(null) // şık tablosunda tıklanan soru
  const [focus, setFocus] = useState<number | null>(null)
  const [range, setRange] = useState<ScoreRange | null>(null) // puan aralığı süzgeci (grafik çubuğu ya da kutular)
  const [showPaper, setShowPaper] = useState(false)
  const [paperBooklet, setPaperBooklet] = useState('')

  if (!report.data) return <Layout><Spinner /></Layout>
  const r = report.data
  const typeName = examTypeLabel[r.type]
  const bookletNames = r.booklets
  const activeBooklet = bookletNames.includes(booklet) ? booklet : (bookletNames[0] ?? '')
  const bookletQuestions = r.questions.filter((q) => q.booklet === activeBooklet)
  const optionLabels = [...new Set(bookletQuestions.flatMap((q) => Object.keys(q.options)))].sort(
    (a, b) => a.length - b.length || a.localeCompare(b, 'tr'),
  )
  // Seçili kitapçığın kağıdı; tek kitapçıklı sınavda eldeki kağıt.
  const paper = exam?.documents.find((d) => d.booklet === activeBooklet) ?? (bookletNames.length <= 1 ? exam?.documents[0] : undefined)
  // "Sınav Kağıdını Göster" tüm kitapçıkları sırayla gezdirir; sekmeyle seçilmediyse raporda seçili kitapçıkla açılır.
  const docs = exam?.documents ?? []
  const shown = docs.find((d) => d.booklet === paperBooklet) ?? docs.find((d) => d.booklet === activeBooklet) ?? docs[0]
  const bookletTabs =
    bookletNames.length > 1 ? (
      <div className="no-print mb-4 flex flex-wrap items-center gap-2">
        {bookletNames.map((b) => (
          <Button key={b} variant={b === activeBooklet ? 'primary' : 'secondary'} onClick={() => setBooklet(b)}>
            Kitapçık {b}
            <span className="text-xs font-normal">({r.questions.find((q) => q.booklet === b)?.studentCount ?? 0} öğr.)</span>
          </Button>
        ))}
      </div>
    ) : null

  return (
    <Layout crumbs={[{ label: r.courseName, to: user?.role === 'DepartmentHead' ? undefined : `/dersler/${r.courseId}` }, { label: `Analiz Raporu - ${typeName}` }]}>
      {showPaper && (
        <PaperDrawer title="Sınav Kağıdı" onClose={() => setShowPaper(false)}>
          {docs.length > 0 && shown ? (
            <div className="flex h-full flex-col">
              {docs.length > 1 && (
                <div className="flex flex-wrap gap-2 border-b border-gray-200 p-2">
                  {docs.map((d) => <Button key={d.booklet} variant={d.booklet === shown.booklet ? 'primary' : 'secondary'} onClick={() => setPaperBooklet(d.booklet)}>Kitapçık {d.booklet}</Button>)}
                </div>
              )}
              <div className="min-h-0 flex-1"><PaperViewer key={shown.booklet} examId={r.examId} booklet={shown.booklet} fileName={shown.fileName} /></div>
            </div>
          ) : (
            <div className="p-3">
              <Alert kind="info">{exam?.documents.length ? `Kitapçık ${activeBooklet} kağıdı yüklenmedi.` : 'Bu sınav için soru kağıdı yüklenmemiş.'}</Alert>
            </div>
          )}
        </PaperDrawer>
      )}
      {questionNo !== null && (
        <Modal wide onClose={() => setQuestionNo(null)} title={`Soru ${questionNo}${bookletNames.length > 1 ? ` · Kitapçık ${activeBooklet}` : ''}`}>
          {paper ? (
            <div className="h-[70vh] overflow-hidden rounded-lg border border-gray-200">
              <PaperViewer examId={r.examId} booklet={paper.booklet} fileName={paper.fileName} question={questionNo} />
            </div>
          ) : (
            <Alert kind="warn">Bu sınav için soru kâğıdı yüklenmemiş; soru görüntülenemiyor.</Alert>
          )}
        </Modal>
      )}
      <div className="mx-auto max-w-6xl space-y-5">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div>
            <h1 className="text-2xl font-semibold">Sınav Başarı Analiz Raporu</h1>
            <p className="text-sm text-gray-500">
              {r.courseCode} — {r.courseName} / {typeName}
            </p>
          </div>
          <div className="no-print flex flex-wrap gap-2">
            {exam?.canEdit && (
              <Button variant="secondary" onClick={() => navigate(`/sinavlar/${r.examId}/giris?adim=5`)} title="Sınav girişinin son adımına (Öğrenme Çıktıları) döner">
                <ChevronLeft className="size-4" /> Sınav Girişine Dön
              </Button>
            )}
            {exam && (
              <Button variant={showPaper ? 'primary' : 'secondary'} onClick={() => setShowPaper(!showPaper)}>
                <FileText className="size-4" /> {showPaper ? 'Kağıdı Gizle' : 'Sınav Kağıdını Göster'}
              </Button>
            )}
            {exam?.documents.map((d) => (
              <Button key={d.booklet} variant="secondary" onClick={() => download(`/exams/${r.examId}/document?booklet=${d.booklet}`, d.fileName)}>
                <FileText className="size-4" /> Soru Kağıdı{exam.documents.length > 1 ? ` ${d.booklet}` : ''}
              </Button>
            ))}
            <Button variant="secondary" onClick={() => window.print()}>
              <Printer className="size-4" /> Yazdır
            </Button>
            <ReportDownloads
              path={`exams/${r.examId}/exam`}
              name={`${r.courseCode}-${typeName}-rapor`}
              urls={{ xlsx: `/exams/${r.examId}/report.xlsx`, docx: `/exams/${r.examId}/report.docx` }}
            />
          </div>
        </div>

        <div className="grid grid-cols-2 gap-3 md:grid-cols-3 lg:grid-cols-6">
          <StatTile label="Sınava Giren" value={r.attendedCount} icon={<Users className="size-4 text-blue-500" />} tone="bg-blue-50" />
          <StatTile label="Ortalama Puan" value={fmt(r.stats.mean)} icon={<TrendingUp className="size-4 text-indigo-500" />} tone="bg-indigo-50" />
          <StatTile label="Başarı Oranı" value={`%${fmt(r.passRate)}`} icon={<CheckCircle2 className="size-4 text-emerald-500" />} tone="bg-emerald-50" />
          <StatTile label="Medyan" value={fmt(r.stats.median)} icon={<Target className="size-4 text-amber-500" />} tone="bg-amber-50" />
          <StatTile label="Standart Sapma" value={fmt(r.stats.stdDev)} icon={<FileText className="size-4 text-purple-500" />} tone="bg-purple-50" />
          <StatTile label="Min / Maks" value={`${fmt(r.stats.min)} / ${fmt(r.stats.max)}`} icon={<BarChart3 className="size-4 text-rose-500" />} tone="bg-rose-50" />
        </div>

        <div className="grid gap-5 lg:grid-cols-[1fr_2fr]">
          <Panel title="Genel Bilgiler">
            <dl className="divide-y divide-gray-100 text-sm">
              {[
                ...(r.header
                  ? [
                      ['Akademik Yıl / Dönem', `${r.header.academicYear} ${r.header.season}`],
                      ['Fakülte', r.header.faculty],
                      ['Bölüm', r.header.department],
                      ['Öğretim Elemanı', r.header.instructor],
                      ['Rapor Tarihi', new Date(r.header.reportDate).toLocaleString('tr-TR', { dateStyle: 'short', timeStyle: 'short' })],
                    ]
                  : []),
                ['Ders Adı', r.courseName],
                ['Ders Kodu', r.courseCode],
                ['Sınav Türü', typeName],
                ['Sınav Formatı', examFormatLabel[r.format]],
                ['Kitapçık', bookletNames.join(', ') || '-'],
                ['Soru Sayısı', bookletNames.map((b) => r.questions.filter((q) => q.booklet === b).length).join(' / ')],
                ['Maks. Puan', r.maxScore],
                ['Kayıtlı / Giren', `${r.enrolledCount} / ${r.attendedCount}`],
                [
                  'Güvenirlik (Cronbach α)',
                  r.reliability
                    .map((x) => `${bookletNames.length > 1 ? `${x.booklet}: ` : ''}${x.alpha === null ? 'yetersiz veri' : fmt(x.alpha, 2)}`)
                    .join(' / '),
                ],
              ].map(([k, v]) => (
                <div key={k} className="flex justify-between py-2.5">
                  <dt className="text-gray-600">{k}</dt>
                  <dd className="font-semibold">{v}</dd>
                </div>
              ))}
            </dl>
          </Panel>
          <Panel title="Öğrenci Performans İncelemesi">
            {r.students.length === 0 && (r.absent?.length ?? 0) === 0 && (
              <p className="text-sm text-gray-500">Öğrenci düzeyindeki bilgiler (ad, numara, puan) dekan ve bölüm başkanına gösterilmez; yukarıdaki toplu analizler geçerlidir.</p>
            )}
            {(r.exemplars?.length ?? 0) > 0 && (
              <div className="no-print mb-4 flex flex-wrap items-center gap-2 text-sm">
                <span className="text-gray-600">Örnek kâğıtlar:</span>
                {r.exemplars!.map((x) => (
                  <Button key={x.level} variant="secondary" onClick={() => setFocus(x.studentId)} title={`${x.studentNo} ${x.fullName}`}>
                    {x.level} başarı · {fmt(x.score)}
                  </Button>
                ))}
              </div>
            )}
            <div id="ogrenci-inceleme" />
            {(r.students.length > 0 || (r.absent?.length ?? 0) > 0) && <StudentReview
              key={focus ?? 0}
              initialId={focus}
              range={range}
              onRange={setRange}
              report={r}
              exam={exam}
              refreshing={report.isFetching}
              onRefresh={() => {
                report.refetch()
                qc.invalidateQueries({ queryKey: ['exam', examId] })
              }}
            />}
          </Panel>
        </div>

        <Panel title="Puan Dağılımı Grafiği" subtitle="Öğrenci puan aralıklarına göre frekans dağılımı (100'lük ölçek). Bir çubuğa tıklayınca o aralıktaki öğrenciler Öğrenci Performans İncelemesi'nde listelenir.">
          <div className="h-64">
            <ResponsiveContainer>
              <BarChart data={r.distribution} margin={{ left: -20 }}>
                <CartesianGrid strokeDasharray="3 3" vertical={false} />
                <XAxis dataKey="label" tick={{ fontSize: 12 }} />
                <YAxis allowDecimals={false} tick={{ fontSize: 12 }} />
                <Tooltip formatter={(v) => [v, 'Öğrenci']} />
                <Bar
                  dataKey="count"
                  radius={[4, 4, 0, 0]}
                  cursor="pointer"
                  onClick={(_, i) => {
                    const g = binRange(i, r.maxScore)
                    const same = range && Math.abs(range.min - g.min) < 1e-9 && Math.abs(range.max - g.max) < 1e-9
                    setRange(same ? null : g)
                    if (!same) document.getElementById('ogrenci-inceleme')?.scrollIntoView({ behavior: 'smooth', block: 'center' })
                  }}
                >
                  {r.distribution.map((_, i) => {
                    const g = binRange(i, r.maxScore)
                    const on = range && Math.abs(range.min - g.min) < 1e-9 && Math.abs(range.max - g.max) < 1e-9
                    return <Cell key={i} fill={on ? '#1d4ed8' : '#3b82f6'} />
                  })}
                </Bar>
              </BarChart>
            </ResponsiveContainer>
          </div>
          <div className="mt-4 border-t border-gray-100 pt-4">
            <div className="mb-2 text-[11px] font-semibold tracking-wide text-gray-500 uppercase">Sınav İstatistik Detayları</div>
            <div className="grid grid-cols-2 gap-3 md:grid-cols-4">
              {[
                ['Min', r.stats.min],
                ['Maks', r.stats.max],
                ['Medyan', r.stats.median],
                ['Std Sapma', r.stats.stdDev],
              ].map(([k, v]) => (
                <div key={k} className="rounded-xl border border-gray-100 bg-gray-50 py-2 text-center">
                  <div className="text-[11px] font-semibold text-gray-500 uppercase">{k}</div>
                  <div className="font-semibold">{fmt(v as number)}</div>
                </div>
              ))}
            </div>
          </div>
        </Panel>

        <Panel
          title="Soru Bazlı Başarı Analizi"
          subtitle={`Her sorunun başarı oranı ve ayırt ediciliği (soru puanı ile kalan toplam puanın korelasyonu; ≥0,40 çok iyi, 0,30–0,39 iyi, 0,20–0,29 düzeltilmeli, <0,20 zayıf). Ayırt edicilik ve α için kitapçık başına en az 30 öğrenci gerekir; güvenirlikte 0,70 ve üzeri genelde yeterli sayılır.`}
        >
          {bookletTabs}
          <div className="grid grid-cols-3 gap-3 sm:grid-cols-4 md:grid-cols-6">
            {bookletQuestions.map((q) => (
              <div key={q.no} className="flex flex-col items-center gap-1 rounded-xl border border-gray-200 bg-gray-50 py-3">
                <Ring value={q.successRate} />
                <span className="text-sm font-semibold">Soru {q.no}</span>
                {q.discrimination === null ? (
                  <span className="text-xs text-gray-400" title="En az 30 öğrenci gerekir ya da herkes aynı puanı aldı">
                    Ayırt ed.: —
                  </span>
                ) : (
                  <span className={`text-xs font-semibold ${discriminationLabel(q.discrimination).tone}`}>
                    {fmt(q.discrimination, 2)} · {discriminationLabel(q.discrimination).text}
                  </span>
                )}
              </div>
            ))}
          </div>
        </Panel>

        {r.format !== 'OpenEnded' && (
          <Panel
            title="Şık Bazlı Seçenek Dağılımı"
            subtitle={`Her soru için öğrencilerin şık seçim oranları (yeşil: doğru cevap, kırmızı: en çok seçilen yanlış şık)${r.format === 'Mixed' ? ' · yalnız optikle okunan sorular' : ''}`}
          >
            {bookletTabs}
            <div className="overflow-x-auto">
              <table className="w-full text-center text-sm">
                <thead className="bg-gray-50">
                  <tr>
                    <th className="px-3 py-2 text-left">Soru</th>
                    <th className="px-3 py-2">Doğru</th>
                    {optionLabels.map((o) => (
                      <th key={o} className="px-3 py-2">{o}</th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {bookletQuestions.filter((q) => Object.keys(q.options).length > 0).map((q) => {
                    const options = q.options
                    const correctAnswer = q.correctAnswer
                    const total = Object.values(options).reduce((a, b) => a + b, 0) || 1
                    const wrong = Object.entries(options).filter(([k]) => k.length === 1 && !correctAnswer.includes(k))
                    const distractor = wrong.sort((a, b) => b[1] - a[1])[0]?.[0]
                    return (
                      <tr key={q.no} className="border-t border-gray-100">
                        <td className="px-3 py-2 text-left font-semibold">
                          <button className="underline decoration-dotted hover:text-blue-700" title="Soruyu görüntüle" onClick={() => setQuestionNo(q.no)}>
                            Soru {q.no}
                          </button>
                        </td>
                        <td className="px-3 py-2 font-semibold">{correctAnswer === '*' ? 'İptal' : correctAnswer}</td>
                        {optionLabels.map((o) => {
                          const pct = ((options[o] ?? 0) / total) * 100
                          const isCorrect = o.length === 1 && (correctAnswer.includes(o) || correctAnswer === '*')
                          const isDistractor = o === distractor && (options[o] ?? 0) > 0
                          return (
                            <td key={o} className={`px-3 py-2 ${isCorrect ? 'bg-emerald-50 font-semibold text-emerald-700' : isDistractor ? 'bg-red-50 text-red-700' : 'text-gray-600'}`}>
                              %{Math.round(pct)}
                            </td>
                          )
                        })}
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>
          </Panel>
        )}

        <Panel title="Öğrenme Çıktıları Başarı Analizi" subtitle="Her çıktıyı ölçen sorulardan alınan puanın, alınabilecek puana oranı">
          {r.outcomes.length === 0 ? (
            <p className="py-6 text-center text-sm text-gray-500">Bu ders için öğrenme çıktısı tanımlanmamış.</p>
          ) : (
            <div className="space-y-4">
              {r.outcomes.map((o) => (
                <div key={o.id}>
                  <div className="mb-1 flex flex-wrap justify-between gap-2 text-sm">
                    <span>
                      <b>ÖÇ{o.orderNo}.</b> {o.description}
                    </span>
                    <span className="text-gray-500">
                      {Object.keys(o.questionNos).length
                        ? `Sorular: ${Object.entries(o.questionNos)
                            .sort(([a], [b]) => a.localeCompare(b))
                            .map(([b, nos]) => (bookletNames.length > 1 ? `${b}: ${nos.join(', ')}` : nos.join(', ')))
                            .join(' · ')} · Sağlayan: ${o.achievedCount}/${o.measuredCount}`
                        : 'Soru ilişkilendirilmemiş'}
                    </span>
                  </div>
                  {o.successRate === null ? (
                    <span className="inline-block rounded-full bg-gray-100 px-3 py-1 text-xs font-semibold text-gray-600">Ölçülmedi</span>
                  ) : (
                    <>
                      <ProgressRow value={o.successRate} />
                      <div className="mt-1 flex flex-wrap items-center gap-x-4 gap-y-1 text-xs text-gray-600">
                        {o.targetMet !== null && (
                          <span className={`rounded-full px-2 py-0.5 font-semibold ${o.targetMet ? 'bg-emerald-100 text-emerald-800' : 'bg-red-100 text-red-700'}`}>
                            {o.targetMet ? 'Sağlandı' : 'Sağlanmadı'}
                          </span>
                        )}
                        <span>
                          Eşiği ({r.passThreshold}) geçen: <b>%{fmt(o.achievedRate)}</b> (hedef %{r.outcomeTarget})
                        </span>
                        {o.questionThresholdRate !== null && (
                          <span title="Her sorudan eşiği geçen öğrenci oranlarının ortalaması (Pamukkale tarzı)">
                            Soru eşiği yöntemi: <b>%{fmt(o.questionThresholdRate)}</b>
                          </span>
                        )}
                      </div>
                    </>
                  )}
                </div>
              ))}
            </div>
          )}
        </Panel>

        {exam && (
          <Panel title="Değerlendirme ve İyileştirme" subtitle="Öğretim elemanının sınav değerlendirmesi; yapay zekâ önerileri yalnız eklenirse metne girer">
            <div className="mb-3"><ReportDownloads path={`exams/${r.examId}/improvement`} name={`${r.courseCode}-iyilestirme`} label="İyileştirme raporu" /></div>
            <ImprovementPanel key={exam.improvementNote ?? ''} exam={exam} outcomes={r.outcomes} questions={r.questions} current={{ type: r.type, meanPercent: r.maxScore > 0 ? (r.stats.mean / r.maxScore) * 100 : 0, passRate: r.passRate }} />
          </Panel>
        )}

        {/* Analiz gönderme sonuçların ve değerlendirme notunun altında: not yazılınca burada gönderilir. */}
        <div className="no-print"><AnalysisPanel courseId={r.courseId} canEdit={!!exam?.canEdit} /></div>
      </div>
    </Layout>
  )
}

function Panel({ title, subtitle, children }: { title: string; subtitle?: string; children: React.ReactNode }) {
  return (
    <section className="rounded-2xl border border-gray-200 bg-white shadow-sm">
      <header className="border-b border-gray-100 px-5 py-4">
        <h2 className="font-semibold">{title}</h2>
        {subtitle && <p className="mt-1 text-xs text-gray-500">{subtitle}</p>}
      </header>
      <div className="p-5">{children}</div>
    </section>
  )
}

function ProgressRow({ label, value }: { label?: string; value: number }) {
  return (
    <div className="flex items-center gap-3">
      {label && <span className="w-12 text-xs font-semibold">{label}</span>}
      <div className="h-3 flex-1 overflow-hidden rounded-full bg-gray-100">
        <div className="h-full rounded-full" style={{ width: `${Math.min(100, value)}%`, background: rateColor(value) }} />
      </div>
      <span className="w-14 text-right text-sm font-semibold">%{fmt(value)}</span>
    </div>
  )
}
