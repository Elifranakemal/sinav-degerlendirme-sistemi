using Sds.Api.Domain;
using Sds.Api.Services;

namespace Sds.Api.Dtos;

// --- Hesap ---
public record LoginRequest(string Email, string Password);
/// <param name="Role">Oturumun aktif paneli (rolü).</param>
/// <param name="Roles">Hesabın girebildiği paneller; birden çoksa girişte seçilir, üst çubuktan geçilir.</param>
public record UserDto(
    int Id, string Email, string FullName, UserRole Role,
    int? FacultyId, string? FacultyName, int? DepartmentId, string? DepartmentName, bool IsActive, bool MustChangePassword,
    List<UserRole>? Roles = null, bool AlsoInstructor = false, string? ImpersonatedBy = null, string? ImpersonationReason = null);
public record SwitchRoleRequest(UserRole Role);
/// <summary>Admin, gerekçe yazarak bir kullanıcının hesabına geçer (bkz. AccountService.ImpersonateAsync).</summary>
public record ImpersonateRequest(int UserId, string Reason);
/// <summary>Çöp kutusundaki ders ya da sınav; Kind: "Course" | "Exam". PurgeAt sonrası kalıcı silinir.</summary>
public record TrashItemDto(string Kind, int Id, int CourseId, string Title, string Detail, DateTime DeletedAt, DateTime PurgeAt);
public record LoginResponse(string Token, UserDto User);
/// <summary>Şifremi unuttum: kullanıcı yeni şifresini kendisi belirler, yetkili onaylar.</summary>
public record ForgotPasswordRequest(string Email, string NewPassword);
public record ResetLinkRequest(string Email);
public record ResetPasswordRequest(string Token, string NewPassword);
public record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public record ResetRequestDto(
    int Id, int UserId, string FullName, string Email, UserRole Role, string? DepartmentName,
    ResetStatus Status, DateTime CreatedAt, DateTime? ResolvedAt, string? ResolvedBy, string? RequestIp = null);

// --- Ders ---
public record CourseDto(
    int Id, string Code, string Name, string AcademicYear, int DepartmentId, string DepartmentName,
    int? InstructorId, string InstructorName, bool CanEdit, bool Active, bool IsResponsible,
    int? CoInstructorId = null, string CoInstructorName = "", int? Semester = null, int? TheoryHours = null, int? PracticeHours = null,
    int? Ects = null, bool Elective = false, TermSeason Season = TermSeason.Fall, TermStatus TermStatus = TermStatus.Open,
    List<int>? MidtermShares = null);
public record AssistantDto(int UserId, string FullName, string Email, DateTime AssignedAt);
/// <summary>Bölüm başkanı yardımcı listesi: bölümündeki derslerin görevli yardımcıları.</summary>
public record AssistantRequestDto(int CourseId, string CourseCode, string CourseName, string AcademicYear, string Instructor, int UserId, string FullName, DateTime RequestedAt);
/// <summary>Dersi aktif/pasif yapar; gerekçe zorunludur ve işlem kaydına yazılır.</summary>
public record SetCourseActiveRequest(bool Active, string? Reason);
public record DecisionRequest(string? Note);
public record AddAssistantRequest(int UserId, string? Note = null);
public record CreateCourseRequest(string Code, string Name, string AcademicYear, TermSeason Season = TermSeason.Fall, string? Note = null);
/// <summary>Akademik dönem; GradingSnapshot kapanışta dondurulan kuralın özeti (açık dönemde null).</summary>
/// <summary>Dönem; Students/MeanScore/PassRate tamamlanmış sınavların sonuçlarından (veri yoksa null) dönemleri yan yana karşılaştırmak içindir.</summary>
public record TermDto(string AcademicYear, TermSeason Season, TermStatus Status, int CourseCount, DateTime? ClosedAt, DateTime? ArchivedAt, string? GradingSnapshot, int? FacultyId = null,
    int Students = 0, decimal? MeanScore = null, decimal? PassRate = null);
/// <param name="FacultyId">Admin için: null tüm fakülteler. Dekanda yok sayılır (kendi fakültesi).</param>
/// <param name="Reason">Arşivden çıkarmada zorunlu (yalnız admin); işlem kaydına yazılır.</param>
public record OpenTermRequest(string AcademicYear, TermSeason Season, string Reason, int? FacultyId = null);
public record SetTermStatusRequest(string AcademicYear, TermSeason Season, TermStatus Status, int? FacultyId = null, string? Reason = null);
public record InstructorDto(int Id, string FullName);
public record ExamSummaryDto(
    int Id, ExamType Type, ExamFormat Format, int QuestionCount, int CurrentStep, bool IsCompleted, DateTime CreatedAt,
    int AttendedCount, decimal? Mean, decimal? PassRate);
/// <param name="CatalogOutcomes">Dersin Bologna'daki, henüz derse eklenmemiş öğrenme çıktıları (Kaan).</param>
public record CourseDetailDto(CourseDto Course, List<ExamSummaryDto> Exams, List<OutcomeDto> Outcomes, List<string> CatalogOutcomes);
public record OutcomeDto(int Id, int OrderNo, string Description);
public record CreateOutcomeRequest(string Description);
/// <summary>Dersin öğrencileri: sınavların sınıf listelerinin birleşimi, sınav türüne göre puanları.</summary>
public record CourseStudentDto(string StudentNo, string FullName, Dictionary<ExamType, decimal?> Scores, string? TermLetter = null);
/// <summary>Aynı ders kodunun bir akademik yıldaki sonuçları: her türün son tamamlanan sınavı ve dönem sonu.</summary>
public record CourseHistoryRowDto(
    int CourseId, string AcademicYear, string InstructorName, List<ExamSummaryDto> Exams,
    int TermStudentCount, decimal? TermAverage, decimal? TermPassRate);
/// <summary>Bir ÖÇ'nün bir yıldaki dönem sonucu; Rate = hedefi sağlayan öğrenci oranı (null: ölçülmedi / dönem sonucu yok).</summary>
public record OutcomeYearDto(string AcademicYear, int OrderNo, string Description, decimal? Rate, bool? TargetMet, string ProgramLinks);
/// <summary>Aynı ÖÇ'nün (tanım metnine göre eşleşen) yıllar boyunca seyri; Years eskiden yeniye.</summary>
public record OutcomeTrendDto(string Description, List<OutcomeYearDto> Years);
/// <summary>Yıllar arası ÖÇ karşılaştırması: Changes = ÖÇ tanımı ya da program çıktısı ilişkisi değişen yerler (kullanıcıya gösterilir).</summary>
public record OutcomeComparisonDto(List<string> Years, List<OutcomeTrendDto> Outcomes, List<string> Changes);

// --- Sınav sihirbazı ---
/// <summary>Derste aynı türden sınav varsa <paramref name="Reason"/> zorunlu: tekrar sınavı (ör. Final 2) gerekçesiyle açılır.</summary>
public record CreateExamRequest(ExamType Type, ExamFormat Format, string? Reason = null);
public record QuestionDto(string Booklet, int No, decimal Points, bool Open = false);
public record AnswerKeyDto(string Booklet, List<string> Answers);
public record ExamStudentDto(
    int Id, string StudentNo, string FullName, string Booklet, string RawAnswers, int? OpticLine,
    bool InOptic, bool InClassList, decimal RawScore, Dictionary<int, decimal> ComponentScores, decimal Bonus, decimal? AdjustedScore,
    decimal FinalScore, Dictionary<int, decimal> QuestionScores, bool MarkedFailed);
public record ExamDetailDto(
    int Id, int CourseId, string CourseCode, string CourseName, ExamType Type, ExamFormat Format,
    decimal MaxScore, int BookletCount, bool AllowMultipleCorrect, int CurrentStep, bool IsCompleted, bool CanEdit,
    List<QuestionDto> Questions, List<AnswerKeyDto> AnswerKeys, List<QuestionOutcomeDto> QuestionOutcomes, string? DocumentName, List<ExamDocumentDto> Documents, List<ExamComponentDto> Components,
    bool IsResponsible, DateTime? FinalizedAt, string? ImprovementNote, List<LetterGrades.Band>? LetterScale = null);
/// <summary>İşlem kaydı süzgeçleri (hepsi isteğe bağlı). From/To yerel saat; Season dersin güz/bahar dönemi.</summary>
public record AuditFilter(string? Search = null, string? User = null, string? Action = null, DateTime? From = null, DateTime? To = null,
    string? AcademicYear = null, TermSeason? Season = null);
public record AuditFacetsDto(List<string> Users, List<string> Actions, List<string> Years);
public record AuditLogDto(int Id, DateTime At, string UserName, string Action, string? Course, string? Exam, string? Subject,
    string? OldValue, string? NewValue, string? Reason);
public record ExamComponentDto(int Id, ProjectKind Kind, string Name, int Weight);
public record ExamDocumentDto(string Booklet, string FileName);
public record UploadResultDto(int OpticRows, int ClassListRows, List<string> Warnings, bool AnswerKeyDetected, int QuestionCount);
public record OpticRowDto(int Line, string StudentNo, string FullName, string Booklet, string Answers);
/// <summary>Kitapçık başına anahtar ve soru puanları; kitapçıkların soru sayıları farklı olabilir.</summary>
public record BookletKeyRequest(string Booklet, List<string> Answers, List<decimal> Points);
public record SaveAnswerKeyRequest(decimal MaxScore, bool AllowMultipleCorrect, List<BookletKeyRequest> Booklets, string? Reason = null, List<decimal>? OpenPoints = null, List<int>? OpenNumbers = null);
/// <param name="Reason">Sonuçlar kesinleşmiş sınavda zorunlu değişiklik gerekçesi (aşağıdaki isteklerde de aynı).</param>
public record SaveQuestionsRequest(decimal MaxScore, List<decimal> Points, string? Reason = null);
/// <param name="Warning">Olası yanlış eşleşme (optikteki ad listedeki adla uyuşmuyor).</param>
/// <param name="PriorAttended">Aynı dersin vizesine girmiş, bu sınava girmemiş ve nedeni belirtilmemiş: hoca karar vermeli.</param>
/// <param name="SuggestedStudentId">Listede bulunamayan optik satırı için önerilen liste öğrencisi; hoca onaylarsa eşleşir.</param>
public record MatchRowDto(int StudentId, MatchStatus Status, string StudentNo, string FullName, string Booklet, int? OpticLine, bool Manual, bool MarkedFailed,
    int? SuggestedStudentId = null, string? SuggestionReason = null, string? AbsenceReason = null,
    string? Warning = null, bool PriorAttended = false);
/// <summary>Optikte çıkmayan öğrenci: işaretlemeleri elle girilir (Answers null ise elle giriş kaldırılır) ve/veya "kaldı" işaretlenir.</summary>
public record ManualEntryRequest(string? Booklet, string? Answers, bool MarkedFailed, string? Reason = null, string? AbsenceReason = null);
public record MatchFixRequest(int OpticStudentId, int ListStudentId);
/// <summary>Öğrencinin numara, ad ve (optikten gelen kayıtta) kitapçık harfi düzeltmesi.</summary>
public record StudentInfoRequest(string StudentNo, string FullName, string? Booklet = null, string? Reason = null);
/// <summary>Aynı dersin daha önce yapılmış bir sınavının değerlendirme ve iyileştirme planı (başka öğretim elemanı da yazmış olabilir).</summary>
/// <param name="MeanPercent">O sınavın ortalaması (maksimum puanın yüzdesi) ve geçme oranı: önlemlerin sonraki sınavdaki etkisini görmek için.</param>
public record PreviousEvaluationDto(int ExamId, string AcademicYear, string InstructorName, ExamType Type, DateTime CreatedAt, string Note, decimal? MeanPercent, decimal? PassRate);
/// <summary>İyileştirme önlemi; Before/After hedef çıktının önlemin alındığı yıldaki ve sonraki ilk ölçülen yıldaki başarısı (%).</summary>
public record MeasureDto(int Id, string Text, int? OutcomeId, int? OutcomeNo, string? OutcomeDescription, MeasureStatus Status, DateTime CreatedAt, string CreatedBy,
    decimal? Before, decimal? After, string? AfterYear);
public record SaveMeasureRequest(string Text, int? OutcomeId, MeasureStatus Status = MeasureStatus.Planned);
public record StudentScoreUpdate(int StudentId, decimal? AdjustedScore, decimal Bonus, string? Reason = null);
public record BonusRequest(List<int> StudentIds, decimal Bonus, string? Reason = null);
public record SaveComponentRequest(ProjectKind Kind, string? Name, int Weight, string? Reason = null);
public record ReasonRequest(string? Reason);
/// <param name="Clear">Puanı silinecek (tabloda boşaltılan) soru numaraları.</param>
public record QuestionScoresUpdate(int StudentId, Dictionary<int, decimal> Scores, string? Reason = null, List<int>? Clear = null);
public record QuestionOutcomeDto(string Booklet, int QuestionNo, int LearningOutcomeId);
public record SaveQuestionOutcomesRequest(List<QuestionOutcomeDto> Links);
public record SuggestOutcomesRequest(string Booklet);
public record QuestionNoteDto(int QuestionNo, string Summary, string Reason);
/// <summary>
/// Yapay zekânın önerdiği soru–çıktı eşleşmeleri (kaydedilmez; Kaan). Links: iki değerlendirmenin de önerdikleri;
/// Uncertain: yalnız birinin önerdikleri (işaretlenmez, vurgulanır). Outcomes: Bologna'dan eklenenlerle dersin güncel listesi.
/// </summary>
public record OutcomeSuggestionDto(string Model, string Booklet, List<QuestionOutcomeDto> Links, List<QuestionOutcomeDto> Uncertain,
    List<OutcomeDto> Outcomes, List<QuestionNoteDto> Notes, List<string> Warnings);
/// <param name="Answers">Soru sırasıyla cevaplar; okunamayan "" (öğretim elemanı doldurur).</param>
public record AnswerKeySuggestionDto(string Model, string Booklet, List<string> Answers, List<string> Notes);
/// <param name="Basis">Önerinin dayandığı soru/ÖÇ ve gerçek oranları (sistem hesaplar, yapay zekâ değil).</param>
public record ImprovementSuggestionDto(string Basis, string Suggestion);
public record ImprovementsDto(string Model, List<ImprovementSuggestionDto> Suggestions);
/// <param name="Note">Öğretim elemanının henüz kaydetmediği olabilecek güncel değerlendirme metni (AI önerileri eklenmiş).</param>
public record ExamEvaluationRequest(string? Note);
public record ExamEvaluationDto(string Model, string Text);
public record SaveImprovementNoteRequest(string? Note);
public record FillComponentRequest(List<int> StudentIds, decimal Score, string? Reason = null);
public record ProjectScoresResult(int Updated, List<string> Unknown);

// --- Rapor ---
public record HistogramBin(string Label, int Count);
public record QuestionStatDto(
    string Booklet, int No, decimal Points, int StudentCount, decimal SuccessRate, decimal AverageScore,
    string CorrectAnswer, Dictionary<string, int> Options, decimal? Discrimination,
    decimal? UpperLowerIndex = null, Dictionary<string, int>? UpperOptions = null, Dictionary<string, int>? LowerOptions = null);
/// <param name="Alpha">Cronbach alfa (iç tutarlılık); öğrenci sayısı yetersizse ya da hesaplanamıyorsa null.</param>
public record ReliabilityDto(string Booklet, int StudentCount, decimal? Alpha);
/// <param name="SuccessRate">Sınıf ortalaması: alınan puan / alınabilecek puan. null: bu sınavda çıktıyı ölçen (puanlı) soru yok, "Ölçülmedi"; %0 başarıyla karıştırılmasın.</param>
/// <param name="AchievedCount">ÖÇ'nün sorularından geçme eşiğini alan öğrenci; MeasuredCount: bu ÖÇ'nün sorusu kendi kitapçığında olan öğrenci.</param>
/// <param name="TargetMet">Sağlayan oranı ÖÇ hedefine ulaştı mı; ölçülmediyse null.</param>
/// <param name="QuestionThresholdRate">Soru eşiği yöntemi (Pamukkale tarzı): her sorudan eşiği geçen öğrenci oranlarının ortalaması.</param>
public record OutcomeStatDto(int Id, int OrderNo, string Description, Dictionary<string, List<int>> QuestionNos, decimal? SuccessRate, int AchievedCount,
    int MeasuredCount, decimal? AchievedRate, bool? TargetMet, decimal? QuestionThresholdRate);
public record StudentAnswerDto(int No, string Answer, bool Correct, decimal Score, bool Open = false);
public record StudentReportDto(string StudentNo, string FullName, string Booklet, decimal Score, List<StudentAnswerDto> Answers, Dictionary<int, decimal> OutcomeRates,
    int StudentId = 0, bool MarkedFailed = false, bool FromOptic = false, string? Extra = null);
/// <summary>Sınava girmeyen (listede olup sonucu olmayan) öğrenci ve eşleştirme adımında belirtilen nedeni.</summary>
public record AbsentStudentDto(int StudentId, string StudentNo, string FullName, string? Reason);
public record ExamReportDto(
    int ExamId, int CourseId, string CourseCode, string CourseName, ExamType Type, ExamFormat Format, List<string> Booklets, decimal MaxScore,
    int EnrolledCount, int AttendedCount, decimal PassRate, SummaryStats Stats,
    List<HistogramBin> Distribution, List<QuestionStatDto> Questions, List<OutcomeStatDto> Outcomes, List<StudentReportDto> Students,
    List<ReliabilityDto> Reliability, int PassThreshold, int OutcomeTarget, List<AbsentStudentDto>? Absent = null,
    ReportHeaderDto? Header = null, List<ExemplarDto>? Exemplars = null, string? ExtraLabel = null, bool ExtraIsIdentity = true);
/// <summary>Rapor üst bilgisi (yönerge 5): yıl, dönem, fakülte, bölüm, öğretim elemanı ve rapor tarihi.</summary>
public record ReportHeaderDto(string AcademicYear, string Season, string Faculty, string Department, string Instructor, DateTime ReportDate);
/// <summary>Yüksek/orta/düşük başarıyı temsil eden örnek kâğıt: Level = Yüksek | Orta | Düşük.</summary>
public record ExemplarDto(string Level, int StudentId, string StudentNo, string FullName, decimal Score);
/// <summary>Soru bankası satırı: aynı ders kodunun görünür yıllardaki tamamlanmış sınavlarının bir sorusu ve başarısı.</summary>
public record BankQuestionDto(int ExamId, string AcademicYear, ExamType Type, string Booklet, int No, string? Code, decimal Points, decimal SuccessRate,
    decimal? Discrimination, string Outcomes, bool CanEdit, string Places = "");
public record SetQuestionCodeRequest(string? Code);
/// <param name="BaseNo">Temel kitapçıktaki aynı soru; 0: bu soru temelde yok (farklı soru).</param>
public record BookletPairDto(string Booklet, int No, int BaseNo);
public record BookletMatchDto(string BaseBooklet, List<string> Summary, List<BookletPairDto> Pairs, string Model);

public record TermRowDto(string StudentNo, string FullName, decimal? Midterm, decimal? Final, decimal? Makeup, decimal? Average, string Letter, bool Passed, bool Conditional,
    Dictionary<int, decimal>? OutcomeRates = null, bool MakeupIgnored = false);
/// <summary>Dönem içi ÖÇ: sınav başına sınıf başarısı ve öğrenci bazında ağırlıklı birleştirme (ölçülmeyen sınavın ağırlığı dağıtılır).</summary>
/// <param name="Term">Öğrencilerin dönem ÖÇ yüzdelerinin ortalaması; hiçbir sınavda ölçülmediyse null.</param>
public record TermOutcomeDto(int Id, int OrderNo, string Description, decimal? Midterm, decimal? Final, decimal? Makeup, decimal? Term,
    int AchievedCount, int MeasuredCount, decimal? AchievedRate, bool? TargetMet);
/// <summary>Yapay zekâ ÖÇ önerisi ile öğretim elemanının kaydettiği eşleşmenin uyumu (yalnız tamamlanmış sınavlar).</summary>
/// <param name="PrimaryHits">Birincil önerinin hocanın ÖÇ'leri arasında olduğu soru sayısı.</param>
/// <param name="ExactMatches">Önerilen ÖÇ kümesi (birincil + ikincil) hocanınkiyle birebir aynı olan soru sayısı.</param>
/// <param name="Kappa">Soru × ÖÇ "bağlı mı" kararları üzerinden Cohen κ.</param>
public record AiAgreementRowDto(int? ExamId, ExamType? Type, int Questions, int PrimaryHits, int ExactMatches, decimal? Kappa);
public record AiAgreementDto(AiAgreementRowDto Total, List<AiAgreementRowDto> Exams, List<string> Models);
public record TermEvaluationDto(int CourseId, string CourseCode, string CourseName, int MidtermWeight, int FinalWeight, List<TermRowDto> Rows, Dictionary<string, int> LetterDistribution, SummaryStats Stats,
    List<TermOutcomeDto> Outcomes, int PassThreshold, int OutcomeTarget);

// --- MÜDEK: program çıktısı başarısı ---
/// <summary>Bir dersin bir ÖÇ'sünün PÇ'ye katkısı; AchievedRate o dersin dönem ÖÇ sonucudur (ölçülmediyse null).</summary>
public record MudekContributionDto(int CourseId, string CourseCode, string CourseName, int OutcomeNo, string OutcomeDescription, decimal? AchievedRate, int MeasuredCount);
/// <param name="Rate">Ölçülen katkıların sağlayan-öğrenci oranlarının ortalaması (her ÖÇ eşit ağırlıkta).</param>
public record MudekProgramOutcomeDto(int No, string Description, decimal? Rate, bool? TargetMet, int MeasuredCount, List<MudekContributionDto> Contributions);
public record MudekReportDto(string Department, string AcademicYear, int Target, int CourseCount, int EvaluatedCourseCount,
    List<MudekProgramOutcomeDto> ProgramOutcomes, List<string> Warnings);

// --- Dekan / bölüm başkanı görünümü ---
public record OverviewCourseDto(
    int Id, string Code, string Name, string DepartmentName, string InstructorName, int StudentCount,
    List<ExamSummaryDto> Exams);
public record OverviewDepartmentDto(int Id, string Name, int CourseCount, int InstructorCount, int StudentCount, decimal? MeanScore, decimal? PassRate);
public record OverviewDto(string Scope, string AcademicYear, List<OverviewDepartmentDto> Departments, List<OverviewCourseDto> Courses);

// --- Yönetim ---
public record FacultyDto(int Id, string Code, string Name, List<DepartmentDto> Departments);
public record DepartmentDto(int Id, int FacultyId, string Code, string Name, string? BolognaProgramName = null);
public record SaveFacultyRequest(string Code, string Name);
public record SaveDepartmentRequest(int FacultyId, string Code, string Name);
public record CreateUserRequest(string Email, string FullName, UserRole Role, int? FacultyId, int? DepartmentId, bool AlsoInstructor = false);
public record UpdateUserRequest(string FullName, UserRole Role, int? FacultyId, int? DepartmentId, bool IsActive, bool AlsoInstructor = false);
public record AssignInstructorRequest(int InstructorId);
/// <summary>İkinci öğretim elemanı; null kaldırır.</summary>
public record AssignCoInstructorRequest(int? InstructorId);
/// <summary>Vize 1, 2, 3 payları (yüzde, toplam 100); vize payının kendi içindeki dağılımı.</summary>
public record SetMidtermSharesRequest(List<int> Shares, string? Reason = null);

// --- Bologna ---
public record BolognaProgramDto(string Id, string Name, string Faculty, string Level);
public record SetBolognaProgramRequest(string? ProgramId);
/// <param name="Status">Yeni / Güncellenecek / Aynı (bu yılın dersleriyle karşılaştırma).</param>
/// <param name="Teachers">Dersin (yoksa geçen yılın) öğretim elemanları; yeni ders bunlarla açılır.</param>
public record BolognaPreviewRowDto(string Code, string Name, int Semester, int TheoryHours, int PracticeHours, int Ects, bool Elective,
    List<string> Outcomes, string Status, List<string> Changes, string? Teachers);
/// <summary>Ders açma talebi için Bologna dersleri: aktif akademik yıl/dönem ve (aramaya uyan) dersler. Ulaşılamazsa Courses boş, Available false.</summary>
public record CourseCatalogDto(string AcademicYear, TermSeason Season, bool Available, List<CourseCatalogItemDto> Courses);
public record CourseCatalogItemDto(string Code, string Name, int Semester, bool Elective, int Ects);
public record BolognaPreviewDto(string ProgramId, string ProgramName, string AcademicYear, List<BolognaPreviewRowDto> Rows);
/// <param name="Instructors">Ders kodu → öğretim elemanı: geçen yıldan hocası bilinmeyen yeni dersler için zorunlu.</param>
public record BolognaImportRequest(string AcademicYear, List<string> Codes, string? Reason = null);
/// <param name="FacultyId">Yalnız admin için; dekanın kendi fakültesi kullanılır.</param>
/// <param name="DepartmentId">Verilirse yalnız fakültenin bu (var olan) bölümü yeniden çekilir.</param>
public record BolognaFacultyImportRequest(string AcademicYear, string? Reason, int? FacultyId = null, int? DepartmentId = null);
/// <summary>Sistem günlüğü satırı (yalnız admin).</summary>
public record RequestLogDto(long Id, DateTime At, string? UserName, string? Role, string Method, string Path, int Status, int DurationMs, string? Ip, string? UserAgent);
public record BolognaImportResultDto(int Created, int Updated, int Unchanged, List<string> Notes);
/// <param name="FacultyId">Kuralın fakültesi (null genel). Inherited: fakültenin kendi kuralı yok, genel kural gösteriliyor; kaydedilince fakülteye özel olur.</param>
public record GradingSettingsDto(int MidtermWeight, int FinalWeight, int PassThreshold, List<LetterGrades.Band> Scale, int OutcomeTarget = 70,
    int? FacultyId = null, bool Inherited = false, string? EffectiveYear = null, TermSeason? EffectiveSeason = null);
public record OpticSettingsDto(
    string Name, int StudentNoStart, int StudentNoEnd, int ExamTypeStart, int ExamTypeEnd, int NameStart, int NameEnd,
    int BookletStart, int BookletEnd, int AnswersStart, bool FirstLineIsAnswerKey, string? AnswerKeyStudentNo, int AnswersEnd = -1,
    int ExtraStart = -1, int ExtraEnd = -1, string? ExtraLabel = null, bool IsActive = false, string? ExtraKind = null, string? Reason = null);
/// <summary>Dekanın fakültesi için aktif şablonu seçmesi (null = otomatik); gerekçe zorunludur.</summary>
public record SetActiveTemplateRequest(int? TemplateId, string? Reason);
/// <param name="FacultyName">Fakülteye özel şablonun fakültesi; null ortak. CanEdit: oturumdaki kullanıcı değiştirebilir/önerebilir.</param>
public record OpticTemplateDto(int Id, OpticSettingsDto Settings, bool HasPendingChange, int? FacultyId = null, string? FacultyName = null, bool CanEdit = true);
/// <param name="Applied">true: dekan kaydetti, hemen uygulandı; false: admin önerisi dekan onayına gitti.</param>
public record OpticSaveResult(bool Applied);
/// <param name="ContentBase64">Örnek optik .txt dosyasının baytları (Türkçe ANSI dosyalar da okunsun diye ham bayt).</param>
public record OpticPreviewRequest(OpticSettingsDto Settings, string ContentBase64);
public record OpticPreviewRowDto(int Line, string StudentNo, string FullName, string ExamType, string Booklet, string Answers, string Extra = "");
/// <param name="Lines">Dosyanın ilk satırları (sütun boyaması için).</param>
public record OpticPreviewDto(List<string> Lines, List<OpticPreviewRowDto> Records, int RecordCount, Dictionary<string, string> Keys, List<int> KeyLines);
/// <param name="TemplateId">Değişen şablon; null ise yeni şablon önerisi (Current da null).</param>
public record OpticChangeDto(int Id, int? TemplateId, OpticSettingsDto? Current, OpticSettingsDto Proposed, string RequestedBy, DateTime RequestedAt);

// ---------- Analiz gönderme ----------
public record SendAnalysisRequest(string? Note);
public record CreateAnalysisRequest(int CourseId, ExamType? Type, string? Note);
public record AnalysisExamDto(int ExamId, ExamType Type, bool IsCompleted, bool HasNote, DateTime? SentAt, string? SentNote);
public record AnalysisRequestDto(int Id, ExamType? Type, string RequestedBy, DateTime RequestedAt, string? Note);
public record AnalysisInboxRowDto(int CourseId, string Code, string Name, string AcademicYear, string Instructor, List<AnalysisExamDto> Exams, List<AnalysisRequestDto> OpenRequests);
