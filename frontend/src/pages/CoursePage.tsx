import { useMutation, useQuery } from '@tanstack/react-query'
import { BarChart3, History, X, ChevronDown, ChevronUp, ClipboardCheck, Eye, FileCheck2, FileText, GraduationCap, LineChart, Pencil, Plus, RotateCcw, Trash2, Users } from 'lucide-react'
import { useState } from 'react'
import { useNavigate, useParams } from 'react-router-dom'
import { api, examTypeLabel, seasonLabel, teachers, type CourseDetail, type ExamDetail, type CourseHistoryRow, type CourseStudent, type ExamFormat, type ExamSummary, type ExamType } from '../api'
import PaperDrawer from '../components/PaperDrawer'
import PaperViewer from '../components/PaperViewer'
import { AiAgreementPanel } from '../components/AiAgreementPanel'
import { useAuth } from '../auth'
import { AuditTable } from '../components/AuditTable'
import { QuestionBank } from '../components/QuestionBank'
import { OutcomeTrend } from '../components/OutcomeTrend'
import { StudentResultsPanel } from '../components/StudentResultsPanel'
import { Layout } from '../components/Layout'
import { ActiveBadge, CourseActiveToggle } from '../components/CourseActiveToggle'
import { Alert, Button, Modal, Spinner, errorMessage, fmt } from '../components/ui'

const cards: { type: ExamType; icon: typeof ClipboardCheck; tone: string }[] = [
  { type: 'Midterm', icon: ClipboardCheck, tone: 'bg-blue-50' },
  { type: 'Final', icon: GraduationCap, tone: 'bg-green-50' },
  { type: 'Makeup', icon: RotateCcw, tone: 'bg-orange-50' },
]

export default function CoursePage() {
  const { courseId } = useParams()
  const navigate = useNavigate()
  const role = useAuth().user?.role
  const detail = useQuery({ queryKey: ['course', courseId], queryFn: () => api.get<CourseDetail>(`/courses/${courseId}`) })
  const students = useQuery({ queryKey: ['course-students', courseId], queryFn: () => api.get<CourseStudent[]>(`/courses/${courseId}/students`) })
  const history = useQuery({ queryKey: ['course-history', courseId], queryFn: () => api.get<CourseHistoryRow[]>(`/courses/${courseId}/history`) })
  const [open, setOpen] = useState<ExamType | null>(null)
  const [choosing, setChoosing] = useState<ExamType | null>(null)
  const [repeatReason, setRepeatReason] = useState('')
  const [studentQuery, setStudentQuery] = useState('')
  const [picked, setPicked] = useState<CourseStudent | null>(null)
  const [paperExam, setPaperExam] = useState<number | null>(null)

  const create = useMutation({
    mutationFn: (v: { type: ExamType; format: ExamFormat }) =>
      api.post<ExamSummary>(`/courses/${courseId}/exams`, { ...v, reason: repeatReason.trim() || null }),
    onSuccess: (e) => navigate(`/sinavlar/${e.id}/giris`),
  })
  // Silme kalıcı değil: çöp kutusuna gider, 30 gün geri alınabilir.
  const [historyOpen, setHistoryOpen] = useState(false)
  const [deleting, setDeleting] = useState<{ id: number; label: string } | null>(null)
  const [deleteReason, setDeleteReason] = useState('')
  const removeExam = useMutation({
    mutationFn: (v: { id: number; reason: string }) => api.del(`/exams/${v.id}`, { reason: v.reason }),
    onSuccess: () => {
      setDeleting(null)
      setDeleteReason('')
      detail.refetch()
    },
  })

  if (detail.isError) return <Layout><Alert kind="error">{errorMessage(detail.error)}</Alert></Layout>
  if (!detail.data) return <Layout><Spinner /></Layout>
  const { course, exams } = detail.data
  const canEdit = course.canEdit
  const supervised = role === 'Dean' || role === 'DepartmentHead'
  const latest = (t: ExamType) => exams.filter((e) => e.type === t).at(-1)
  const latestCompleted = (t: ExamType) => exams.filter((e) => e.type === t && e.isCompleted).at(-1)
  const termEnabled = exams.filter((e) => e.isCompleted).length >= 2
  const sameType = choosing ? exams.filter((e) => e.type === choosing) : []
  const blocked = sameType.length > 0 && !repeatReason.trim()
  const pick = (format: ExamFormat) => choosing && !blocked && create.mutate({ type: choosing, format })
  const fold = (x: string) => x.toLocaleLowerCase('tr-TR')
  const shownStudents = (students.data ?? []).filter(
    (s) => !studentQuery.trim() || s.studentNo.includes(studentQuery.trim()) || fold(s.fullName).includes(fold(studentQuery.trim())),
  )

  return (
    <Layout crumbs={[{ label: `${course.code} ${course.name}` }]}>
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="text-2xl font-semibold">{course.name}</h1>
          <p className="mt-1 text-sm text-gray-500">
            {course.code} · {course.academicYear} {seasonLabel[course.season]} · {course.departmentName} · {teachers(course)}
            {course.semester !== null && (
              <span className="ml-2 text-gray-400">
                ({course.semester}. yarıyıl · T/U {course.theoryHours}/{course.practiceHours} · {course.ects} AKTS{course.elective ? ' · Seçmeli' : ''})
              </span>
            )}
          </p>
        </div>
        {!canEdit && (
          <span className="inline-flex items-center gap-2 rounded-full border border-gray-300 bg-white px-3 py-1 text-sm text-gray-600">
            <Eye className="size-4" />{' '}
            {course.termStatus === 'Archived' ? 'Arşivlenmiş dönem · salt okunur' : course.termStatus === 'Closed' ? 'Dönem kapalı · salt okunur' : 'Salt okunur görüntüleme'}
          </span>
        )}
        {canEdit && !course.isResponsible && (
          <span className="inline-flex items-center gap-2 rounded-full border border-blue-200 bg-blue-50 px-3 py-1 text-sm text-blue-700">
            <Users className="size-4" /> Yardımcı öğretim elemanısınız
          </span>
        )}
        <button
          onClick={() => setHistoryOpen(true)}
          className="inline-flex items-center gap-2 rounded-lg border border-gray-300 bg-white px-3 py-1.5 text-sm font-semibold hover:bg-gray-50"
        >
          <History className="size-4" /> İşlem Geçmişi
        </button>
        {course.isResponsible && (
          <button
            onClick={() => navigate(`/dersler/${course.id}/yardimcilar`)}
            className="inline-flex items-center gap-2 rounded-lg border border-gray-300 bg-white px-3 py-1.5 text-sm font-semibold hover:bg-gray-50"
          >
            <Users className="size-4" /> Yardımcı Ata
          </button>
        )}
        <ActiveBadge active={course.active} />
        {course.isResponsible && <CourseActiveToggle course={course} />}
      </div>

      {deleting && (
        <Modal title={`${deleting.label} sınavı silinsin mi?`} subtitle="Sınav çöp kutusuna taşınır, 30 gün içinde geri alabilirsiniz. Gerekçe işlem kaydına yazılır." onClose={() => setDeleting(null)}>
          <textarea
            value={deleteReason}
            onChange={(e) => setDeleteReason(e.target.value)}
            maxLength={500}
            rows={3}
            placeholder="Silme gerekçesi (zorunlu)"
            className="w-full rounded-lg border border-gray-200 bg-white px-3 py-2 text-sm"
          />
          <div className="mt-4 flex justify-end gap-2">
            <Button variant="secondary" onClick={() => setDeleting(null)}>Vazgeç</Button>
            <Button disabled={!deleteReason.trim()} loading={removeExam.isPending} onClick={() => removeExam.mutate({ id: deleting.id, reason: deleteReason.trim() })}>Sınavı Sil</Button>
          </div>
          {removeExam.isError && <div className="mt-3"><Alert kind="error">{errorMessage(removeExam.error)}</Alert></div>}
        </Modal>
      )}
      {removeExam.isError && !deleting && (
        <div className="mt-6">
          <Alert kind="error">{errorMessage(removeExam.error)}</Alert>
        </div>
      )}
      {!course.active && (
        <div className="mt-6">
          <Alert kind="warn">Bu ders pasif; sınav girilemez. Mevcut sınavlar görüntülenebilir. Dersin öğretim elemanı ya da bölüm başkanı gerekçe yazarak aktife alabilir.</Alert>
        </div>
      )}

      <div className="mt-8 grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
        {cards.map(({ type, icon: Icon, tone }) => {
          const exam = latest(type)
          const done = latestCompleted(type)
          const isOpen = open === type
          return (
            <div key={type}>
              <button
                onClick={() => setOpen(isOpen ? null : type)}
                className={`flex w-full flex-col items-center gap-4 rounded-2xl border bg-white px-6 py-8 transition hover:shadow-md ${isOpen ? 'border-blue-500' : 'border-gray-200'}`}
              >
                <span className={`flex size-16 items-center justify-center rounded-2xl ${tone}`}>
                  <Icon className="size-7" />
                </span>
                <span className="flex items-center gap-2 text-[15px]">
                  {examTypeLabel[type]}
                  {exams.filter((e) => e.type === type).length > 1 && (
                    <span className="rounded-full bg-gray-100 px-2 text-xs text-gray-600" title="Tekrar sınavı açılmış; analizlerde en son tamamlanan kullanılır">
                      {exams.filter((e) => e.type === type).length}. giriş
                    </span>
                  )}{' '}
                  {isOpen ? <ChevronUp className="size-4" /> : <ChevronDown className="size-4" />}
                </span>
                {done ? (
                  <span className="text-xs text-gray-600">
                    {done.attendedCount} öğrenci · ort. <b>{fmt(done.mean)}</b> · başarı %{fmt(done.passRate)}
                  </span>
                ) : exam ? (
                  <span className="rounded-full bg-amber-100 px-2 py-0.5 text-xs text-amber-700">Adım {exam.currentStep}/5</span>
                ) : (
                  <span className="text-xs text-gray-400">Giriş yapılmadı</span>
                )}
              </button>
              {isOpen && (
                <div className="mt-3 space-y-2 rounded-2xl border-l-4 border-brand bg-white p-4">
                  {canEdit && (
                    <>
                      <MenuButton icon={<Plus className="size-4" />} onClick={() => setChoosing(type)}>
                        Yeni Sınav Girişi
                      </MenuButton>
                      <MenuButton icon={<Pencil className="size-4" />} disabled={!exam} onClick={() => exam && navigate(`/sinavlar/${exam.id}/giris`)}>
                        Sınavı Düzenle
                      </MenuButton>
                      <MenuButton
                        icon={<Trash2 className="size-4" />}
                        disabled={!exam || removeExam.isPending}
                        onClick={() => exam && setDeleting({ id: exam.id, label: examTypeLabel[type] })}
                      >
                        Sınavı Sil
                      </MenuButton>
                    </>
                  )}
                  <MenuButton icon={<FileText className="size-4" />} disabled={!exam} onClick={() => exam && setPaperExam(exam.id)}>
                    Sınav Kağıdını Görüntüle
                  </MenuButton>
                  <MenuButton icon={<LineChart className="size-4" />} highlight disabled={!done} onClick={() => done && navigate(`/sinavlar/${done.id}/rapor`)}>
                    Analiz
                  </MenuButton>
                </div>
              )}
            </div>
          )
        })}
        <button
          disabled={!termEnabled}
          title={termEnabled ? '' : 'En az iki sınav tamamlanmadan dönem değerlendirmesi açılmaz.'}
          onClick={() => navigate(`/dersler/${courseId}/donem`)}
          className="flex flex-col items-center gap-6 rounded-2xl border border-gray-200 bg-white px-6 py-8 transition enabled:hover:shadow-md disabled:bg-gray-100 disabled:text-gray-400"
        >
          <span className="flex size-16 items-center justify-center rounded-2xl bg-gray-50">
            <BarChart3 className="size-7" />
          </span>
          <span className="text-[15px]">Dönem Değerlendirme</span>
        </button>
      </div>

      {/* Dekan ve bölüm başkanı öğrenci düzeyindeki bilgiyi (ad, numara, puan) görmez. */}
      {!supervised && (
        <section className="mt-8 rounded-2xl border border-gray-200 bg-white">
          <header className="flex items-center justify-between border-b border-gray-100 px-5 py-4">
            <h2 className="font-semibold">Dersin Öğrencileri</h2>
            <div className="flex items-center gap-3">
              <input
                value={studentQuery}
                onChange={(e) => setStudentQuery(e.target.value)}
                placeholder="Öğrenci no ya da ad ara…"
                className="w-56 rounded-lg border border-gray-200 px-3 py-1.5 text-sm"
                aria-label="Öğrenci ara"
              />
              <span className="text-sm text-gray-500">{shownStudents.length}/{students.data?.length ?? 0} öğrenci</span>
            </div>
          </header>
          {students.data?.length === 0 ? (
            <p className="py-8 text-center text-sm text-gray-500">Henüz tamamlanmış sınav yok; öğrenciler sınıf listesi yüklenip sınav tamamlanınca görünür.</p>
          ) : (
            <div className="max-h-96 overflow-auto">
              <table className="w-full text-sm">
                <thead className="sticky top-0 bg-brand-soft text-left">
                  <tr>
                    <th className="px-4 py-2">Öğrenci No</th>
                    <th className="px-4 py-2">Ad Soyad</th>
                    {cards.map((c) => (
                      <th key={c.type} className="px-4 py-2 text-center">{examTypeLabel[c.type]}</th>
                    ))}
                    <th className="px-4 py-2 text-center" title="Vize ve final/bütünleme ağırlıklı dönem sonu harf notu">Harf Notu</th>
                  </tr>
                </thead>
                <tbody>
                  {shownStudents.map((s) => (
                    <tr
                      key={s.studentNo}
                      onClick={() => setPicked(s)}
                      className="cursor-pointer border-t border-gray-100 hover:bg-amber-50"
                      title="Sonuçlarını ve öğrenme çıktısı başarısını gör"
                    >
                      <td className="px-4 py-2 font-mono">{s.studentNo}</td>
                      <td className="px-4 py-2 font-semibold">{s.fullName}</td>
                      {cards.map((c) => {
                        const v = s.scores[c.type]
                        return (
                          <td key={c.type} className="px-4 py-2 text-center">
                            {v === undefined ? <span className="text-gray-300">-</span> : v === null ? <span className="text-xs text-gray-400">Girmedi</span> : fmt(v, 2)}
                          </td>
                        )
                      })}
                      <td className="px-4 py-2 text-center">
                        {s.termLetter ? <span className="rounded bg-gray-100 px-2 py-0.5 text-xs font-semibold">{s.termLetter}</span> : <span className="text-gray-300">-</span>}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </section>
      )}

      {!supervised && picked && <StudentResultsPanel studentNo={picked.studentNo} fullName={picked.fullName} exams={exams} onClose={() => setPicked(null)} />}

      <AiAgreementPanel courseId={course.id} />

      {paperExam !== null && <ExamPaper examId={paperExam} onClose={() => setPaperExam(null)} />}

      {historyOpen && (
        <div className="fixed inset-0 z-40 bg-black/30" onClick={() => setHistoryOpen(false)}>
          <aside
            className="absolute inset-y-0 right-0 flex w-full max-w-3xl flex-col bg-white shadow-xl"
            onClick={(e) => e.stopPropagation()}
            role="dialog"
            aria-label="İşlem Geçmişi"
          >
            <header className="flex items-center justify-between border-b border-gray-100 px-5 py-4">
              <div>
                <h2 className="font-semibold">İşlem Geçmişi</h2>
                <span className="text-sm text-gray-500">Bu dersteki not değişiklikleri ve kritik işlemler</span>
              </div>
              <button onClick={() => setHistoryOpen(false)} className="rounded p-1 hover:bg-gray-100" aria-label="Kapat">
                <X className="size-5" />
              </button>
            </header>
            <div className="min-h-0 flex-1 overflow-auto">
              <AuditTable courseId={course.id} />
            </div>
          </aside>
        </div>
      )}

      <QuestionBank courseId={course.id} />

      <OutcomeTrend courseId={course.id} />

      <section className="mt-8 rounded-2xl border border-gray-200 bg-white">
        <header className="flex items-center justify-between border-b border-gray-100 px-5 py-4">
          <h2 className="font-semibold">Geçmiş Yıllar</h2>
          <span className="text-sm text-gray-500">{course.code} kodlu dersin yıllara göre sonuçları</span>
        </header>
        {(history.data?.length ?? 0) < 2 ? (
          <p className="py-8 text-center text-sm text-gray-500">Bu dersin görüntüleyebildiğiniz başka bir yıla ait kaydı yok.</p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead className="bg-brand-soft text-left">
                <tr>
                  <th className="px-4 py-2">Akademik Yıl</th>
                  <th className="px-4 py-2">Öğretim Elemanı</th>
                  {cards.map((c) => (
                    <th key={c.type} className="px-4 py-2 text-center">{examTypeLabel[c.type]} ort. / başarı</th>
                  ))}
                  <th className="px-4 py-2 text-center">Dönem ort.</th>
                  <th className="px-4 py-2 text-center">Geçme oranı</th>
                </tr>
              </thead>
              <tbody>
                {history.data?.map((h) => (
                  <tr
                    key={h.courseId}
                    onClick={() => navigate(`/dersler/${h.courseId}`)}
                    className={`cursor-pointer border-t border-gray-100 hover:bg-gray-50 ${String(h.courseId) === courseId ? 'font-semibold' : ''}`}
                  >
                    <td className="px-4 py-2">{h.academicYear}</td>
                    <td className="px-4 py-2">{h.instructorName}</td>
                    {cards.map((c) => {
                      const e = h.exams.find((x) => x.type === c.type)
                      return (
                        <td key={c.type} className="px-4 py-2 text-center">
                          {e ? `${fmt(e.mean)} / %${fmt(e.passRate)}` : <span className="text-gray-300">-</span>}
                        </td>
                      )
                    })}
                    <td className="px-4 py-2 text-center">{h.termAverage === null ? <span className="text-gray-300">-</span> : fmt(h.termAverage)}</td>
                    <td className="px-4 py-2 text-center">
                      {h.termPassRate === null ? <span className="text-gray-300">-</span> : `%${fmt(h.termPassRate)} (${h.termStudentCount} öğr.)`}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {choosing && (
        <Modal
          title={`${examTypeLabel[choosing]} için sınav giriş türü seçin`}
          subtitle="Devam etmeden önce hangi sınav türü ile ilerleyeceğinizi belirleyin."
          onClose={() => {
            setChoosing(null)
            setRepeatReason('')
          }}
        >
          <div className="space-y-3">
            {sameType.length > 0 && (
              <div className="space-y-2 rounded-xl border border-amber-200 bg-amber-50 p-4 text-sm">
                <p>
                  Bu derste zaten {sameType.length === 1 ? 'bir' : sameType.length} <b>{examTypeLabel[choosing]}</b> girişi var. Aynı türden ikinci giriş analizlerde karışıklık
                  yaratır: ya eskisini silin ya da gerekçe yazıp <b>{examTypeLabel[choosing]} {sameType.length + 1}</b> (tekrar sınavı) olarak ekleyin. Analizlerde en son tamamlanan
                  kullanılır.
                </p>
                <Button
                  variant="secondary"
                  disabled={removeExam.isPending}
                  onClick={() => {
                    setDeleting({ id: sameType.at(-1)!.id, label: examTypeLabel[choosing] })
                    setChoosing(null)
                  }}
                >
                  <Trash2 className="size-4" /> Eskisini çöp kutusuna taşı
                </Button>
                <textarea
                  value={repeatReason}
                  onChange={(e) => setRepeatReason(e.target.value)}
                  rows={2}
                  placeholder="Ya da tekrar sınavı gerekçesi (ör. sınav iptal edildi, yeniden yapıldı)…"
                  className="w-full rounded-lg border border-gray-200 bg-white px-3 py-2"
                  aria-label="Tekrar sınavı gerekçesi"
                />
              </div>
            )}
            <FormatOption
              icon={<FileCheck2 className="size-4" />}
              title="Çoktan Seçmeli"
              text="Optik ve cevap anahtarı odaklı akışa devam edin."
              disabled={blocked}
              onClick={() => pick('MultipleChoice')}
            />
            <FormatOption
              icon={<Pencil className="size-4" />}
              title="Açık Uçlu"
              text="Soru bazlı puanları tek tek ya da Excel ile girerek klasik sınav değerlendirmesi yapın."
              disabled={blocked}
              onClick={() => pick('OpenEnded')}
            />
            <FormatOption
              icon={<ClipboardCheck className="size-4" />}
              title="Karma"
              text="Çoktan seçmeli kısım optikten okunur; klasik soruların puanlarını tek tek ya da Excel ile girersiniz."
              disabled={blocked}
              onClick={() => pick('Mixed')}
            />
            {create.isError && <Alert kind="error">{errorMessage(create.error)}</Alert>}
          </div>
        </Modal>
      )}
    </Layout>
  )
}

function MenuButton({ icon, children, onClick, disabled, highlight }: { icon: React.ReactNode; children: React.ReactNode; onClick: () => void; disabled?: boolean; highlight?: boolean }) {
  return (
    <button
      onClick={onClick}
      disabled={disabled}
      className={`flex w-full items-center gap-2 rounded-lg border px-3 py-2 text-sm font-semibold transition disabled:cursor-not-allowed disabled:opacity-40 ${
        highlight ? 'border-brand bg-brand/70 hover:bg-brand' : 'border-gray-200 bg-white hover:bg-gray-50'
      }`}
    >
      {icon} {children}
    </button>
  )
}

function FormatOption({ icon, title, text, onClick, disabled }: { icon: React.ReactNode; title: string; text: string; onClick: () => void; disabled?: boolean }) {
  return (
    <button
      onClick={onClick}
      disabled={disabled}
      className="flex w-full items-start gap-4 rounded-xl border border-gray-200 bg-gray-50 p-5 text-left enabled:hover:bg-white disabled:cursor-not-allowed disabled:opacity-40"
    >
      <span className="mt-1">{icon}</span>
      <span>
        <span className="block text-sm font-medium">{title}</span>
        <span className="mt-1 block text-xs text-gray-600">{text}</span>
      </span>
    </button>
  )
}

/** Sınav kağıdı yan panelde: kitapçık seçilir, sayfa yakınlaştırılır/uzaklaştırılır, indirilir. */
function ExamPaper({ examId, onClose }: { examId: number; onClose: () => void }) {
  const exam = useQuery({ queryKey: ['exam', String(examId)], queryFn: () => api.get<ExamDetail>(`/exams/${examId}`) }).data
  const [booklet, setBooklet] = useState('')
  const docs = exam?.documents ?? []
  const paper = docs.find((d) => d.booklet === booklet) ?? docs[0]
  return (
    <PaperDrawer title="Sınav Kağıdı" onClose={onClose}>
      {!exam ? <Spinner /> : !paper ? (
        <div className="p-3"><Alert kind="info">Bu sınav için kağıt yüklenmemiş.</Alert></div>
      ) : (
        <div className="flex h-full flex-col">
          {docs.length > 1 && (
            <div className="flex flex-wrap gap-2 border-b border-gray-200 p-2">
              {docs.map((d) => <Button key={d.booklet} variant={d.booklet === paper.booklet ? 'primary' : 'secondary'} onClick={() => setBooklet(d.booklet)}>Kitapçık {d.booklet}</Button>)}
            </div>
          )}
          <div className="min-h-0 flex-1"><PaperViewer key={paper.booklet} examId={examId} booklet={paper.booklet} fileName={paper.fileName} /></div>
        </div>
      )}
    </PaperDrawer>
  )
}
