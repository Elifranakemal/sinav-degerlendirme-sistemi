// Backend sözleşmesi (backend/Sds.Api/Dtos/Dtos.cs ile birebir).

export type ExamType = 'Midterm' | 'Midterm2' | 'Midterm3' | 'Final' | 'Makeup'
export type ExamFormat = 'MultipleChoice' | 'OpenEnded' | 'Mixed'
export type MatchStatus = 'Matched' | 'FuzzyMatched' | 'OnlyInOptic' | 'OnlyInList'
export type ResetStatus = 'Pending' | 'Approved' | 'Rejected'
export type TermSeason = 'Fall' | 'Spring'
/** Kapalı/arşiv dönemin dersleri salt okunurdur; kapanışta notlandırma kuralı döneme dondurulur. */
export type TermStatus = 'Open' | 'Closed' | 'Archived'
export const seasonLabel: Record<TermSeason, string> = { Fall: 'Güz', Spring: 'Bahar' }
export const termStatusLabel: Record<TermStatus, string> = { Open: 'Açık', Closed: 'Kapalı', Archived: 'Arşiv' }
export interface Term {
  academicYear: string
  season: TermSeason
  status: TermStatus
  courseCount: number
  closedAt: string | null
  archivedAt: string | null
  /** Dondurulan notlandırma kuralının özeti (açık dönemde null). */
  gradingSnapshot: string | null
  students: number
  meanScore: number | null
  passRate: number | null
}
export type ProjectKind = 'Project' | 'Homework' | 'Quiz' | 'Practice'
export const projectKindLabel: Record<ProjectKind, string> = { Project: 'Proje', Homework: 'Ödev', Quiz: 'Quiz', Practice: 'Uygulama' }
export interface ExamComponent {
  id: number
  kind: ProjectKind
  name: string
  weight: number
}
export type UserRole = 'Admin' | 'Dean' | 'DepartmentHead' | 'Instructor'

export interface User {
  id: number
  email: string
  fullName: string
  role: UserRole
  facultyId: number | null
  facultyName: string | null
  departmentId: number | null
  departmentName: string | null
  isActive: boolean
  mustChangePassword: boolean
  /** Hesabın girebildiği paneller; birden çoksa girişte seçilir. `role` oturumun aktif panelidir. */
  roles: UserRole[]
  /** Bölüm başkanı/dekan ayrıca ders veriyor. */
  alsoInstructor: boolean
  /** Admin bu hesaba gerekçeyle geçtiyse adminin adı ve gerekçe; e-posta bu durumda gizlidir. */
  impersonatedBy?: string | null
  impersonationReason?: string | null
}

/** Panel seçimi ve üst çubuktaki geçiş için adlar. */
export const panelLabel: Record<UserRole, string> = {
  Admin: 'Yönetim Paneli',
  Dean: 'Dekanlık Paneli',
  DepartmentHead: 'Bölüm Başkanlığı Paneli',
  Instructor: 'Öğretim Elemanı Paneli',
}

/** Birden çok paneli olan kullanıcı girişte seçim sayfasına gider. */
export const afterLogin = (u: User) => ((u.roles?.length ?? 0) > 1 ? '/panel-sec' : '/')

export interface Course {
  id: number
  code: string
  name: string
  academicYear: string
  departmentId: number
  departmentName: string
  /** Bologna'dan aktarılan ders bölüm başkanı atayana kadar atanmamış (null) olabilir. */
  instructorId: number | null
  instructorName: string
  canEdit: boolean
  /** Pasif derse sınav girilmez; bölüm başkanı ya da dersin öğretim elemanı gerekçeyle değiştirir. */
  active: boolean
  /** Dersin sorumlu öğretim elemanı mi (yardımcı değil): yardımcı atar, öğrenme çıktılarını düzenler, dersi siler. */
  isResponsible: boolean
  /** İsteğe bağlı ikinci öğretim elemanı: sorumluyla aynı yetkide. */
  coInstructorId: number | null
  coInstructorName: string
  semester: number | null
  theoryHours: number | null
  practiceHours: number | null
  ects: number | null
  elective: boolean
  season: TermSeason
  termStatus: TermStatus
  /** Vize 1, 2, 3 payları (yüzde, toplam 100). */
  midtermShares?: number[] | null
}

/** Dersin öğretim elemanları: "A", "A · İkinci öğretim elemanı: B" ya da "Atanmamış" (sunucudaki CourseService.Teachers ile aynı). */
export const teachers = (c: Pick<Course, 'instructorName' | 'coInstructorName'>) =>
  !c.instructorName ? 'Atanmamış' : c.coInstructorName ? `${c.instructorName} · İkinci öğretim elemanı: ${c.coInstructorName}` : c.instructorName

export interface BolognaProgram {
  id: string
  name: string
  faculty: string
  level: string
}

export interface CourseCatalogItem {
  code: string
  name: string
  semester: number
  elective: boolean
  ects: number
}
export interface CourseCatalog {
  academicYear: string
  season: TermSeason
  available: boolean
  courses: CourseCatalogItem[]
}

export interface BolognaPreviewRow {
  code: string
  name: string
  semester: number
  theoryHours: number
  practiceHours: number
  ects: number
  elective: boolean
  outcomes: string[]
  status: 'Yeni' | 'Güncellenecek' | 'Aynı'
  changes: string[]
  teachers: string | null
}

export interface BolognaPreview {
  programId: string
  programName: string
  academicYear: string
  rows: BolognaPreviewRow[]
}

export interface BolognaImportResult {
  created: number
  updated: number
  unchanged: number
  notes: string[]
}

/** Sistem günlüğü satırı: API'ye gelen bir istek (yalnız admin). */
export interface RequestLog {
  id: number
  at: string
  userName: string | null
  role: string | null
  method: string
  path: string
  status: number
  durationMs: number
  ip: string | null
  userAgent: string | null
}

export interface AuditLog {
  id: number
  at: string
  userName: string
  action: string
  course: string | null
  exam: string | null
  subject: string | null
  oldValue: string | null
  newValue: string | null
  reason: string | null
}

export interface CourseAssistant {
  userId: number
  fullName: string
  email: string
  assignedAt: string
}

export interface AssistantRequest {
  courseId: number
  courseCode: string
  courseName: string
  academicYear: string
  instructor: string
  userId: number
  fullName: string
  requestedAt: string
}

export interface Instructor {
  id: number
  fullName: string
}

export interface ExamSummary {
  id: number
  type: ExamType
  format: ExamFormat
  questionCount: number
  currentStep: number
  isCompleted: boolean
  createdAt: string
  attendedCount: number
  mean: number | null
  passRate: number | null
}

export interface Outcome {
  id: number
  orderNo: number
  description: string
}

export interface CourseDetail {
  course: Course
  exams: ExamSummary[]
  outcomes: Outcome[]
  /** Dersin Bologna'daki, henüz derse eklenmemiş öğrenme çıktıları. */
  catalogOutcomes: string[]
}

export interface CourseStudent {
  studentNo: string
  fullName: string
  scores: Partial<Record<ExamType, number | null>>
  termLetter?: string | null
}

export interface Question {
  booklet: string
  no: number
  points: number
  /** Puanı elle/Excel'le girilen (klasik) soru: açık uçluda hepsi, karmada çoktan seçmeli sorulardan sonrakiler. */
  open: boolean
}

export interface AnswerKey {
  booklet: string
  answers: string[]
}

export interface QuestionOutcome {
  booklet: string
  questionNo: number
  learningOutcomeId: number
}

/** Yapay zekanın sınav kağıdına göre önerdiği soru–çıktı eşleşmeleri (kaydedilmemiş). */
export interface OutcomeSuggestion {
  model: string
  booklet: string
  /** İki değerlendirmenin de önerdiği eşleşmeler: otomatik işaretlenir. */
  links: QuestionOutcome[]
  /** Yalnız bir değerlendirmenin önerdiği eşleşmeler: işaretlenmez, vurgulanır. */
  uncertain: QuestionOutcome[]
  outcomes: Outcome[]
  notes: { questionNo: number; summary: string; reason: string }[]
  warnings: string[]
}

export interface ExamDetail {
  id: number
  courseId: number
  courseCode: string
  courseName: string
  type: ExamType
  format: ExamFormat
  maxScore: number
  bookletCount: number
  allowMultipleCorrect: boolean
  currentStep: number
  isCompleted: boolean
  canEdit: boolean
  questions: Question[]
  answerKeys: AnswerKey[]
  questionOutcomes: QuestionOutcome[]
  documentName: string | null
  /** Kitapçık başına soru kağıdı. */
  documents: { booklet: string; fileName: string }[]
  components: ExamComponent[]
  isResponsible: boolean
  /** Sonuçların ilk kesinleştiği an; doluysa not değişikliği gerekçe ister. */
  finalizedAt: string | null
  /** Öğretim elemanının değerlendirme ve iyileştirme notu. */
  improvementNote: string | null
  /** Dersin dönemine geçerli harf notu ölçeği (alt sınıra göre azalan). */
  letterScale: { letter: string; min: number }[] | null
}

export interface OutcomeYear { academicYear: string; orderNo: number; description: string; rate: number | null; targetMet: boolean | null; programLinks: string }
export interface OutcomeTrend { description: string; years: OutcomeYear[] }
/** Yıllar arası ÖÇ karşılaştırması; changes: tanımı ya da PÇ ilişkisi değişen ÖÇ'ler. */
export interface OutcomeComparison { years: string[]; outcomes: OutcomeTrend[]; changes: string[] }
export interface CourseHistoryRow {
  courseId: number
  academicYear: string
  instructorName: string
  exams: ExamSummary[]
  termStudentCount: number
  termAverage: number | null
  termPassRate: number | null
}

export interface ExamStudent {
  id: number
  studentNo: string
  fullName: string
  booklet: string
  rawAnswers: string
  opticLine: number | null
  inOptic: boolean
  inClassList: boolean
  rawScore: number
  /** Ek not id -> 100 üzerinden not */
  componentScores: Record<number, number>
  bonus: number
  adjustedScore: number | null
  finalScore: number
  questionScores: Record<string, number>
  markedFailed: boolean
}

export interface UploadResult {
  opticRows: number
  classListRows: number
  warnings: string[]
  answerKeyDetected: boolean
  questionCount: number
}

export interface OpticRow {
  line: number
  studentNo: string
  fullName: string
  booklet: string
  answers: string
}

export interface PreviousEvaluation {
  examId: number
  academicYear: string
  instructorName: string
  type: ExamType
  createdAt: string
  note: string
  /** O sınavın ortalaması (maksimum puanın yüzdesi) ve geçme oranı. */
  meanPercent: number | null
  passRate: number | null
}

export interface MatchRow {
  studentId: number
  status: MatchStatus
  studentNo: string
  fullName: string
  booklet: string
  opticLine: number | null
  manual: boolean
  markedFailed: boolean
  /** Listede bulunamayan optik satırı için önerilen liste öğrencisi (hoca onaylarsa eşleşir). */
  suggestedStudentId: number | null
  suggestionReason: string | null
  /** Sınava girmeme nedeni (ör. "Mazeretli" ya da hocanın yazdığı). */
  absenceReason: string | null
  /** Olası yanlış eşleşme: optikteki ad listedeki adla uyuşmuyor. */
  warning: string | null
  /** Vizeye girmiş, bu sınava girmemiş, nedeni yazılmamış: hoca karar vermeli (onaylamak için gerekli). */
  priorAttended: boolean
}

export interface SummaryStats {
  count: number
  mean: number
  median: number
  stdDev: number
  min: number
  max: number
}

export interface QuestionStat {
  booklet: string
  no: number
  points: number
  studentCount: number
  successRate: number
  averageScore: number
  correctAnswer: string
  options: Record<string, number>
  /** Düzeltilmiş madde-toplam korelasyonu; en az 30 öğrenci yoksa ya da herkes aynı puanı aldıysa null. */
  discrimination: number | null
}

/** Kitapçık başına Cronbach alfa; öğrenci sayısı yetersizse null. */
export interface Reliability {
  booklet: string
  studentCount: number
  alpha: number | null
}

export type MeasureStatus = 'Planned' | 'Applied'
export interface Measure {
  id: number
  text: string
  outcomeId: number | null
  outcomeNo: number | null
  outcomeDescription: string | null
  status: MeasureStatus
  createdAt: string
  createdBy: string
  before: number | null
  after: number | null
  afterYear: string | null
}

export interface OutcomeStat {
  id: number
  orderNo: number
  description: string
  questionNos: Record<string, number[]>
  /** null: bu sınavda ölçülmedi (bağlı soru yok); %0 başarı değildir. */
  successRate: number | null
  achievedCount: number
  measuredCount: number
  achievedRate: number | null
  targetMet: boolean | null
  /** Soru eşiği yöntemi (Pamukkale tarzı). */
  questionThresholdRate: number | null
}

export interface StudentReport {
  studentNo: string
  fullName: string
  booklet: string
  score: number
  answers: { no: number; answer: string; correct: boolean; score: number; open: boolean }[]
  outcomeRates: Record<string, number>
  studentId: number
  /** "Kaldı" işaretli (sınav puanı 0). */
  markedFailed: boolean
  /** Cevapları optikten geldi (elle değiştirilemez; Not Düzenleme adımında düzeltilir). */
  fromOptic: boolean
}

/** Sınava girmeyen öğrenci ve eşleştirme adımında belirtilen nedeni. */
export interface AbsentStudent {
  studentId: number
  studentNo: string
  fullName: string
  reason: string | null
}

export interface ExamReport {
  examId: number
  courseId: number
  courseCode: string
  courseName: string
  type: ExamType
  format: ExamFormat
  booklets: string[]
  maxScore: number
  enrolledCount: number
  attendedCount: number
  passRate: number
  stats: SummaryStats
  distribution: { label: string; count: number }[]
  questions: QuestionStat[]
  outcomes: OutcomeStat[]
  students: StudentReport[]
  reliability: Reliability[]
  passThreshold: number
  outcomeTarget: number
  absent: AbsentStudent[] | null
  /** Optikteki "ek alan"ın adı (şablonda tanımlıysa). */
  extraLabel: string | null
  extraIsIdentity: boolean
  header: ReportHeader | null
  exemplars: Exemplar[] | null
}

/** Rapor üst bilgisi: yıl, dönem, fakülte, bölüm, öğretim elemanı, rapor tarihi. */
export interface ReportHeader {
  academicYear: string
  season: string
  faculty: string
  department: string
  instructor: string
  reportDate: string
}

/** Yüksek / Orta / Düşük başarıyı temsil eden örnek kâğıt. */
export interface Exemplar {
  level: 'Yüksek' | 'Orta' | 'Düşük'
  studentId: number
  studentNo: string
  fullName: string
  score: number
}

export interface BankQuestion {
  examId: number
  /** Soru kimliği: aynı kodlu sorular yıllar arası aynı soru sayılır. */
  code: string | null
  canEdit: boolean
  academicYear: string
  type: ExamType
  booklet: string
  no: number
  points: number
  successRate: number
  discrimination: number | null
  outcomes: string
  /** Sınavda geçtiği kitapçık ve soru numaraları: kitapçıklardaki aynı soru tek satır (ör. "A-5 · B-3"). */
  places: string
}

/** Kitapçık karşılaştırması: baseNo 0 ise soru temel kitapçıkta yok (farklı soru). */
export interface BookletMatch {
  baseBooklet: string
  summary: string[]
  pairs: { booklet: string; no: number; baseNo: number }[]
  model: string
}

export interface TermRow {
  studentNo: string
  fullName: string
  midterm: number | null
  final: number | null
  makeup: number | null
  average: number | null
  letter: string
  passed: boolean
  conditional: boolean
  /** Bütünleme puanı var ama vize+final sonucu DC üstü olduğu için hesaba katılmadı. */
  makeupIgnored?: boolean
  /** Öğrencinin dönem ÖÇ başarısı (vize + final/bütünleme birleşik), ÖÇ kimliğine göre. */
  outcomeRates?: Record<string, number> | null
}

export interface TermEvaluation {
  courseId: number
  courseCode: string
  courseName: string
  midtermWeight: number
  finalWeight: number
  rows: TermRow[]
  letterDistribution: Record<string, number>
  stats: SummaryStats
  outcomes: TermOutcome[]
  passThreshold: number
  outcomeTarget: number
}

export interface AiAgreementRow {
  examId: number | null
  type: ExamType | null
  questions: number
  primaryHits: number
  exactMatches: number
  kappa: number | null
}
/** Yapay zekâ ÖÇ önerisi ile öğretim elemanı kararının uyumu. */
export interface AiAgreement {
  total: AiAgreementRow
  exams: AiAgreementRow[]
  models: string[]
}

/** Dönem içi ÖÇ; null: o sınavda (ya da hiç) ölçülmedi. */
export interface TermOutcome {
  id: number
  orderNo: number
  description: string
  midterm: number | null
  final: number | null
  makeup: number | null
  term: number | null
  achievedCount: number
  measuredCount: number
  achievedRate: number | null
  targetMet: boolean | null
}

export interface MudekContribution {
  courseId: number
  courseCode: string
  courseName: string
  outcomeNo: number
  outcomeDescription: string
  achievedRate: number | null
  measuredCount: number
}
export interface MudekProgramOutcome {
  no: number
  description: string
  rate: number | null
  targetMet: boolean | null
  measuredCount: number
  contributions: MudekContribution[]
}
export interface MudekReport {
  department: string
  academicYear: string
  target: number
  courseCount: number
  evaluatedCourseCount: number
  programOutcomes: MudekProgramOutcome[]
  warnings: string[]
}

export interface OverviewCourse {
  id: number
  code: string
  name: string
  departmentName: string
  instructorName: string
  studentCount: number
  exams: ExamSummary[]
}

export interface OverviewDepartment {
  id: number
  name: string
  courseCount: number
  instructorCount: number
  studentCount: number
  meanScore: number | null
  passRate: number | null
}

export interface Overview {
  scope: string
  academicYear: string
  departments: OverviewDepartment[]
  courses: OverviewCourse[]
}

export interface ResetRequest {
  id: number
  userId: number
  fullName: string
  email: string
  role: UserRole
  departmentName: string | null
  status: ResetStatus
  createdAt: string
  resolvedAt: string | null
  resolvedBy: string | null
  /** Talebi açan istemcinin IP'si (onaylayan teyit ederken bakar). */
  requestIp: string | null
}

export interface Department {
  id: number
  facultyId: number
  code: string
  name: string
  /** Bağlı Bologna programı; null ise bölüm başkanının ilk çekişinde fakülte + bölüm adıyla otomatik aranır. */
  bolognaProgramName: string | null
}

export interface Faculty {
  id: number
  code: string
  name: string
  departments: Department[]
}

export interface GradingSettings {
  midtermWeight: number
  finalWeight: number
  passThreshold: number
  /** ÖÇ hedefi: eşiği geçen öğrenci oranı en az bu yüzdeyse ÖÇ sağlanmış sayılır. */
  outcomeTarget: number
  scale: { letter: string; min: number }[]
  /** Kuralın fakültesi (null genel). inherited: fakültenin kendi kuralı yok, genel kural gösteriliyor. */
  facultyId: number | null
  inherited: boolean
  /** Sürümün yürürlük dönemi; kayıtta boşsa şu anki dönem kullanılır. Önceki dönemler etkilenmez. */
  effectiveYear?: string | null
  effectiveSeason?: TermSeason | null
}

export interface OpticSettings {
  name: string
  studentNoStart: number
  studentNoEnd: number
  examTypeStart: number
  examTypeEnd: number
  nameStart: number
  nameEnd: number
  bookletStart: number
  bookletEnd: number
  answersStart: number
  /** Cevapların son sütunu (dahil); -1 ise satır sonuna kadar. */
  answersEnd: number
  firstLineIsAnswerKey: boolean
  /** Bu numarayla gelen satırlar cevap anahtarıdır (ör. 000000000); kitapçık sütunu hangi kitapçık olduğunu verir. */
  answerKeyStudentNo: string | null
  /** İsteğe bağlı serbest "ek alan" (salon, grup, kimlik no…): -1 ise yok. Kimlik bilgisi sayılır, gizlenen raporlarda maskelenir. */
  extraStart: number
  extraEnd: number
  extraLabel: string | null
  /** Aktif format: okumalar eşitse bu şablon tercih edilir (kapsam başına bir tane). */
  isActive: boolean
  /** Ek alanın hazır türü (kimlik, salon, sira, grup, derskodu); null = serbest. */
  extraKind: string | null
}

/** Ek alan için hazır tür: adı, kaç sütun olacağı, değer biçimi (pattern düzenli ifadesi) ve örnek değerler. */
export interface ExtraKind {
  key: string
  label: string
  minLength: number
  maxLength: number
  pattern: string
  hint: string
  samples: string[]
  /** Kimlik bilgisi sayılır: gizli raporlarda maskelenir. */
  identity: boolean
}

export interface OpticTemplate {
  id: number
  settings: OpticSettings
  hasPendingChange: boolean
  /** Fakülteye özel şablonun fakültesi; null ortak. */
  facultyId: number | null
  facultyName: string | null
  /** Dekan yalnız kendi fakültesinin şablonunu değiştirir. */
  canEdit: boolean
}

export interface OpticChange {
  id: number
  /** null: yeni şablon önerisi */
  templateId: number | null
  current: OpticSettings | null
  proposed: OpticSettings
  requestedBy: string
  requestedAt: string
}

export const examTypeLabel: Record<ExamType, string> = { Midterm: 'Vize', Midterm2: 'Vize 2', Midterm3: 'Vize 3', Final: 'Final', Makeup: 'Bütünleme' }
export const examTypes: ExamType[] = ['Midterm', 'Final', 'Makeup']
export const examFormatLabel: Record<ExamFormat, string> = { MultipleChoice: 'Çoktan Seçmeli', OpenEnded: 'Açık Uçlu', Mixed: 'Karma' }
export const roleLabel: Record<UserRole, string> = {
  Admin: 'Sistem Yöneticisi',
  Dean: 'Dekan',
  DepartmentHead: 'Bölüm Başkanı',
  Instructor: 'Öğretim Elemanı',
}

const TOKEN_KEY = 'sds.token'

export const tokenStore = {
  get: () => {
    try {
      return sessionStorage.getItem(TOKEN_KEY)
    } catch {
      return null
    }
  },
  set: (t: string | null) => {
    try {
      localStorage.removeItem(TOKEN_KEY) // eski sürümden kalan kalıcı belirteci de sil
      if (t) sessionStorage.setItem(TOKEN_KEY, t)
      else sessionStorage.removeItem(TOKEN_KEY)
    } catch {
      /* depolama kapalıysa oturum sayfa ömrüyle sınırlı kalır */
    }
  },
}

export class ApiError extends Error {
  status: number
  constructor(status: number, message: string) {
    super(message)
    this.status = status
  }
}

async function request<T>(method: string, path: string, body?: unknown): Promise<T> {
  const headers: Record<string, string> = {}
  const token = tokenStore.get()
  if (token) headers.Authorization = `Bearer ${token}`
  let payload: BodyInit | undefined
  if (body instanceof FormData) payload = body
  else if (body !== undefined) {
    headers['Content-Type'] = 'application/json'
    payload = JSON.stringify(body)
  }

  const res = await fetch(`/api${path}`, { method, headers, body: payload })
  if (res.status === 401 && path !== '/auth/login') {
    tokenStore.set(null)
    window.location.href = '/giris'
  }
  if (!res.ok) {
    let message = res.status === 403 ? 'Bu işlem için yetkiniz yok.' : `İstek başarısız (${res.status})`
    try {
      const data = await res.json()
      message = data.message ?? data.title ?? message
    } catch {
      /* gövdesiz hata */
    }
    throw new ApiError(res.status, message)
  }
  if (res.status === 204) return undefined as T
  const type = res.headers.get('Content-Type') ?? ''
  return (type.includes('json') ? res.json() : res.blob()) as Promise<T>
}

export const api = {
  get: <T>(path: string) => request<T>('GET', path),
  post: <T>(path: string, body?: unknown) => request<T>('POST', path, body),
  put: <T>(path: string, body?: unknown) => request<T>('PUT', path, body),
  del: <T>(path: string, body?: unknown) => request<T>('DELETE', path, body),
}

export function saveBlob(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = fileName
  a.click()
  URL.revokeObjectURL(url)
}

export async function download(path: string, fileName: string) {
  saveBlob(await api.get<Blob>(path), fileName)
}

// ---------- Analiz gönderme ----------
export interface AnalysisExam {
  examId: number
  type: ExamType
  isCompleted: boolean
  hasNote: boolean
  sentAt: string | null
  sentNote: string | null
}
export interface AnalysisRequestRow {
  id: number
  type: ExamType | null
  requestedBy: string
  requestedAt: string
  note: string | null
}
export interface AnalysisInboxRow {
  courseId: number
  code: string
  name: string
  academicYear: string
  instructor: string
  exams: AnalysisExam[]
  openRequests: AnalysisRequestRow[]
}
