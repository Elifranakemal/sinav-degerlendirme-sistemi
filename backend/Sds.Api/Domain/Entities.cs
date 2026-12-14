namespace Sds.Api.Domain;

public class Faculty
{
    public int Id { get; set; }
    /// <summary>Ders kodlarının ilk iki hanesi (ör. "33").</summary>
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>
    /// Fakültenin aktif optik şablonu (dekan seçer, ortak ya da fakülteye özel olabilir); null = otomatik (sınıf listesiyle en iyi eşleşen).
    /// Okumalar eşitse bu şablon tercih edilir. Şablonun kendisine dokunmaz, başka fakülteleri etkilemez.
    /// </summary>
    public int? ActiveOpticTemplateId { get; set; }
    public List<Department> Departments { get; set; } = new();
}

public class Department
{
    public int Id { get; set; }
    public int FacultyId { get; set; }
    public Faculty Faculty { get; set; } = null!;
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Bologna sitesindeki program kimliği (ör. teknoloji-bilgisayar_muhendisligi-bilgisayar_muhendisligi-lisans); bölüm başkanı seçer.</summary>
    public string? BolognaProgram { get; set; }
    public string? BolognaProgramName { get; set; }
}

/// <summary>Bölümün program çıktısı (PÇ; MÜDEK): Bologna ders ayrıntısındaki ÖÇ×PÇ tablosundan gelir.</summary>
public class ProgramOutcome
{
    public int Id { get; set; }
    public int DepartmentId { get; set; }
    public Department Department { get; set; } = null!;
    public int No { get; set; }
    public string Description { get; set; } = "";
}

/// <summary>
/// Her hesabın tek rolü vardır. Dekan ya da bölüm başkanı ders veriyorsa ayrı bir öğretim elemanı hesabıyla girer.
/// </summary>
public enum UserRole
{
    /// <summary>Sistem yöneticisi: kullanıcılar, roller, fakülte/bölüm, sistem ayarları.</summary>
    Admin = 1,
    /// <summary>Fakültesindeki her şeyi salt okunur görür.</summary>
    Dean = 2,
    /// <summary>Bölümündeki her şeyi salt okunur görür; bölümünün şifre taleplerini ve yeni derslerini onaylar, dersleri hocalara atar.</summary>
    DepartmentHead = 3,
    /// <summary>Yalnız kendi derslerini görür ve yönetir.</summary>
    Instructor = 4,
}

public class User
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string FullName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; }
    /// <summary>Dekanın fakültesi; bölüm başkanı ve öğretim elemanında bölümün fakültesi.</summary>
    public int? FacultyId { get; set; }
    public Faculty? Faculty { get; set; }
    /// <summary>Bölüm başkanı ve öğretim elemanının bölümü.</summary>
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Hesap geçici şifreyle açıldı; kullanıcı kendi şifresini belirleyene kadar sistemi kullanamaz.</summary>
    public bool MustChangePassword { get; set; }
    /// <summary>Bölüm başkanı ya da dekan ayrıca ders veriyor: aynı hesapla öğretim elemanı paneline de geçer (dekanda bölüm zorunlu).</summary>
    public bool AlsoInstructor { get; set; }
    /// <summary>Art arda hatalı şifre sayısı; <see cref="Services.AccountService.MaxFailedLogins"/>'e ulaşınca hesap <see cref="LockedUntil"/>'e kadar kilitlenir.</summary>
    public int FailedLogins { get; set; }
    public DateTime? LockedUntil { get; set; }
    /// <summary>
    /// Oturum damgası: belirtece yazılır, her istekte hesaptakiyle karşılaştırılır. Şifre değişince/sıfırlanınca yenilenir;
    /// böylece çalınmış ya da eski belirteçler süreleri dolmadan geçersizleşir.
    /// </summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public void RotateSecurityStamp() => SecurityStamp = Guid.NewGuid().ToString("N");

    public List<Course> Courses { get; set; } = new();

    /// <summary>Hesabın girebildiği paneller: ana rol ve ders veriyorsa öğretim elemanı.</summary>
    public List<UserRole> Roles() => AlsoInstructor && (Role is UserRole.Dean or UserRole.DepartmentHead) ? [Role, UserRole.Instructor] : [Role];

    /// <summary>Ders verebilir: öğretim elemanı ya da ders veren bölüm başkanı/dekan (ders atama listeleri).</summary>
    public static System.Linq.Expressions.Expression<Func<User, bool>> Teaches =>
        u => u.Role == UserRole.Instructor || (u.AlsoInstructor && (u.Role == UserRole.Dean || u.Role == UserRole.DepartmentHead));

    public const string ResearchAssistantTitle = "Arş. Gör.";

    /// <summary>
    /// Araştırma görevlisi (unvandan; ayrı unvan alanı yok): derse yardımcı olur. Dersin sorumlusu yalnız Bologna onu dersin hocası yazıyorsa
    /// aktarımla ya da bölüm başkanı / dersin hocası elle seçerse olur; kendisi ders açamaz ve geçen yıldan otomatik devralınmaz.
    /// </summary>
    public static System.Linq.Expressions.Expression<Func<User, bool>> IsResearchAssistant => u => u.FullName.StartsWith(ResearchAssistantTitle);

    /// <summary>Dersin sorumlusu/ikinci öğretim elemanı olarak elle seçilebilir: ders verebilen herkes, araştırma görevlisi dahil.</summary>
    public static System.Linq.Expressions.Expression<Func<User, bool>> Leads => Teaches;
}

public enum ResetStatus { Pending = 0, Approved = 1, Rejected = 2 }

public enum TermSeason { Fall = 1, Spring = 2 }
public enum TermStatus { Open = 0, Closed = 1, Archived = 2 }

/// <summary>
/// Akademik dönem (yıl + güz/bahar). Kaydı olmayan dönem açıktır. Kapatılınca o anki notlandırma kuralı <see cref="GradingJson"/>'a
/// dondurulur ve dönemin dersleri salt okunur olur; sonraki kural değişiklikleri o dönemin raporlarını değiştirmez.
/// Kapalı dönem yeniden açılabilir (dondurulan kural bırakılır), arşivlenen dönem kalıcıdır.
/// </summary>
public class AcademicTerm
{
    public int Id { get; set; }
    public string AcademicYear { get; set; } = "";
    public TermSeason Season { get; set; }
    /// <summary>Dönemi kapatan fakülte (dekanlık); null tüm fakülteler (admin). Fakülte kaydı genel kaydın önüne geçer.</summary>
    public int? FacultyId { get; set; }
    public TermStatus Status { get; set; }
    /// <summary>Kapanıştaki <see cref="GradingSettings"/> JSON'u; açık dönemde null (güncel kural geçerli).</summary>
    public string? GradingJson { get; set; }
    public DateTime? ClosedAt { get; set; }
    public DateTime? ArchivedAt { get; set; }
}

/// <summary>Kullanıcı yeni şifresini kendisi belirler; onaylayan yetkili kabul edince geçerli olur.</summary>
public class PasswordResetRequest
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public string NewPasswordHash { get; set; } = "";
    /// <summary>Talebi açan istemcinin IP'si; onaylayan, talebin kullanıcıdan gelip gelmediğini teyit ederken görür.</summary>
    public string? RequestIp { get; set; }
    public ResetStatus Status { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedAt { get; set; }
    public int? ResolvedById { get; set; }
    public User? ResolvedBy { get; set; }
}

public class Course
{
    public int Id { get; set; }
    /// <summary>Okulun ders kodu (ör. "3301651"); ilk iki hane fakülte kodu.</summary>
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Örn. "2026-2027".</summary>
    public string AcademicYear { get; set; } = "";
    public int DepartmentId { get; set; }
    public Department Department { get; set; } = null!;
    /// <summary>Sorumlu öğretim elemanı; Bologna'dan aktarılan ders, bölüm başkanı atayana kadar atanmamış olabilir.</summary>
    public int? InstructorId { get; set; }
    public User? Instructor { get; set; }
    /// <summary>Bölüm başkanının isteğe bağlı atadığı ikinci öğretim elemanı: sorumluyla aynı yetkiye sahiptir.</summary>
    public int? CoInstructorId { get; set; }
    public User? CoInstructor { get; set; }
    /// <summary>Bologna bilgileri: yarıyıl, haftalık teorik/uygulama saati, AKTS ve seçmeli mi (elle açılan derste boş).</summary>
    public int? Semester { get; set; }
    public int? TheoryHours { get; set; }
    public int? PracticeHours { get; set; }
    public int? Ects { get; set; }
    public bool Elective { get; set; }
    /// <summary>Güz ya da bahar; Bologna dersinde yarıyılın tek/çiftliğinden gelir. Ders (yıl, dönem) ile bir <see cref="AcademicTerm"/>'e düşer.</summary>
    public TermSeason Season { get; set; } = TermSeason.Fall;
    /// <summary>
    /// Ders açılınca (Bologna'dan ya da elle) aktiftir. Bölüm başkanı ya da dersin öğretim elemanı gerekçe yazarak pasife çeker;
    /// pasif derse sınav girilmez, genel bakış, analiz ve geçmiş yıllara girmez. Gerekçe işlem kaydındadır.
    /// </summary>
    public bool Active { get; set; } = true;
    /// <summary>Vize 1/2/3'ün vize payı içindeki yüzdeleri ("50,30,20", toplam 100); boşsa vizeler eşit ağırlıklıdır.</summary>
    public string? MidtermShares { get; set; }

    /// <summary>Verilen vizenin vize payındaki göreli ağırlığı (kaydedilmemişse 1: eşit).</summary>
    public int MidtermShareOf(ExamType t)
    {
        var parts = MidtermShares?.Split(',');
        var i = t switch { ExamType.Midterm2 => 1, ExamType.Midterm3 => 2, _ => 0 };
        return parts is { Length: 3 } && int.TryParse(parts[i], out var v) ? v : 1;
    }

    public List<LearningOutcome> Outcomes { get; set; } = new();
    public List<Exam> Exams { get; set; } = new();
    public List<CourseAssistant> Assistants { get; set; } = new();

    /// <summary>Çöp kutusunda: <see cref="Trash.KeepDays"/> gün içinde geri alınabilir, sonra kalıcı silinir. Sorgularda görünmez.</summary>
    public DateTime? DeletedAt { get; set; }
}

/// <summary>
/// Yardımcı öğretim elemanı: dersin sorumlu öğretim elemanının o derse (o yılın dersine) atadığı öğretim elemanı.
/// Sınav, puanlama, eşleştirme ve raporlamayı sorumlu gibi yapar; yardımcı atayamaz, dersi silemez, öğrenme çıktılarını değiştiremez.
/// </summary>
public class CourseAssistant
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public DateTime AssignedAt { get; set; } = DateTime.UtcNow;
}

public class LearningOutcome
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;
    public int OrderNo { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Katkı verdiği program çıktıları (PÇ numaraları, virgülle: "1,4,7"); Bologna'dan gelir, elle eklenen ÖÇ'de boştur.</summary>
    public string ProgramLinks { get; set; } = "";
}

public enum ExamType { Midterm = 1, Final = 2, Makeup = 3, Midterm2 = 4, Midterm3 = 5 }

public static class ExamTypes
{
    public static bool IsMidterm(this ExamType t) => t is ExamType.Midterm or ExamType.Midterm2 or ExamType.Midterm3;
    /// <summary>Vize 1/2/3 tek tür sayılır (optikteki V kodu hepsi için geçerli).</summary>
    public static ExamType Kind(this ExamType t) => t.IsMidterm() ? ExamType.Midterm : t;
}

/// <summary>Karma: optikten okunan çoktan seçmeli sorular (1..anahtar uzunluğu) + ardından gelen, puanı elle/Excel'le girilen klasik sorular.</summary>
public enum ExamFormat { MultipleChoice = 1, OpenEnded = 2, Mixed = 3 }

public enum ProjectKind { Project = 1, Homework = 2, Quiz = 3, Practice = 4 }

public enum MeasureStatus { Planned = 0, Applied = 1 }

/// <summary>
/// Sınav değerlendirmesinde kararlaştırılan iyileştirme önlemi (MÜDEK sürekli iyileştirme): metin, hedeflenen öğrenme çıktısı ve uygulama durumu.
/// Etkisi kaydedilmez, ilgili dersin sonraki yıllardaki sonucuyla karşılaştırılarak hesaplanır.
/// </summary>
public class ImprovementMeasure
{
    public int Id { get; set; }
    public int ExamId { get; set; }
    public Exam Exam { get; set; } = null!;
    public string Text { get; set; } = "";
    /// <summary>Önlemin hedeflediği ders öğrenme çıktısı (isteğe bağlı); etki bu çıktının başarısı üzerinden izlenir.</summary>
    public int? LearningOutcomeId { get; set; }
    public MeasureStatus Status { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string CreatedBy { get; set; } = "";
}

public class Exam
{
    public const string DefaultBooklet = "A";

    public int Id { get; set; }
    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;
    public ExamType Type { get; set; }
    public ExamFormat Format { get; set; }
    public decimal MaxScore { get; set; } = 100;
    public int BookletCount { get; set; } = 1;
    public bool AllowMultipleCorrect { get; set; }
    /// <summary>Sınav sonucuna payıyla giren ek notlar (proje, ödev, quiz…); birden çok olabilir.</summary>
    public List<ExamComponent> Components { get; set; } = new();
    /// <summary>Sihirbazda ulaşılan son adım (1-5).</summary>
    public int CurrentStep { get; set; } = 1;
    public bool IsCompleted { get; set; }
    /// <summary>Sonuçların ilk kesinleştiği an (son adım ilk kez onaylandığında); bundan sonra not değişikliği gerekçe ister. Silinmez.</summary>
    public DateTime? FinalizedAt { get; set; }
    /// <summary>Öğretim elemanının sınav değerlendirmesi ve iyileştirme planı (yapay zekâ önerilerinden kabul ettikleri ya da kendi yazdığı).</summary>
    public string? ImprovementNote { get; set; }
    /// <summary>Öğretim elemanı analizi bölüm başkanına gönderdiği an (yeniden gönderilirse güncellenir; geçmişi işlem kayıtlarında) ve iletilen not.</summary>
    public DateTime? AnalysisSentAt { get; set; }
    public string? AnalysisSentNote { get; set; }
    /// <summary>Optik dosyalarının okunduğu şablon(lar)ın o anki düzeni (JSON); şablon sonradan değişse de sınavın nasıl okunduğu bilinir.</summary>
    public string? OpticTemplateJson { get; set; }
    /// <summary>Çöp kutusunda (bkz. <see cref="Course.DeletedAt"/>).</summary>
    public DateTime? DeletedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<ExamQuestion> Questions { get; set; } = new();
    public List<AnswerKey> AnswerKeys { get; set; } = new();
    public List<ExamStudent> Students { get; set; } = new();
    public List<QuestionOutcome> QuestionOutcomes { get; set; } = new();

    /// <summary>Soru tanımlı kitapçıklar (sıralı).</summary>
    public List<string> Booklets() => Questions.Select(q => q.Booklet).Distinct().OrderBy(b => b).ToList();

    /// <summary>Öğrencinin değerlendirildiği kitapçık; kitapçığı bilinmiyorsa ilk kitapçık.</summary>
    public string BookletOf(ExamStudent s)
    {
        var booklets = Booklets();
        return booklets.Contains(s.Booklet) ? s.Booklet : booklets.FirstOrDefault() ?? DefaultBooklet;
    }

    public List<ExamQuestion> QuestionsOf(string booklet) => Questions.Where(q => q.Booklet == booklet).OrderBy(q => q.No).ToList();

    /// <summary>Optikten okunur mu: çoktan seçmelide hepsi, açık uçluda hiçbiri, karmada anahtarın kapsadığı ilk sorular.</summary>
    public bool HasOptic => Format != ExamFormat.OpenEnded;

    /// <summary>Karma: klasik soruların numaraları ("3,7"). Boşsa (eski kayıtlar) klasikler çoktan seçmelilerden sonra gelir.</summary>
    public string? OpenNumbers { get; set; }

    List<int> ExplicitOpen() => (OpenNumbers ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList();

    /// <summary>Puanı elle/Excel'le girilen (klasik) soru mu.</summary>
    public bool IsOpen(string booklet, int no) => Format switch
    {
        ExamFormat.OpenEnded => true,
        ExamFormat.Mixed when !string.IsNullOrEmpty(OpenNumbers) => ExplicitOpen().Contains(no),
        ExamFormat.Mixed => no > (AnswerKeys.FirstOrDefault(k => k.Booklet == booklet)?.Answers is { Length: > 0 } a ? a.Split(',').Length : 0),
        _ => false,
    };

    /// <summary>Çoktan seçmeli sorunun optik/anahtardaki sıfır tabanlı sırası (aradaki klasik sorular sayılmaz).</summary>
    public int OpticIndex(int no) => no - 1 - (Format == ExamFormat.Mixed ? ExplicitOpen().Count(n => n < no) : 0);

    /// <summary>Kitapçığın optikle puanlanan soruları.</summary>
    public List<ExamQuestion> McQuestionsOf(string booklet) => QuestionsOf(booklet).Where(q => !IsOpen(booklet, q.No)).ToList();

    /// <summary>Kitapçığın klasik soruları (karmada kitapçıkların soru sayıları eşit olduğundan numaraları aynıdır).</summary>
    public List<ExamQuestion> OpenQuestionsOf(string booklet) => QuestionsOf(booklet).Where(q => IsOpen(booklet, q.No)).ToList();
}

/// <summary>Sınavın soru kağıdı (PDF/Word/görsel). Ayrı tabloda durur ki sınav her yüklendiğinde dosya baytları taşınmasın.</summary>
/// <summary>Sınava eklenen ek not (ör. "Quiz 1"): 100 üzerinden notlar, sınav sonucunun Weight %'si kadar.</summary>
public class ExamComponent
{
    public int Id { get; set; }
    public int ExamId { get; set; }
    public Exam Exam { get; set; } = null!;
    public ProjectKind Kind { get; set; } = ProjectKind.Project;
    public string Name { get; set; } = "";
    public int Weight { get; set; }
}

public class ComponentScore
{
    public int Id { get; set; }
    public int ExamComponentId { get; set; }
    public ExamComponent ExamComponent { get; set; } = null!;
    public int ExamStudentId { get; set; }
    public ExamStudent ExamStudent { get; set; } = null!;
    public decimal Score { get; set; }
}

public class ExamDocument
{
    public int ExamId { get; set; }
    /// <summary>Kağıdın ait olduğu kitapçık; kitapçıkların soru sırası farklı olduğundan her birinin kendi kağıdı vardır.</summary>
    public string Booklet { get; set; } = Exam.DefaultBooklet;
    public Exam Exam { get; set; } = null!;
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public byte[] Data { get; set; } = [];
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Bir kitapçığın sorusu. Kitapçıkların soruları ve sıraları birbirinden farklı olabilir.</summary>
public class ExamQuestion
{
    public int Id { get; set; }
    public int ExamId { get; set; }
    public Exam Exam { get; set; } = null!;
    public string Booklet { get; set; } = Exam.DefaultBooklet;
    public int No { get; set; }
    public decimal Points { get; set; }
    /// <summary>
    /// Sorunun kimliği (soru bankası): öğretim elemanının verdiği kod (ör. "MAT1-LIMIT-03"). Aynı kodlu sorular farklı sınav ve
    /// yıllarda aynı soru sayılır, başarıları yan yana izlenir. Boşsa soru bankasında kimliksizdir.
    /// </summary>
    public string? BankCode { get; set; }
}

public class AnswerKey
{
    public int Id { get; set; }
    public int ExamId { get; set; }
    public Exam Exam { get; set; } = null!;
    public string Booklet { get; set; } = Exam.DefaultBooklet;
    /// <summary>Virgülle ayrılmış doğru şıklar; bir pozisyonda birden fazla harf olabilir (iptal soru). Örn. "A,BC,D".</summary>
    public string Answers { get; set; } = "";
}

public class ExamStudent
{
    public int Id { get; set; }
    public int ExamId { get; set; }
    public Exam Exam { get; set; } = null!;
    public string StudentNo { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Booklet { get; set; } = "";
    /// <summary>Optikten gelen ham cevap dizisi (boşluk = boş, '*' = çift işaret).</summary>
    public string RawAnswers { get; set; } = "";
    /// <summary>Optik dosyasındaki satır numarası (1 tabanlı); listeden gelen öğrencide null.</summary>
    public int? OpticLine { get; set; }
    public bool InOptic { get; set; }
    public bool InClassList { get; set; }
    public decimal RawScore { get; set; }
    /// <summary>Ek notlardaki (proje/ödev/quiz) 100 üzerinden notları; notu olmayan ek not 0 sayılır.</summary>
    public List<ComponentScore> ComponentScores { get; set; } = new();
    public decimal Bonus { get; set; }
    /// <summary>Öğretmenin elle düzelttiği puan; null ise ham puan + bonus geçerlidir.</summary>
    public decimal? AdjustedScore { get; set; }
    /// <summary>Öğretmen "kaldı" işaretledi (ör. kopya): sınav puanı 0, dönem notu FF.</summary>
    public bool MarkedFailed { get; set; }
    /// <summary>Sınava girmeyen öğrencinin nedeni (ör. "Mazeretli", "Sınav kağıdı kayboldu" ya da hocanın yazdığı); cevap girilince ya da "kaldı" işaretlenince silinir.</summary>
    public string? AbsenceReason { get; set; }
    /// <summary>Optik satırındaki ad (listedeki adla karşılaştırılıp yanlış eşleşme yakalanır); optiği olmayan öğrencide null.</summary>
    public string? OpticName { get; set; }
    /// <summary>Optikteki "ek alan"ın değeri (şablonda tanımlıysa); kimlik bilgisi sayılır, gizlenen raporlarda maskelenir.</summary>
    public string? OpticExtra { get; set; }

    /// <summary>Öğrencinin kendi kitapçığındaki soru numaralarına göre puanlar.</summary>
    public List<QuestionScore> QuestionScores { get; set; } = new();

    /// <summary>Sınavın kendi puanı: elle düzeltilmiş ya da ham + bonus, en çok maksimum puan.</summary>
    public decimal ExamScore => MarkedFailed ? 0 : Math.Min(Exam?.MaxScore ?? 100, AdjustedScore ?? RawScore + Bonus);

    /// <summary>
    /// Sonuç: sınav puanı × (100 − payların toplamı)% + her ek notun (100 üzerinden, sınavın ölçeğine çevrilmiş) notu × kendi payı%.
    /// Notu girilmemiş ek not 0 sayılır.
    /// </summary>
    public decimal FinalScore
    {
        get
        {
            if (MarkedFailed) return 0;
            var parts = Exam?.Components.Where(c => c.Weight > 0).ToList() ?? new();
            if (parts.Count == 0) return ExamScore;
            var extra = parts.Sum(c => (ComponentScoreOf(c) ?? 0) * Exam!.MaxScore / 100 * c.Weight / 100);
            return Math.Round(ExamScore * (100 - parts.Sum(c => c.Weight)) / 100 + extra, 2);
        }
    }

    public decimal? ComponentScoreOf(ExamComponent c) =>
        ComponentScores.FirstOrDefault(x => x.ExamComponent == c || (c.Id != 0 && x.ExamComponentId == c.Id))?.Score;
    public bool Attended => InOptic || QuestionScores.Count > 0 || AdjustedScore.HasValue || MarkedFailed;
}

public class QuestionScore
{
    public int Id { get; set; }
    public int ExamStudentId { get; set; }
    public ExamStudent ExamStudent { get; set; } = null!;
    public int QuestionNo { get; set; }
    public decimal Score { get; set; }
}

/// <summary>Bir kitapçıktaki sorunun ölçtüğü öğrenme çıktısı.</summary>
public class QuestionOutcome
{
    public int ExamId { get; set; }
    public Exam Exam { get; set; } = null!;
    public string Booklet { get; set; } = Exam.DefaultBooklet;
    public int QuestionNo { get; set; }
    public int LearningOutcomeId { get; set; }
    public LearningOutcome LearningOutcome { get; set; } = null!;
}

/// <summary>Notlandırma kuralı sürümü: sınav ağırlıkları + harf notu ölçeği. Her değişiklik yeni sürüm olur (fakülte + yürürlük dönemi başına bir satır).</summary>
public class GradingSettings
{
    public int Id { get; set; }
    /// <summary>Fakülteye özel kural; null genel (kendi kuralı olmayan fakülteler bunu kullanır). Dekan yalnız kendi fakültesininkini değiştirir.</summary>
    public int? FacultyId { get; set; }
    /// <summary>Sürümün yürürlüğe girdiği ilk dönem (yıl + güz/bahar); bu dönemden önceki derslere uygulanmaz. null: en eski sürüm (baştan beri).</summary>
    public string? EffectiveYear { get; set; }
    public TermSeason? EffectiveSeason { get; set; }
    public int MidtermWeight { get; set; } = 40;
    public int FinalWeight { get; set; } = 60;
    /// <summary>"AA:88,BA:80,..." biçiminde alt sınırlar. Varsayılan: Selçuk Üniversitesi sık sorulan sorular sayfası (2026-10-27).</summary>
    public string LetterScale { get; set; } = "AA:88,BA:80,BB:73,CB:66,CC:60,DC:50,FF:0";
    /// <summary>Sınav bazlı başarı oranı için geçme eşiği (100 üzerinden).</summary>
    public int PassThreshold { get; set; } = 50;
    /// <summary>ÖÇ hedefi: ÖÇ'yü ölçen sorulardan geçme eşiğini alan öğrencilerin oranı en az bu yüzde ise ÖÇ "sağlandı".</summary>
    public int OutcomeTarget { get; set; } = 70;
}

/// <summary>Admin'in önerdiği optik form düzeni; dekan onaylayınca <see cref="OpticFormSettings"/>'e uygulanır.</summary>
public class OpticChangeRequest
{
    public int Id { get; set; }
    /// <summary>Önerilen düzen, OpticSettingsDto JSON'u.</summary>
    public string SettingsJson { get; set; } = "";
    /// <summary>Değişen şablon; null ise yeni şablon önerisi.</summary>
    public int? TemplateId { get; set; }
    public int RequestedById { get; set; }
    public User RequestedBy { get; set; } = null!;
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public ResetStatus Status { get; set; }
    public int? ResolvedById { get; set; }
    public User? ResolvedBy { get; set; }
    public DateTime? ResolvedAt { get; set; }
}

/// <summary>
/// Bir optik form şablonu: alanların 0 tabanlı, uçları dahil sütun aralıkları. Birden çok şablon tanımlanabilir;
/// yüklemede sınıf listesiyle en çok eşleşen şablon seçilir. Varsayılanlar eski örnek dosyadan (örnek.txt).
/// </summary>
public class OpticFormSettings
{
    public int Id { get; set; }
    /// <summary>Fakülteye özel şablon; null ortak (tüm fakülteler). Dekan yalnız kendi fakültesinin şablonlarını değiştirir.</summary>
    public int? FacultyId { get; set; }
    public string Name { get; set; } = "";
    public int NameStart { get; set; } = 0;
    public int NameEnd { get; set; } = 12;
    public int ExamTypeStart { get; set; } = 13;
    public int ExamTypeEnd { get; set; } = 13;
    public int StudentNoStart { get; set; } = 14;
    public int StudentNoEnd { get; set; } = 22;
    /// <summary>Kitapçık alanı; başlangıç -1 ise dosyada kitapçık yoktur (kitapçık, yüklenen dosyadan belirlenir).</summary>
    public int BookletStart { get; set; } = -1;
    public int BookletEnd { get; set; } = -1;
    /// <summary>Cevaplar bu indisten başlar.</summary>
    public int AnswersStart { get; set; } = 24;
    /// <summary>Cevapların son sütunu (dahil): alanın boyutu formdaki soru yeri sayısıdır (varsayılan 100 soru). Eski kayıtlarda -1 = satır sonuna kadar.</summary>
    public int AnswersEnd { get; set; } = 123;
    /// <summary>Dosyanın ilk satırı cevap anahtarıdır ("CEVAP ANAHTARI").</summary>
    public bool FirstLineIsAnswerKey { get; set; } = true;
    /// <summary>Bu numarayla gelen satırlar cevap anahtarıdır (ör. 000000000), kitapçık sütunu hangi kitapçığın anahtarı olduğunu verir.</summary>
    public string? AnswerKeyStudentNo { get; set; }
    /// <summary>
    /// Serbest "ek alan": formda ayrıca okunan bir bilgi (salon, grup, kimlik no…). Başlangıç -1 ise yok. Öğrenci kaydında saklanır,
    /// raporda <see cref="ExtraLabel"/> sütunu olarak görünür; kimlik bilgisi sayıldığından kimlikleri gizleyen raporlarda maskelenir.
    /// </summary>
    public int ExtraStart { get; set; } = -1;
    public int ExtraEnd { get; set; } = -1;
    public string? ExtraLabel { get; set; }
    /// <summary>Ek alanın hazır türü (<see cref="Services.OpticExtraKinds"/>): kimlik, salon, sira, grup, derskodu. Boş = serbest ek alan.</summary>
    public string? ExtraKind { get; set; }
    /// <summary>
    /// Aktif format: dosya hangi şablonla en iyi okunuyorsa o seçilir; okumalar eşitse (ör. sınıf listesiyle eşleşme olmadığında) aktif şablon
    /// tercih edilir. Aynı kapsamda (ortak ya da bir fakülte) en çok bir şablon aktiftir.
    /// </summary>
    public bool IsActive { get; set; }
}

/// <summary>
/// Denetim kaydı: not değişiklikleri ve kritik işlemler. Ders, sınav ya da kullanıcı silinse de kayıt kalsın diye
/// yabancı anahtar yoktur; adlar kayıt anındaki haliyle kopyalanır.
/// </summary>
/// <summary>
/// Yapay zekânın bir soru için ÖÇ önerisi (son öneri, kitapçık+soru başına bir satır). Kalıcı eşleşme değildir; o, öğretim elemanının
/// kaydettiği <see cref="QuestionOutcome"/>'dur. İkisi birlikte: onaylı eşleşmeler sonraki önerilere örnek olur ve öneri isabeti ölçülür.
/// ÖÇ alanları yabancı anahtar değildir (ÖÇ silinse de kayıt kalır).
/// </summary>
public class AiQuestionSuggestion
{
    public int Id { get; set; }
    public int ExamId { get; set; }
    public string Booklet { get; set; } = Exam.DefaultBooklet;
    public int QuestionNo { get; set; }
    /// <summary>Sorunun kısa özeti (yapay zekâ yazar); öğrenci verisi değil, soru içeriği.</summary>
    public string Summary { get; set; } = "";
    public int PrimaryOutcomeId { get; set; }
    public int? SecondaryOutcomeId { get; set; }
    public string Model { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Bologna'dan çekme isteği kaydı: kullanıcı başına istek sınırı, API kopyalarından bağımsız veritabanından sayılır.</summary>
public class BolognaFetch
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
}

public class AuditLog
{
    public int Id { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public int UserId { get; set; }
    public string UserName { get; set; } = "";
    public string Action { get; set; } = "";
    /// <summary>Kapsam süzgeci: dekan fakültesini, bölüm başkanı bölümünü görür; ikisi de null ise üniversite geneli.</summary>
    public int? FacultyId { get; set; }
    public int? DepartmentId { get; set; }
    public int? CourseId { get; set; }
    public string? CourseLabel { get; set; }
    public int? ExamId { get; set; }
    public string? ExamLabel { get; set; }
    /// <summary>Etkilenen öğrenci/kullanıcı/şablon, ör. "233301001 Ali Veli · Soru 3".</summary>
    public string? Subject { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string? Reason { get; set; }
}

/// <summary>
/// Sistem günlüğü: API'ye gelen her istek (kim, hangi rolle, ne zaman, hangi uç, sonuç kodu, süre, IP). İstek gövdesi yazılmaz
/// (şifre, not içerebilir). Yalnız admin görür; işlem kayıtlarından (<see cref="AuditLog"/>) ayrıdır.
/// </summary>
public class RequestLog
{
    public long Id { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public int? UserId { get; set; }
    public string? UserName { get; set; }
    public string? Role { get; set; }
    public string Method { get; set; } = "";
    public string Path { get; set; } = "";
    public int Status { get; set; }
    public int DurationMs { get; set; }
    public string? Ip { get; set; }
    public string? UserAgent { get; set; }
}

/// <summary>Bölüm başkanının bir dersin (eksik) analizini istemesi; öğretim elemanı o dersin analizini gönderince kapanır.</summary>
public class AnalysisRequest
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;
    /// <summary>Hangi sınavın analizi isteniyor; null = herhangi biri.</summary>
    public ExamType? Type { get; set; }
    public int RequestedById { get; set; }
    public string RequestedByName { get; set; } = "";
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public string? Note { get; set; }
    public DateTime? FulfilledAt { get; set; }
}
