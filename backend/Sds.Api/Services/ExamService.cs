using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Sds.Api.Data;
using Sds.Api.Domain;
using Sds.Api.Dtos;

namespace Sds.Api.Services;

public record UploadedFile(string FileName, Stream Content);
public record UploadedOptic(string FileName, Stream Content, string? Booklet);

/// <summary>Sınav giriş sihirbazı (5 adım) ve sınav raporu. Okuma kapsam dahilindeki herkese, yazma dersin öğretim elemanına açıktır.</summary>
public class ExamService(AppDbContext db, AccessService access, AuditService audit, IExamAi ai, TermService terms)
{
    async Task<Exam> LoadAsync(int id, bool forEdit)
    {
        var courses = await access.ReadableCoursesAsync();
        var e = await db.Exams
            .Include(x => x.Course).ThenInclude(c => c.Outcomes)
            .Include(x => x.Questions)
            .Include(x => x.AnswerKeys)
            .Include(x => x.QuestionOutcomes)
            .Include(x => x.Students).ThenInclude(s => s.QuestionScores)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id && courses.Any(c => c.Id == x.CourseId))
            ?? throw AppException.NotFound("Sınav bulunamadı.");
        if (!AccessService.CanSeeAnalysis(await access.MeAsync(), e)) throw AppException.NotFound("Sınav bulunamadı.");
        if (forEdit) await access.EnsureCanEditAsync(e.Course);
        return e;
    }

    /// <summary>Yüklemede denenen şablonlar: ortak olanlar ve dersin fakültesine özel olanlar.</summary>
    async Task<List<OpticFormSettings>> TemplatesForAsync(Course c)
    {
        var fid = await db.Departments.Where(d => d.Id == c.DepartmentId).Select(d => d.FacultyId).FirstAsync();
        var list = await db.OpticFormSettings.AsNoTracking().Where(t => t.FacultyId == null || t.FacultyId == fid).OrderBy(t => t.Id).ToListAsync();
        // Dekanın fakülte için seçtiği aktif şablon (varsa) şablonun kendi işaretinin yerine geçer.
        if (await db.Faculties.Where(f => f.Id == fid).Select(f => f.ActiveOpticTemplateId).FirstAsync() is { } chosen)
            foreach (var t in list) t.IsActive = t.Id == chosen;
        return list;
    }

    static ExamStudentDto ToDto(ExamStudent s) => new(
        s.Id, s.StudentNo, s.FullName, s.Booklet, s.RawAnswers, s.OpticLine, s.InOptic, s.InClassList,
        s.RawScore, s.ComponentScores.ToDictionary(c => c.ExamComponentId, c => c.Score), s.Bonus, s.AdjustedScore, s.FinalScore,
        s.QuestionScores.OrderBy(q => q.QuestionNo).ToDictionary(q => q.QuestionNo, q => q.Score), s.MarkedFailed);

    async Task<ExamDetailDto> ToDtoAsync(Exam e) => new(
        e.Id, e.CourseId, e.Course.Code, e.Course.Name, e.Type, e.Format, e.MaxScore, e.BookletCount,
        e.AllowMultipleCorrect, e.CurrentStep, e.IsCompleted, AccessService.CanEdit(await access.MeAsync(), e.Course) && await access.TermStatusAsync(e.Course) == TermStatus.Open,
        e.Questions.OrderBy(q => q.Booklet).ThenBy(q => q.No).Select(q => new QuestionDto(q.Booklet, q.No, q.Points, e.IsOpen(q.Booklet, q.No))).ToList(),
        e.AnswerKeys.OrderBy(k => k.Booklet).Select(k => new AnswerKeyDto(k.Booklet, Scoring.ParseKey(k.Answers).ToList())).ToList(),
        e.QuestionOutcomes.Select(q => new QuestionOutcomeDto(q.Booklet, q.QuestionNo, q.LearningOutcomeId)).ToList(),
        await db.ExamDocuments.Where(d => d.ExamId == e.Id).OrderBy(d => d.Booklet).Select(d => d.FileName).FirstOrDefaultAsync(),
        await db.ExamDocuments.Where(d => d.ExamId == e.Id).OrderBy(d => d.Booklet).Select(d => new ExamDocumentDto(d.Booklet, d.FileName)).ToListAsync(),
        e.Components.OrderBy(c => c.Id).Select(c => new ExamComponentDto(c.Id, c.Kind, c.Name, c.Weight)).ToList(),
        AccessService.IsResponsible(await access.MeAsync(), e.Course) && await access.TermStatusAsync(e.Course) == TermStatus.Open, e.FinalizedAt, e.ImprovementNote,
        // Not düzenlemede puanın harf karşılığı: dersin döneminin ölçeği (kapalı dönemde dondurulan).
        LetterGrades.ParseScale((await terms.GradingForAsync(e.Course)).LetterScale));

    /// <summary>Sonuçlar bir kez kesinleştiyse (yönerge: "sonradan değiştirdiği not") not değişikliği gerekçe ister.</summary>
    static string? Reason(Exam e, string? reason) =>
        e.FinalizedAt is not null && string.IsNullOrWhiteSpace(reason)
            ? throw AppException.BadRequest("Bu sınavın sonuçları kesinleşti; değişiklik için gerekçe yazın.")
            : reason;

    Task Log(Exam e, string action, string? subject, string? oldValue, string? newValue, string? reason = null) =>
        audit.AddAsync(action, e.Course, e, subject, oldValue, newValue, reason);

    static string Who(ExamStudent s) => $"{s.StudentNo} {s.FullName}";

    static string Fmt(decimal? d) => d?.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("tr-TR")) ?? "—";

    static void Advance(Exam e, int step) => e.CurrentStep = Math.Max(e.CurrentStep, step);

    public async Task<ExamDetailDto> GetAsync(int id) => await ToDtoAsync(await LoadAsync(id, forEdit: false));

    /// <summary>Sınav silme onay istemez ama gerekçe zorunludur; gerekçe işlem kaydına yazılır (çöp kutusunda geri alınabilir).</summary>
    public async Task DeleteAsync(int id, string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw AppException.BadRequest("Sınavı silmek için gerekçe yazın.");
        var e = await LoadAsync(id, forEdit: true);
        await Log(e, "Sınav silindi", null, $"{e.Students.Count(s => s.Attended)} öğrenci", $"Çöp kutusunda {Trash.KeepDays} gün geri alınabilir", reason.Trim());
        e.DeletedAt = DateTime.UtcNow; // kalıcı silme: Trash.PurgeAsync
        await db.SaveChangesAsync();
    }

    // ---------- Sınav dokümanı (soru kağıdı) ----------

    static readonly Dictionary<string, string> DocumentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".doc"] = "application/msword",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
    };

    static string BookletName(string? booklet) => string.IsNullOrWhiteSpace(booklet) ? Exam.DefaultBooklet : booklet.Trim().ToUpperInvariant();

    /// <summary>Bir kitapçığın soru kağıdını kaydeder; varsa öncekinin yerine geçer.</summary>
    public async Task SaveDocumentAsync(int id, UploadedFile file, string? booklet = null)
    {
        booklet = BookletName(booklet);
        if (booklet.Length > 2) throw AppException.BadRequest("Geçersiz kitapçık.");
        var e = await LoadAsync(id, forEdit: true);
        if (!DocumentTypes.TryGetValue(Path.GetExtension(file.FileName), out var contentType))
            throw AppException.BadRequest("Sınav dokümanı PDF, Word (.doc/.docx) ya da görsel (.png/.jpg) olmalıdır.");
        using var ms = new MemoryStream();
        await file.Content.CopyToAsync(ms);
        if (ms.Length == 0) throw AppException.BadRequest("Dosya boş.");

        var doc = await db.ExamDocuments.FindAsync(e.Id, booklet);
        if (doc is null) db.ExamDocuments.Add(doc = new ExamDocument { ExamId = e.Id, Booklet = booklet });
        doc.FileName = Path.GetFileName(file.FileName);
        doc.ContentType = contentType;
        doc.Data = ms.ToArray();
        doc.UploadedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    /// <summary>Kitapçık verilmezse ilk kağıt.</summary>
    public async Task<ExamDocument> DocumentAsync(int id, string? booklet = null)
    {
        var e = await LoadAsync(id, forEdit: false);
        var name = string.IsNullOrWhiteSpace(booklet) ? null : BookletName(booklet);
        return await db.ExamDocuments.Where(d => d.ExamId == e.Id && (name == null || d.Booklet == name)).OrderBy(d => d.Booklet).FirstOrDefaultAsync()
               ?? throw AppException.NotFound("Bu sınava doküman yüklenmemiş.");
    }

    /// <summary>Kitapçık verilmezse sınavın tüm kağıtları silinir.</summary>
    public async Task DeleteDocumentAsync(int id, string? booklet = null)
    {
        var e = await LoadAsync(id, forEdit: true);
        var name = string.IsNullOrWhiteSpace(booklet) ? null : BookletName(booklet);
        await db.ExamDocuments.Where(d => d.ExamId == e.Id && (name == null || d.Booklet == name)).ExecuteDeleteAsync();
    }

    // ---------- Adım 1: Dosya yükleme ----------

    /// <summary>
    /// Kitapçık başına bir optik dosyası (aynı format, ilk satırı o kitapçığın cevap anahtarı) ve 1-2 sınıf listesi.
    /// Yeniden yükleme önceki öğrencileri, puanları ve anahtarları siler.
    /// </summary>
    public async Task<UploadResultDto> UploadAsync(int id, IReadOnlyList<UploadedOptic> optics, IReadOnlyList<UploadedFile> classLists, string? reason = null)
    {
        var e = await LoadAsync(id, forEdit: true);
        if (e.FinalizedAt is not null)
            await Log(e, "Dosyalar yeniden yüklendi", string.Join(", ", optics.Select(o => o.FileName).Concat(classLists.Select(c => c.FileName))),
                $"{e.Students.Count(s => s.Attended)} öğrencinin sonuçları", "sıfırlandı", Reason(e, reason));
        var warnings = new List<string>();

        // Yalnız optik yenilenirken liste verilmezse kayıtlı sınıf listesi korunur (düzenlemede listeyi yeniden yüklemek gerekmez).
        var list = classLists.Count == 0 && optics.Count > 0
            ? e.Students.Where(s => s.InClassList).Select(s => new ClassListEntry(s.StudentNo, s.FullName)).ToList()
            : new List<ClassListEntry>();
        foreach (var f in classLists)
        {
            if (!f.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
                throw AppException.BadRequest($"{f.FileName}: sınıf listesi .xlsx olmalıdır.");
            try { list.AddRange(ClassListParser.Parse(f.Content)); }
            catch (Exception ex) { throw AppException.BadRequest($"{f.FileName} okunamadı: {ex.Message}"); }
        }
        if (list.Count == 0) throw AppException.BadRequest("Sınıf listesinde öğrenci bulunamadı.");

        var opticRows = new List<OpticRecord>();
        var detectedKeys = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (e.HasOptic)
        {
            if (optics.Count == 0) throw AppException.BadRequest("Çoktan seçmeli ve karma sınav için en az bir optik dosyası zorunludur.");
            var templates = await TemplatesForAsync(e.Course);
            var knownNos = list.Select(l => l.StudentNo).ToHashSet();
            var used = new HashSet<string>();
            var usedTemplates = new List<OpticFormSettings>();
            for (var i = 0; i < optics.Count; i++)
            {
                var booklet = (string.IsNullOrWhiteSpace(optics[i].Booklet) ? ((char)('A' + i)).ToString() : optics[i].Booklet!).Trim().ToUpperInvariant();
                if (!used.Add(booklet)) throw AppException.BadRequest($"Kitapçık {booklet} için birden fazla optik dosyası seçildi.");

                using var ms = new MemoryStream();
                await optics[i].Content.CopyToAsync(ms);
                var text = OpticParser.Decode(ms.ToArray());
                if (text.Contains('�')) warnings.Add($"{optics[i].FileName}: tanınmayan karakterler var; Türkçe harfleri kontrol edin.");
                var (template, parsed) = OpticParser.ParseBest(text, templates, knownNos);
                usedTemplates.Add(template);
                if (parsed.Records.Count == 0)
                    throw AppException.BadRequest($"{optics[i].FileName}: okunabilir öğrenci satırı bulunamadı. Optik form şablonlarını kontrol edin.");
                if (parsed.OverflowLines > 0)
                    warnings.Add($"{optics[i].FileName}: {parsed.OverflowLines} satırda şablondaki alanların dışında işaret var; cevap alanı formdaki soru sayısından kısa olabilir, optik form şablonunu kontrol edin.");
                // Ek alan hazır bir türse (kimlik no, salon…) biçime uymayan değerler bildirilir; yüklemeyi engellemez.
                if (template.ExtraStart >= 0 && OpticExtraKinds.Find(template.ExtraKind) is { } xk)
                {
                    var wrong = parsed.Records.Where(r => r.Extra.Length > 0 && !OpticExtraKinds.Valid(xk, r.Extra)).ToList();
                    if (wrong.Count > 0)
                        warnings.Add($"{optics[i].FileName}: {wrong.Count} satırda {template.ExtraLabel ?? xk.Label} biçime uymuyor ({xk.Hint}); örnek: satır {wrong[0].Line} \"{wrong[0].Extra}\".");
                }
                // Dosyada kitapçık sütunu yoksa öğrencinin ve anahtarın kitapçığı, dosyanın atandığı kitapçıktır.
                var rows = parsed.Records.Select(r => r.Booklet.Length > 0 ? r : r with { Booklet = booklet }).ToList();
                opticRows.AddRange(rows);
                foreach (var (kb, key) in parsed.Keys.Where(k => !string.IsNullOrWhiteSpace(k.Value)))
                    if (!detectedKeys.TryAdd(kb.Length > 0 ? kb : booklet, key))
                        warnings.Add($"Kitapçık {(kb.Length > 0 ? kb : booklet)} için birden fazla cevap anahtarı satırı var ({optics[i].FileName}); ilki kullanıldı.");
                foreach (var b in rows.Select(r => r.Booklet).Distinct().Where(b => !detectedKeys.ContainsKey(b)))
                    warnings.Add($"Kitapçık {b} ({optics[i].FileName}): cevap anahtarı satırı bulunamadı; anahtarı bir sonraki adımda elle girin.");
            }
            // Şablon sürümü: sınav, okunduğu andaki düzenle birlikte saklanır; şablon sonradan değişse de iz kalır.
            e.OpticTemplateJson = System.Text.Json.JsonSerializer.Serialize(usedTemplates.DistinctBy(t => t.Id));
            foreach (var dup in opticRows.GroupBy(r => r.StudentNo).Where(g => g.Count() > 1))
                warnings.Add($"{dup.Key} numarası optiklerde {dup.Count()} kez geçiyor (kitapçık/satır: {string.Join(", ", dup.Select(d => $"{d.Booklet}/{d.Line}"))}).");
            var otherType = opticRows.Where(r => OpticParser.ParseExamType(r.ExamType) is { } t && t.Kind() != e.Type.Kind()).ToList();
            if (otherType.Count > 0)
                warnings.Add($"{otherType.Count} satırda sınav türü bu sınavla ({ExcelExport.ExamTypeName(e.Type)}) uyuşmuyor " +
                             $"(kitapçık/satır: {string.Join(", ", otherType.Select(r => $"{r.Booklet}/{r.Line}").Take(10))}). Doğru sınava yüklediğinizden emin olun.");
        }

        db.ExamStudents.RemoveRange(e.Students);
        e.Students.Clear();

        if (e.HasOptic)
        {
            foreach (var m in StudentMatcher.Match(opticRows, list))
            {
                if (m.Status == MatchStatus.FuzzyMatched)
                    warnings.Add($"Optikteki {m.Optic!.StudentNo} numarası (satır {m.Optic.Line}), listedeki {m.StudentNo} {m.FullName} ile eşleştirildi; doğruluğunu kontrol edin.");
                e.Students.Add(new ExamStudent
                {
                    StudentNo = m.StudentNo,
                    FullName = m.FullName,
                    Booklet = m.Optic?.Booklet ?? "",
                    RawAnswers = m.Optic?.Answers ?? "",
                    OpticLine = m.Optic?.Line,
                    OpticName = m.Optic is null ? null : m.Optic.FullName,
                    OpticExtra = string.IsNullOrEmpty(m.Optic?.Extra) ? null : m.Optic!.Extra,
                    InOptic = m.Optic is not null,
                    InClassList = m.Status != MatchStatus.OnlyInOptic,
                });
            }
            foreach (var s in e.Students.Where(s => s.InOptic && !s.InClassList))
                warnings.Add(Suggest(e, s) is { } sg
                    ? $"Optikteki {s.StudentNo} {s.FullName} (satır {s.OpticLine}) listede yok; öneri: {sg.Candidate.StudentNo} {sg.Candidate.FullName} ({sg.Reason}). Veri Eşleştirme adımında onaylayın."
                    : $"Optikteki {s.StudentNo} {s.FullName} (satır {s.OpticLine}) listede yok; Veri Eşleştirme adımında doğru öğrenciyi seçin.");
            if (detectedKeys.Count > 0) ApplyDetectedKeys(e, detectedKeys, warnings);
        }
        else
        {
            foreach (var l in list.DistinctBy(x => x.StudentNo))
                e.Students.Add(new ExamStudent { StudentNo = l.StudentNo, FullName = l.FullName, Booklet = Exam.DefaultBooklet, InClassList = true });
        }

        Scoring.Rescore(e);
        // Puanlar sıfırlandı: sınav sonraki adımlar yeniden onaylanana kadar değerlendirmeye girmez.
        e.CurrentStep = 2;
        e.IsCompleted = false;
        await db.SaveChangesAsync();
        var questionCount = e.Booklets().Select(b => e.QuestionsOf(b).Count).DefaultIfEmpty(0).Max();
        return new UploadResultDto(opticRows.Count, list.Count, warnings, detectedKeys.Count > 0, questionCount);
    }

    /// <summary>
    /// Her kitapçığın anahtar satırını o kitapçığın anahtarı yapar; soru sayısı anahtarın uzunluğu, puanlar eşit dağıtılır.
    /// Harf olmayan (boş/geçersiz) anahtar hücresi iptal sayılır.
    /// </summary>
    void ApplyDetectedKeys(Exam e, IReadOnlyDictionary<string, string> keys, List<string> warnings)
    {
        // Karma: optikte yalnız çoktan seçmeli anahtar vardır; daha önce tanımlanan klasik sorular korunur.
        var oldOpen = e.Format == ExamFormat.Mixed && e.Booklets().FirstOrDefault() is { } first ? e.OpenQuestionsOf(first) : [];
        var open = oldOpen.Select(q => q.Points).ToList();
        if (open.Sum() >= e.MaxScore) open = [];
        // Klasik soruların numaraları korunur; yeni anahtara sığmıyorsa sona alınır.
        var openNos = open.Count > 0 && oldOpen.All(q => q.No <= keys.Values.Min(k => k.Length) + open.Count) ? oldOpen.Select(q => q.No).ToList() : null;
        var codes = CodesOf(e); // yeniden yüklemede soru kodları numarasına göre korunur
        ClearQuestionsAndKeys(e, keepOutcomeLinks: SameShape(e, keys.Select(k => (k.Key, k.Value.Length + open.Count)).ToList()));
        e.OpenNumbers = e.Format == ExamFormat.Mixed && open.Count > 0 ? string.Join(",", openNos ?? Enumerable.Range(keys.Values.First().Length + 1, open.Count).ToList()) : null;
        foreach (var (booklet, key) in keys)
        {
            var entries = key.Select(char.ToUpperInvariant).Select(c => Scoring.Options.Contains(c) ? c.ToString() : Scoring.CancelledMark).ToList();
            var cancelled = entries.Select((x, i) => (x, i)).Where(t => t.x == Scoring.CancelledMark).Select(t => t.i + 1).ToList();
            if (cancelled.Count > 0)
                warnings.Add($"Kitapçık {booklet} anahtarında işaretsiz/geçersiz sorular iptal sayıldı: {string.Join(", ", cancelled)}. Gerekirse bir sonraki adımda düzeltin.");
            e.AnswerKeys.Add(new AnswerKey { Booklet = booklet, Answers = Scoring.FormatKey(entries) });
            var points = Scoring.DistributePoints(e.MaxScore - open.Sum(), entries.Count);
            e.Questions.AddRange(Interleave(points, open, openNos ?? Enumerable.Range(entries.Count + 1, open.Count).ToList()).Select((p, i) => new ExamQuestion { Booklet = booklet, No = i + 1, Points = p, BankCode = codes.GetValueOrDefault((booklet, i + 1)) }));
        }
        if (keys.Values.Select(k => k.Length).Distinct().Count() > 1)
            warnings.Add($"Kitapçıkların soru sayıları farklı ({string.Join(", ", keys.Select(k => $"{k.Key}: {k.Value.Length}"))}).");
        e.BookletCount = keys.Count;
        e.AllowMultipleCorrect = false;
    }

    static Dictionary<(string Booklet, int No), string?> CodesOf(Exam e) =>
        e.Questions.Where(q => q.BankCode is not null).ToDictionary(q => (q.Booklet, q.No), q => q.BankCode);

    /// <summary>
    /// Soru bankası kimliği: aynı kodlu sorular farklı sınav ve yıllarda aynı soru sayılır. Boş kod kimliği kaldırır.
    /// Büyük/küçük harf ayrımı yoktur (kod büyük harfe çevrilir); en çok 40 karakter.
    /// </summary>
    public async Task SetQuestionCodeAsync(int id, string booklet, int no, string? code)
    {
        var e = await LoadAsync(id, forEdit: true);
        var q = e.Questions.FirstOrDefault(x => x.Booklet == booklet.Trim().ToUpperInvariant() && x.No == no) ?? throw AppException.NotFound("Soru bulunamadı.");
        var c = string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();
        if (c?.Length > 40) throw AppException.BadRequest("Soru kodu en çok 40 karakter olabilir.");
        // Kitapçıklarda aynı soru tek kod taşır: kodu değişince bu sınavdaki eşleri de değişir.
        var old = q.BankCode;
        foreach (var twin in e.Questions.Where(x => old is not null && x.BankCode == old).ToList()) twin.BankCode = c;
        q.BankCode = c;
        await db.SaveChangesAsync();
    }

    /// <summary>Kitapçıklar ve soru sayıları aynıysa soru-ÖÇ eşleşmeleri geçerli kalır.</summary>
    static bool SameShape(Exam e, IReadOnlyCollection<(string Booklet, int Count)> shape) =>
        e.Booklets().SequenceEqual(shape.Select(x => x.Booklet).OrderBy(x => x))
        && shape.All(x => e.QuestionsOf(x.Booklet).Count == x.Count);

    void ClearQuestionsAndKeys(Exam e, bool keepOutcomeLinks = false)
    {
        db.ExamQuestions.RemoveRange(e.Questions);
        e.Questions.Clear();
        db.AnswerKeys.RemoveRange(e.AnswerKeys);
        e.AnswerKeys.Clear();
        if (keepOutcomeLinks) return;
        // Soru yapısı değişince eski soru-çıktı eşleşmeleri geçersizdir.
        db.QuestionOutcomes.RemoveRange(e.QuestionOutcomes);
        e.QuestionOutcomes.Clear();
    }

    /// <summary>"Optikten seç": cevap anahtarı olarak kullanılabilecek optik satırları.</summary>
    public async Task<List<OpticRowDto>> OpticRowsAsync(int id)
    {
        var e = await LoadAsync(id, forEdit: false);
        if (AccessService.Supervises(await access.MeAsync())) return [];
        return e.Students.Where(s => s.InOptic).OrderBy(s => s.Booklet).ThenBy(s => s.OpticLine)
            .Select(s => new OpticRowDto(s.OpticLine ?? 0, s.StudentNo, s.FullName, s.Booklet, s.RawAnswers)).ToList();
    }

    // ---------- Adım 2: Cevap anahtarı / soru yapısı ----------

    public async Task<ExamDetailDto> SaveAnswerKeyAsync(int id, SaveAnswerKeyRequest req)
    {
        var e = await LoadAsync(id, forEdit: true);
        if (!e.HasOptic) throw AppException.BadRequest("Açık uçlu sınavda cevap anahtarı yoktur; soru puanlarını Soru Yapısı adımında girin.");
        if (req.Booklets.Count == 0) throw AppException.BadRequest("En az bir kitapçık olmalıdır.");
        if (req.MaxScore <= 0) throw AppException.BadRequest("Maksimum puan 0'dan büyük olmalıdır.");
        // Karma: çoktan seçmeli sorulardan sonra gelen klasik sorular; puanları elle/Excel'le girilir.
        var open = e.Format == ExamFormat.Mixed ? req.OpenPoints ?? [] : [];
        var openNos = req.OpenNumbers;
        if (e.Format == ExamFormat.Mixed)
        {
            if (open.Count == 0) throw AppException.BadRequest("Karma sınavda en az bir klasik soru olmalıdır.");
            if (open.Any(p => p <= 0)) throw AppException.BadRequest("Klasik soruların puanı 0'dan büyük olmalıdır.");
            if (req.Booklets.Select(b => b.Answers.Count).Distinct().Count() > 1)
                throw AppException.BadRequest("Karma sınavda kitapçıkların çoktan seçmeli soru sayıları aynı olmalıdır (klasik sorular hepsinde aynı numaralarla gelir).");
            // Numara verilmezse klasik sorular sona gelir; verilirse her puan için bir numara, 1..toplam arasında ve tekrarsız olmalı.
            var total = req.Booklets[0].Answers.Count + open.Count;
            openNos ??= Enumerable.Range(req.Booklets[0].Answers.Count + 1, open.Count).ToList();
            if (openNos.Count != open.Count || openNos.Distinct().Count() != openNos.Count || openNos.Any(n => n < 1 || n > total))
                throw AppException.BadRequest($"Klasik soru numaraları 1 ile {total} arasında, birbirinden farklı ve klasik soru sayısı kadar olmalıdır.");
            // Numaraya göre sıralanır; puanlar numaralarıyla birlikte taşınır.
            var order = Enumerable.Range(0, open.Count).OrderBy(i => openNos[i]).ToList();
            (open, openNos) = (order.Select(i => open[i]).ToList(), order.Select(i => openNos[i]).ToList());
        }
        else if (req.OpenPoints is { Count: > 0 }) throw AppException.BadRequest("Klasik soru yalnız karma sınavda tanımlanır.");
        if (req.Booklets.Select(b => b.Booklet.Trim().ToUpperInvariant()).Distinct().Count() != req.Booklets.Count)
            throw AppException.BadRequest("Kitapçık harfleri birbirinden farklı olmalıdır.");
        foreach (var b in req.Booklets)
        {
            if (b.Answers.Count == 0) throw AppException.BadRequest($"Kitapçık {b.Booklet}: en az bir soru olmalıdır.");
            if (b.Points.Count != b.Answers.Count) throw AppException.BadRequest($"Kitapçık {b.Booklet}: her soru için puan girilmelidir.");
            if (b.Points.Any(p => p < 0) || b.Points.Sum() <= 0)
                throw AppException.BadRequest(open.Count == 0
                    ? $"Kitapçık {b.Booklet}: soru puanları eksi olamaz."
                    : $"Kitapçık {b.Booklet}: klasik sorulardan çoktan seçmeli kısma puan kalmadı; klasik soru puanlarını azaltın.");
            if (b.Answers.Any(string.IsNullOrWhiteSpace)) throw AppException.BadRequest($"Kitapçık {b.Booklet}: boş bırakılan soru var.");
            if (!req.AllowMultipleCorrect && b.Answers.Any(a => a.Length > 1 && a != Scoring.CancelledMark))
                throw AppException.BadRequest("Birden fazla doğru şık için ilgili seçeneği işaretleyin.");
            if (Math.Abs(b.Points.Sum() + open.Sum() - req.MaxScore) > 0.01m)
                throw AppException.BadRequest(open.Count == 0
                    ? $"Kitapçık {b.Booklet}: soru puanlarının toplamı ({b.Points.Sum()}) maksimum puana ({req.MaxScore}) eşit olmalıdır."
                    : $"Kitapçık {b.Booklet}: çoktan seçmeli ({b.Points.Sum()}) + klasik ({open.Sum()}) puanların toplamı maksimum puana ({req.MaxScore}) eşit olmalıdır.");
        }

        if (e.FinalizedAt is not null)
        {
            string Keys(IEnumerable<(string B, string K, decimal Max)> ks, IEnumerable<decimal> openPoints, IEnumerable<int> nos) =>
                string.Join("; ", ks.OrderBy(k => k.B).Select(k => $"{k.B}: {k.K} (/{Fmt(k.Max)})"))
                + (openPoints.Any() ? $"; klasik: {string.Join(", ", openPoints.Zip(nos, (p, n) => $"S{n}={Fmt(p)}"))}" : "");
            var booklet0 = e.Booklets().FirstOrDefault() ?? Exam.DefaultBooklet;
            var before = Keys(e.AnswerKeys.Select(k => (k.Booklet, k.Answers, e.MaxScore)), e.OpenQuestionsOf(booklet0).Select(q => q.Points), e.OpenQuestionsOf(booklet0).Select(q => q.No));
            var after = Keys(req.Booklets.Select(b => (b.Booklet.Trim().ToUpperInvariant(), Scoring.FormatKey(b.Answers), req.MaxScore)), open, openNos ?? []);
            if (before != after) await Log(e, "Cevap anahtarı değişti", null, before, after, Reason(e, req.Reason));
        }

        if (e.Format == ExamFormat.Mixed) RenumberOpenScores(e, openNos!);

        // Soru sayıları ve kitapçıklar aynıysa ÖÇ eşleşmeleri korunur; yapı değiştiyse sıfırlanır. Soru kodları (soru bankası kimliği) numarasına göre korunur.
        // Klasik soruların yeri değiştiyse numaralar başka soruyu gösterir; ÖÇ eşleşmeleri korunmaz.
        var sameShape = SameShape(e, req.Booklets.Select(b => (b.Booklet.Trim().ToUpperInvariant(), b.Answers.Count + open.Count)).ToList())
            && (e.Format != ExamFormat.Mixed || e.OpenQuestionsOf(e.Booklets().FirstOrDefault() ?? "").Select(q => q.No).SequenceEqual(openNos!));
        var codes = CodesOf(e);
        ClearQuestionsAndKeys(e, keepOutcomeLinks: sameShape);
        e.MaxScore = req.MaxScore;
        e.AllowMultipleCorrect = req.AllowMultipleCorrect;
        e.BookletCount = req.Booklets.Count;
        e.OpenNumbers = openNos is { Count: > 0 } ? string.Join(",", openNos) : null;
        foreach (var b in req.Booklets)
        {
            var booklet = b.Booklet.Trim().ToUpperInvariant();
            e.AnswerKeys.Add(new AnswerKey { Booklet = booklet, Answers = Scoring.FormatKey(b.Answers) });
            e.Questions.AddRange(Interleave(b.Points, open, openNos ?? []).Select((p, i) => new ExamQuestion { Booklet = booklet, No = i + 1, Points = p, BankCode = codes.GetValueOrDefault((booklet, i + 1)) }));
        }

        Scoring.Rescore(e);
        Advance(e, 3);
        await db.SaveChangesAsync();
        return await ToDtoAsync(e);
    }

    /// <summary>Çoktan seçmeli ve klasik puanları, klasik soruların numaralarına göre tek soru listesinde birleştirir.</summary>
    static IEnumerable<decimal> Interleave(IReadOnlyList<decimal> mc, IReadOnlyList<decimal> open, IReadOnlyList<int> openNos)
    {
        int m = 0, o = 0;
        for (var no = 1; no <= mc.Count + open.Count; no++)
            yield return o < openNos.Count && openNos[o] == no ? open[o++] : mc[m++];
    }

    /// <summary>
    /// Klasik soruların numarası ya da çoktan seçmeli soru sayısı değişince girilmiş klasik puanlar aynı klasik soruda
    /// (sırasına göre) kalsın diye yeni numaralarına taşınır. Anahtar henüz değiştirilmeden çağrılmalıdır.
    /// </summary>
    static void RenumberOpenScores(Exam e, IReadOnlyList<int> newOpenNos)
    {
        foreach (var s in e.Students)
        {
            var oldNos = e.OpenQuestionsOf(e.BookletOf(s)).Select(q => q.No).ToList();
            if (oldNos.Count == 0 || oldNos.SequenceEqual(newOpenNos)) continue;
            var moved = s.QuestionScores.Where(q => oldNos.IndexOf(q.QuestionNo) is var r && r >= 0 && r < newOpenNos.Count)
                .Select(q => new QuestionScore { QuestionNo = newOpenNos[oldNos.IndexOf(q.QuestionNo)], Score = q.Score }).ToList();
            s.QuestionScores.Clear(); // çoktan seçmeli puanlar Rescore ile yeniden yazılır
            s.QuestionScores.AddRange(moved);
        }
    }

    /// <summary>Açık uçlu sınav: tek kitapçık, soru sayısı ve puanları.</summary>
    public async Task<ExamDetailDto> SaveQuestionsAsync(int id, SaveQuestionsRequest req)
    {
        var e = await LoadAsync(id, forEdit: true);
        if (e.Format != ExamFormat.OpenEnded) throw AppException.BadRequest("Soru yapısı yalnız açık uçlu sınavda bu adımda tanımlanır.");
        if (req.Points.Count == 0) throw AppException.BadRequest("En az bir soru olmalıdır.");
        if (req.MaxScore <= 0 || req.Points.Any(p => p < 0)) throw AppException.BadRequest("Maksimum puan 0'dan büyük olmalı, soru puanları eksi olmamalıdır.");
        if (Math.Abs(req.Points.Sum() - req.MaxScore) > 0.01m)
            throw AppException.BadRequest($"Soru puanlarının toplamı ({req.Points.Sum()}) maksimum puana ({req.MaxScore}) eşit olmalıdır.");
        var codes = CodesOf(e);
        var oldPoints = string.Join(", ", e.Questions.OrderBy(q => q.No).Select(q => Fmt(q.Points)));
        var newPoints = string.Join(", ", req.Points.Select(p => Fmt(p)));
        if (e.FinalizedAt is not null && oldPoints != newPoints) await Log(e, "Soru puanları değişti", null, oldPoints, newPoints, Reason(e, req.Reason));
        var sameCount = e.Questions.Count == req.Points.Count;
        db.ExamQuestions.RemoveRange(e.Questions);
        e.Questions.Clear();
        if (!sameCount)
        {
            db.QuestionOutcomes.RemoveRange(e.QuestionOutcomes.Where(q => q.QuestionNo > req.Points.Count));
        }
        e.MaxScore = req.MaxScore;
        e.Questions.AddRange(req.Points.Select((p, i) => new ExamQuestion { Booklet = Exam.DefaultBooklet, No = i + 1, Points = p, BankCode = codes.GetValueOrDefault((Exam.DefaultBooklet, i + 1)) }));
        foreach (var s in e.Students)
        {
            s.QuestionScores.RemoveAll(q => q.QuestionNo > req.Points.Count || q.Score > req.Points[q.QuestionNo - 1]);
            s.RawScore = s.QuestionScores.Sum(q => q.Score);
        }
        Advance(e, 3);
        await db.SaveChangesAsync();
        return await ToDtoAsync(e);
    }

    // ---------- Adım 3: Veri eşleştirme ----------

    public async Task<List<MatchRowDto>> MatchingAsync(int id)
    {
        var e = await LoadAsync(id, forEdit: false);
        return AccessService.Supervises(await access.MeAsync()) ? [] : await MatchingFor(e);
    }

    /// <summary>Final/bütünlemede: aynı dersin tamamlanmış en güncel vizesine girmiş öğrencilerin numaraları.</summary>
    async Task<HashSet<string>> MidtermAttendeesAsync(Exam e)
    {
        if (e.Type.IsMidterm()) return [];
        var nos = await db.Exams.Where(x => x.CourseId == e.CourseId && x.Type == ExamType.Midterm && x.IsCompleted && x.DeletedAt == null)
            .OrderByDescending(x => x.CreatedAt).Take(1)
            .SelectMany(x => x.Students.Where(s => s.InOptic || s.MarkedFailed || s.AdjustedScore != null || s.QuestionScores.Any()).Select(s => s.StudentNo)).ToListAsync();
        return [.. nos];
    }

    async Task<List<MatchRowDto>> MatchingFor(Exam e) => Matching(e, await MidtermAttendeesAsync(e));

    /// <summary>Vizeye girip bu sınava girmemiş, nedeni yazılmamış öğrenci (yalnız uyarı; devam etmeyi engellemez).</summary>
    static bool Unexplained(ExamStudent s, HashSet<string> midterm) => !s.Attended && s.InClassList && string.IsNullOrEmpty(s.AbsenceReason) && midterm.Contains(s.StudentNo);

    static List<MatchRowDto> Matching(Exam e, HashSet<string> midterm) =>
        e.Students.OrderBy(s => s.StudentNo).Select(s =>
        {
            var status = s.InOptic && s.InClassList ? MatchStatus.Matched : s.InOptic ? MatchStatus.OnlyInOptic : MatchStatus.OnlyInList;
            var suggestion = status == MatchStatus.OnlyInOptic ? Suggest(e, s) : null;
            return new MatchRowDto(s.Id, status, s.StudentNo, s.FullName, s.Booklet, s.OpticLine, s.InOptic && s.OpticLine is null, s.MarkedFailed,
                suggestion?.Candidate.Id, suggestion?.Reason, s.AbsenceReason,
                s.InOptic && s.InClassList && s.OpticName is { Length: > 0 } on && !StudentMatcher.NamesAgree(on, s.FullName) ? $"Optikteki ad \"{on}\" listedeki adla uyuşmuyor; yanlış eşleşme olabilir." : null,
                Unexplained(s, midterm));
        }).ToList();

    /// <summary>Listede bulunamayan optik kaydı için, optikte çıkmamış liste öğrencileri arasından öneri.</summary>
    static (ExamStudent Candidate, string Reason)? Suggest(Exam e, ExamStudent opticOnly) =>
        StudentMatcher.Suggest(opticOnly.StudentNo, opticOnly.FullName, e.Students.Where(x => x.InClassList && !x.InOptic), x => x.StudentNo, x => x.FullName);

    /// <summary>Listede bulunamayan optik satırını, sınava girmemiş görünen liste öğrencisine bağlar.</summary>
    public async Task<List<MatchRowDto>> FixMatchAsync(int id, MatchFixRequest req)
    {
        var e = await LoadAsync(id, forEdit: true);
        var opticOnly = e.Students.FirstOrDefault(s => s.Id == req.OpticStudentId && s.InOptic && !s.InClassList);
        var listOnly = e.Students.FirstOrDefault(s => s.Id == req.ListStudentId && s.InClassList && !s.InOptic);
        if (opticOnly is null || listOnly is null) throw AppException.BadRequest("Eşleştirme için geçersiz seçim.");
        await Log(e, "Optik kaydı eşleştirildi", Who(listOnly), $"Optikteki {opticOnly.StudentNo} {opticOnly.FullName} (satır {opticOnly.OpticLine})", Who(listOnly));

        listOnly.InOptic = true;
        listOnly.Booklet = opticOnly.Booklet;
        listOnly.RawAnswers = opticOnly.RawAnswers;
        listOnly.OpticLine = opticOnly.OpticLine;
        listOnly.OpticName = opticOnly.FullName;
        listOnly.OpticExtra = opticOnly.OpticExtra;
        listOnly.QuestionScores.AddRange(opticOnly.QuestionScores
            .Where(q => e.IsOpen(e.BookletOf(opticOnly), q.QuestionNo) && listOnly.QuestionScores.All(x => x.QuestionNo != q.QuestionNo))
            .Select(q => new QuestionScore { QuestionNo = q.QuestionNo, Score = q.Score }).ToList());
        db.ExamStudents.Remove(opticOnly);
        e.Students.Remove(opticOnly);
        Scoring.Rescore(e);
        await db.SaveChangesAsync();
        return await MatchingFor(e);
    }

    /// <summary>
    /// Listede olup optikte çıkmayan öğrenci için: işaretlemeleri elle girer (kendi kitapçığının anahtarıyla puanlanır),
    /// girilmiş elle kaydı kaldırır (Answers null) ve "kaldı" işaretini koyar/kaldırır. Optikten gelen kayda dokunmaz.
    /// </summary>
    public async Task<List<MatchRowDto>> ManualEntryAsync(int id, int studentId, ManualEntryRequest req)
    {
        var e = await LoadAsync(id, forEdit: true);
        var s = e.Students.FirstOrDefault(x => x.Id == studentId && x.InClassList)
                ?? throw AppException.NotFound("Öğrenci sınıf listesinde bulunamadı.");
        if (s.OpticLine is not null) throw AppException.BadRequest("Bu öğrencinin optik kaydı var; işaretlemeleri optikten gelir.");
        static string State(ExamStudent x) =>
            x.MarkedFailed ? "Kaldı" : x.InOptic ? $"Kitapçık {x.Booklet}: {x.RawAnswers.TrimEnd()}" : x.AbsenceReason is { } r ? $"Girmedi ({r})" : "Girmedi";
        var absence = req.AbsenceReason?.Trim();
        if (absence is { Length: > 200 }) throw AppException.BadRequest("Sınava girmeme nedeni en çok 200 karakter olabilir.");
        var before = State(s);
        if (req.Answers is not null)
        {
            if (!e.HasOptic) throw AppException.BadRequest("İşaretleme girişi yalnız çoktan seçmeli ve karma sınavda yapılır; açık uçlu sınavda puanları Puan Girişi adımında girin.");
            var booklet = (req.Booklet ?? "").Trim().ToUpperInvariant();
            var count = e.McQuestionsOf(booklet).Count;
            if (count == 0) throw AppException.BadRequest($"Kitapçık {booklet} bu sınavda yok.");
            var answers = req.Answers.ToUpperInvariant();
            if (answers.Length > count) throw AppException.BadRequest($"Kitapçık {booklet} {count} sorulu; {answers.Length} işaret girildi.");
            if (answers.Any(c => c != ' ' && !Scoring.Options.Contains(c)))
                throw AppException.BadRequest($"İşaretler yalnız {Scoring.Options} ya da boşluk (boş bırakılan soru) olabilir.");
            s.Booklet = booklet;
            s.RawAnswers = answers.PadRight(count);
            s.InOptic = true;
        }
        else if (s.InOptic)
        {
            s.InOptic = false;
            s.RawAnswers = "";
        }
        s.MarkedFailed = req.MarkedFailed;
        // Neden yalnız sınava girmemiş (cevabı yok, kaldı değil) öğrencide tutulur.
        s.AbsenceReason = s.InOptic || s.MarkedFailed || string.IsNullOrEmpty(absence) ? null : absence;
        if (State(s) != before)
            await Log(e, req.MarkedFailed ? "Kaldı işareti" : before == "Kaldı" ? "Kaldı işareti kaldırıldı" : s.InOptic ? "Elle cevap girişi" : "Sınava girmeme nedeni",
                Who(s), before, State(s), Reason(e, req.Reason));
        Scoring.Rescore(e);
        await db.SaveChangesAsync();
        return await MatchingFor(e);
    }

    /// <summary>
    /// Yanlış yazılan numara, ad ve optik harfini (kitapçık) sonradan düzeltir. Numara başka öğrencide varsa reddedilir;
    /// kitapçık değişince öğrenci yeni anahtarıyla yeniden puanlanır. Kesinleşmiş sınavda gerekçe ister, işlem kaydına yazılır.
    /// </summary>
    public async Task<List<MatchRowDto>> UpdateStudentInfoAsync(int id, int studentId, StudentInfoRequest req)
    {
        var e = await LoadAsync(id, forEdit: true);
        var s = e.Students.FirstOrDefault(x => x.Id == studentId) ?? throw AppException.NotFound("Öğrenci bulunamadı.");
        var no = (req.StudentNo ?? "").Trim();
        var name = (req.FullName ?? "").Trim();
        if (no.Length is 0 or > 20) throw AppException.BadRequest("Öğrenci numarası 1-20 karakter olmalıdır.");
        if (name.Length is 0 or > 200) throw AppException.BadRequest("Ad soyad 1-200 karakter olmalıdır.");
        if (e.Students.Any(x => x != s && x.StudentNo == no)) throw AppException.BadRequest($"{no} numarası bu sınavda başka bir öğrencide kayıtlı.");
        var booklet = s.Booklet;
        if (s.InOptic && !string.IsNullOrWhiteSpace(req.Booklet))
        {
            booklet = req.Booklet.Trim().ToUpperInvariant();
            if (booklet != s.Booklet && e.Booklets().Count > 0 && !e.Booklets().Contains(booklet)) throw AppException.BadRequest($"Kitapçık {booklet} bu sınavda yok.");
        }
        if (no == s.StudentNo && name == s.FullName && booklet == s.Booklet) return await MatchingFor(e);
        string Desc(string n, string f, string b) => $"{n} {f}" + (s.InOptic ? $" · Kitapçık {b}" : "");
        await Log(e, "Öğrenci bilgisi düzeltildi", Who(s), Desc(s.StudentNo, s.FullName, s.Booklet), Desc(no, name, booklet), Reason(e, req.Reason));
        s.StudentNo = no;
        s.FullName = name;
        s.Booklet = booklet;
        Scoring.Rescore(e);
        await db.SaveChangesAsync();
        return await MatchingFor(e);
    }

    public async Task AdvanceAsync(int id, int step)
    {
        var e = await LoadAsync(id, forEdit: true);
        Advance(e, step);
        await db.SaveChangesAsync();
    }

    // ---------- Adım 4: Not düzenleme ----------

    public async Task<List<ExamStudentDto>> StudentsAsync(int id)
    {
        var e = await LoadAsync(id, forEdit: false);
        return AccessService.Supervises(await access.MeAsync()) ? [] : e.Students.OrderBy(s => s.StudentNo).Select(ToDto).ToList();
    }

    public async Task UpdateScoresAsync(int id, List<StudentScoreUpdate> updates)
    {
        var e = await LoadAsync(id, forEdit: true);
        foreach (var u in updates)
        {
            var s = e.Students.FirstOrDefault(x => x.Id == u.StudentId);
            if (s is null) continue;
            if (u.AdjustedScore is < 0 || u.AdjustedScore > e.MaxScore)
                throw AppException.BadRequest($"{s.StudentNo}: puan 0 ile {e.MaxScore} arasında olmalıdır.");
            if (u.Bonus < 0 || u.Bonus > e.MaxScore)
                throw AppException.BadRequest($"{s.StudentNo}: bonus 0 ile {e.MaxScore} arasında olmalıdır.");
            if (s.AdjustedScore != u.AdjustedScore) await Log(e, "Puan düzeltme", Who(s), Fmt(s.AdjustedScore), Fmt(u.AdjustedScore), Reason(e, u.Reason));
            if (s.Bonus != u.Bonus) await Log(e, "Bonus", Who(s), Fmt(s.Bonus), Fmt(u.Bonus), Reason(e, u.Reason));
            s.AdjustedScore = u.AdjustedScore;
            s.Bonus = u.Bonus;
        }
        await db.SaveChangesAsync();
    }

    public async Task BonusAsync(int id, BonusRequest req)
    {
        var e = await LoadAsync(id, forEdit: true);
        if (req.Bonus < 0 || req.Bonus > e.MaxScore) throw AppException.BadRequest($"Bonus 0 ile {e.MaxScore} arasında olmalıdır.");
        foreach (var s in e.Students.Where(s => req.StudentIds.Contains(s.Id) && s.Bonus != req.Bonus))
        {
            await Log(e, "Bonus", Who(s), Fmt(s.Bonus), Fmt(req.Bonus), Reason(e, req.Reason));
            s.Bonus = req.Bonus;
        }
        await db.SaveChangesAsync();
    }

    static string KindLabel(ProjectKind k) => k switch { ProjectKind.Homework => "Ödev", ProjectKind.Quiz => "Quiz", ProjectKind.Practice => "Uygulama", _ => "Proje" };

    /// <summary>Ek not ekler ya da (componentId verilirse) günceller; adı boşsa "Quiz 2" gibi sıradaki ad verilir. Payların toplamı en çok 100.</summary>
    public async Task<ExamComponentDto> SaveComponentAsync(int id, int? componentId, SaveComponentRequest req)
    {
        var e = await LoadAsync(id, forEdit: true);
        if (!Enum.IsDefined(req.Kind)) throw AppException.BadRequest("Geçersiz not türü.");
        var c = componentId is null ? new ExamComponent() : e.Components.FirstOrDefault(x => x.Id == componentId) ?? throw AppException.NotFound("Ek not bulunamadı.");
        if (req.Weight is < 0 or > 100) throw AppException.BadRequest("Pay 0 ile 100 arasında olmalıdır.");
        var total = e.Components.Where(x => x != c).Sum(x => x.Weight) + req.Weight;
        if (total > 100) throw AppException.BadRequest($"Ek notların payları toplamı %{total} olamaz; en çok %100.");
        var name = req.Name?.Trim();
        if (componentId is not null && c.Weight != req.Weight)
            await Log(e, "Ek not payı değişti", c.Name, $"%{c.Weight}", $"%{req.Weight}", Reason(e, req.Reason));
        else if (componentId is null && e.FinalizedAt is not null)
            await Log(e, "Ek not eklendi", name, null, $"%{req.Weight}", Reason(e, req.Reason));
        c.Kind = req.Kind;
        c.Name = string.IsNullOrEmpty(name) ? $"{KindLabel(req.Kind)} {e.Components.Count(x => x.Kind == req.Kind && x != c) + 1}" : name;
        c.Weight = req.Weight;
        if (componentId is null) e.Components.Add(c);
        await db.SaveChangesAsync();
        return new ExamComponentDto(c.Id, c.Kind, c.Name, c.Weight);
    }

    public async Task DeleteComponentAsync(int id, int componentId, string? reason = null)
    {
        var e = await LoadAsync(id, forEdit: true);
        var c = e.Components.FirstOrDefault(x => x.Id == componentId) ?? throw AppException.NotFound("Ek not bulunamadı.");
        await Log(e, "Ek not silindi", c.Name, $"%{c.Weight}, {e.Students.Count(s => s.ComponentScoreOf(c) is not null)} not", null, Reason(e, reason));
        db.ComponentScores.RemoveRange(e.Students.SelectMany(st => st.ComponentScores).Where(x => x.ExamComponentId == componentId));
        db.ExamComponents.Remove(c);
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Proje/ödev/quiz notları. .xlsx: 1. sütun no, 2. sütun not. .txt: optik form düzeninde (admin ayarı),
    /// ilk satır cevap anahtarı; not = doğru sayısı / soru sayısı × 100 (iptal soru herkese doğru).
    /// </summary>
    public async Task<ProjectScoresResult> ComponentScoresAsync(int id, int componentId, Stream file, string fileName = "notlar.xlsx", string? reason = null)
    {
        var e = await LoadAsync(id, forEdit: true);
        var component = e.Components.FirstOrDefault(x => x.Id == componentId) ?? throw AppException.NotFound("Ek not bulunamadı.");
        var rows = new List<(string Where, string No, decimal Score)>();
        if (fileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
        {
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms);
            var (_, parsed) = OpticParser.ParseBest(OpticParser.Decode(ms.ToArray()), await TemplatesForAsync(e.Course),
                e.Students.Select(s => s.StudentNo).ToHashSet());
            var key = parsed.AnswerKey?.Select(char.ToUpperInvariant).Select(c => Scoring.Options.Contains(c) ? c.ToString() : Scoring.CancelledMark).ToList();
            if (key is null || key.Count == 0) throw AppException.BadRequest($"{fileName}: cevap anahtarı satırı bulunamadı (ilk satır ya da \"CEVAP ANAHTARI\" yazan satır).");
            foreach (var r in parsed.Records)
            {
                var correct = key.Where((k, i) => Scoring.IsCorrect(Scoring.AnswerAt(r.Answers, i), k)).Count();
                rows.Add(($"Satır {r.Line}", r.StudentNo, Math.Round(correct * 100m / key.Count, 2)));
            }
        }
        else
        {
            if (!fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) throw AppException.BadRequest($"{fileName}: not dosyası .xlsx ya da optik .txt olmalıdır.");
            using var wb = new XLWorkbook(file);
            foreach (var row in wb.Worksheets.First().RowsUsed())
            {
                var no = row.Cell(1).GetString().Trim();
                if (row.Cell(2).TryGetValue<decimal>(out var score) && no.Length > 0) rows.Add(($"Satır {row.RowNumber()}", no, score));
            }
        }

        int updated = 0;
        var unknown = new List<string>();
        foreach (var (where, no, score) in rows)
        {
            if (score is < 0 or > 100) throw AppException.BadRequest($"{where} ({no}): {component.Name} notu 0 ile 100 arasında olmalıdır.");
            // Önce tam numara; benzer numara yalnız tek adayla eşleşiyorsa kabul edilir.
            var s = e.Students.FirstOrDefault(x => x.StudentNo == no);
            if (s is null && e.Students.Where(x => StudentMatcher.SameNumber(x.StudentNo, no)).ToList() is [var only]) s = only;
            if (s is null) { unknown.Add(no); continue; }
            var cs = s.ComponentScores.FirstOrDefault(x => x.ExamComponentId == componentId);
            if ((cs is not null && cs.Score != score) || (cs is null && e.FinalizedAt is not null))
                await Log(e, $"Ek not ({component.Name})", Who(s), Fmt(cs?.Score), Fmt(score), Reason(e, reason));
            if (cs is null) s.ComponentScores.Add(new ComponentScore { ExamComponent = component, Score = score });
            else cs.Score = score;
            updated++;
        }
        await db.SaveChangesAsync();
        return new ProjectScoresResult(updated, unknown);
    }

    /// <summary>Seçilen öğrencilerin hepsine bir ek nottan aynı notu (0..100) yazar; seçilmeyenlere dokunulmaz.</summary>
    public async Task<ProjectScoresResult> FillComponentAsync(int id, int componentId, FillComponentRequest req)
    {
        var e = await LoadAsync(id, forEdit: true);
        var component = e.Components.FirstOrDefault(x => x.Id == componentId) ?? throw AppException.NotFound("Ek not bulunamadı.");
        if (req.Score is < 0 or > 100) throw AppException.BadRequest($"{component.Name} notu 0 ile 100 arasında olmalıdır.");
        int updated = 0;
        foreach (var s in e.Students.Where(x => req.StudentIds.Contains(x.Id)))
        {
            var cs = s.ComponentScores.FirstOrDefault(x => x.ExamComponentId == componentId);
            if ((cs is not null && cs.Score != req.Score) || (cs is null && e.FinalizedAt is not null))
                await Log(e, $"Ek not ({component.Name})", Who(s), Fmt(cs?.Score), Fmt(req.Score), Reason(e, req.Reason));
            if (cs is null) s.ComponentScores.Add(new ComponentScore { ExamComponent = component, Score = req.Score });
            else cs.Score = req.Score;
            updated++;
        }
        await db.SaveChangesAsync();
        return new ProjectScoresResult(updated, new());
    }

    static Exam EnsureOpenQuestions(Exam e)
    {
        if (e.Format == ExamFormat.MultipleChoice) throw AppException.BadRequest("Soru bazlı puan girişi yalnız açık uçlu ve karma sınavda yapılır.");
        if (e.Booklets().All(b => e.OpenQuestionsOf(b).Count == 0))
            throw AppException.BadRequest(e.Format == ExamFormat.Mixed ? "Önce Cevap Anahtarı adımında klasik soruları tanımlayın." : "Önce Soru Yapısı adımında soruları tanımlayın.");
        return e;
    }

    /// <summary>
    /// Klasik soru puanlarını yazar (açık uçluda tüm sorular, karmada klasik sorular); her puan 0..soru puanı.
    /// Önce hepsi doğrulanır, sonra yazılır: hatalı bir hücre yüzünden yarım kayıt olmaz.
    /// </summary>
    async Task ApplyQuestionScoresAsync(Exam e, IEnumerable<(ExamStudent S, string Where, IReadOnlyDictionary<int, decimal> Scores, string? Reason)> rows)
    {
        var list = rows.ToList();
        foreach (var (s, where, scores, _) in list)
        {
            var open = e.OpenQuestionsOf(e.BookletOf(s)).ToDictionary(q => q.No, q => q.Points);
            foreach (var (no, score) in scores)
            {
                if (!open.TryGetValue(no, out var max)) throw AppException.BadRequest($"{where} ({s.StudentNo}): Soru {no} puanı elle girilen bir soru değil.");
                if (score < 0 || score > max) throw AppException.BadRequest($"{where} ({s.StudentNo}), Soru {no}: puan 0 ile {Fmt(max)} arasında olmalıdır.");
            }
        }
        foreach (var (s, _, scores, reason) in list)
        {
            foreach (var (no, score) in scores)
            {
                var qs = s.QuestionScores.FirstOrDefault(x => x.QuestionNo == no);
                if ((qs is not null && qs.Score != score) || (qs is null && e.FinalizedAt is not null))
                    await Log(e, "Soru puanı", $"{Who(s)} · Soru {no}", Fmt(qs?.Score), Fmt(score), Reason(e, reason));
                if (qs is null) s.QuestionScores.Add(new QuestionScore { QuestionNo = no, Score = score });
                else qs.Score = score;
            }
            s.RawScore = s.QuestionScores.Sum(q => q.Score);
        }
    }

    /// <summary>Açık uçlu / karma sınav: soru bazlı puan girişi (ekrandaki tablo).</summary>
    public async Task QuestionScoresAsync(int id, List<QuestionScoresUpdate> updates)
    {
        var e = EnsureOpenQuestions(await LoadAsync(id, forEdit: true));
        var found = updates.Select(u => (S: e.Students.FirstOrDefault(x => x.Id == u.StudentId), u)).Where(x => x.S is not null).ToList();
        await ApplyQuestionScoresAsync(e, found.Select(x => (x.S!, "Puan tablosu", (IReadOnlyDictionary<int, decimal>)x.u.Scores, x.u.Reason)));
        // Tabloda boşaltılan hücre: puan silinir (hiç puanı ve optik kaydı kalmayan öğrenci "girmedi" olur).
        foreach (var (s, u) in found)
        {
            foreach (var no in u.Clear ?? [])
            {
                if (!e.IsOpen(e.BookletOf(s!), no) || s!.QuestionScores.FirstOrDefault(x => x.QuestionNo == no) is not { } qs) continue;
                await Log(e, "Soru puanı", $"{Who(s)} · Soru {no}", Fmt(qs.Score), Fmt(null), Reason(e, u.Reason));
                s.QuestionScores.Remove(qs);
                s.RawScore = s.QuestionScores.Sum(q => q.Score);
            }
        }
        Advance(e, 4);
        await db.SaveChangesAsync();
    }

    static readonly System.Text.RegularExpressions.Regex QuestionHeader = new(@"^\s*(?:S|Soru)\s*(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Puan şablonu: öğrenci no, ad soyad ve her klasik soru için "S{no} (/puan)" sütunu; girilmiş puanlar doludur.</summary>
    public async Task<byte[]> QuestionScoresTemplateAsync(int id)
    {
        var e = EnsureOpenQuestions(await LoadAsync(id, forEdit: false));
        var questions = e.OpenQuestionsOf(e.Booklets().First());
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Puanlar");
        ws.Cell(1, 1).Value = "Öğrenci No";
        ws.Cell(1, 2).Value = "Ad Soyad";
        for (var j = 0; j < questions.Count; j++) ws.Cell(1, 3 + j).Value = $"S{questions[j].No} (/{Fmt(questions[j].Points)})";
        var row = 2;
        foreach (var s in e.Students.Where(s => s.InClassList || s.InOptic).OrderBy(s => s.StudentNo))
        {
            ws.Cell(row, 1).SetValue(s.StudentNo); // metin: baştaki sıfırlar korunsun
            ws.Cell(row, 2).Value = s.FullName;
            for (var j = 0; j < questions.Count; j++)
                if (s.QuestionScores.FirstOrDefault(q => q.QuestionNo == questions[j].No) is { } qs) ws.Cell(row, 3 + j).Value = qs.Score;
            row++;
        }
        ws.Row(1).Style.Font.Bold = true;
        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Excel'den klasik soru puanları. Başlık satırında "Öğrenci No" (yoksa 1. sütun) ve "S{no}" / "Soru {no}" sütunları aranır;
    /// boş hücreye dokunulmaz. Numara önce tam, olmazsa tek adaylı benzer numarayla eşleşir; listede olmayan numaralar bildirilir.
    /// </summary>
    public async Task<ProjectScoresResult> QuestionScoresExcelAsync(int id, Stream file, string fileName, string? reason = null)
    {
        var e = EnsureOpenQuestions(await LoadAsync(id, forEdit: true));
        if (!fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) throw AppException.BadRequest($"{fileName}: puan dosyası .xlsx olmalıdır.");
        XLWorkbook wb;
        try { wb = new XLWorkbook(file); }
        catch (Exception ex) { throw AppException.BadRequest($"{fileName} okunamadı: {ex.Message}"); }
        using var _ = wb;
        var ws = wb.Worksheets.First();
        // Başlık satırı: soru sütunu içeren ilk satır (üstte başlık/açıklama satırları olabilir).
        var header = ws.RowsUsed().Take(20).FirstOrDefault(r => r.CellsUsed().Any(c => QuestionHeader.IsMatch(c.GetString())))
                     ?? throw AppException.BadRequest($"{fileName}: \"S1\", \"S2\"… başlıklı soru sütunu bulunamadı. Şablonu indirip doldurun.");
        var columns = header.CellsUsed().Select(c => (Col: c.Address.ColumnNumber, M: QuestionHeader.Match(c.GetString())))
            .Where(x => x.M.Success).Select(x => (x.Col, No: int.Parse(x.M.Groups[1].Value))).ToList();
        var noCol = header.CellsUsed().FirstOrDefault(c => c.GetString().Contains("no", StringComparison.OrdinalIgnoreCase) && !QuestionHeader.IsMatch(c.GetString()))?.Address.ColumnNumber ?? 1;

        var rows = new List<(ExamStudent, string, IReadOnlyDictionary<int, decimal>, string?)>();
        var unknown = new List<string>();
        foreach (var r in ws.RowsUsed().Where(r => r.RowNumber() > header.RowNumber()))
        {
            var no = r.Cell(noCol).GetString().Trim();
            if (no.Length == 0) continue;
            var scores = new Dictionary<int, decimal>();
            foreach (var (col, qno) in columns)
            {
                var cell = r.Cell(col);
                if (cell.IsEmpty()) continue;
                if (!cell.TryGetValue<decimal>(out var v) && !decimal.TryParse(cell.GetString().Replace(',', '.'), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out v))
                    throw AppException.BadRequest($"Satır {r.RowNumber()} ({no}), S{qno}: \"{cell.GetString()}\" sayı değil.");
                scores[qno] = v;
            }
            if (scores.Count == 0) continue;
            var s = e.Students.FirstOrDefault(x => x.StudentNo == no);
            if (s is null && e.Students.Where(x => StudentMatcher.SameNumber(x.StudentNo, no)).ToList() is [var only]) s = only;
            if (s is null) { unknown.Add(no); continue; }
            rows.Add((s, $"Satır {r.RowNumber()}", scores, reason));
        }
        if (rows.Count == 0 && unknown.Count == 0) throw AppException.BadRequest($"{fileName}: puan girilmiş satır bulunamadı.");
        await ApplyQuestionScoresAsync(e, rows);
        Advance(e, 4);
        await db.SaveChangesAsync();
        return new ProjectScoresResult(rows.Count, unknown);
    }

    // ---------- Adım 5: Öğrenme çıktıları ----------

    public async Task<ExamDetailDto> SaveQuestionOutcomesAsync(int id, SaveQuestionOutcomesRequest req)
    {
        var e = await LoadAsync(id, forEdit: true);
        var outcomeIds = e.Course.Outcomes.Select(o => o.Id).ToHashSet();
        var questions = e.Questions.Select(q => (q.Booklet, q.No)).ToHashSet();
        static string Links(IEnumerable<(string B, int No, int Oc)> l) => string.Join("; ", l.OrderBy(x => x.B).ThenBy(x => x.No).ThenBy(x => x.Oc).Select(x => $"{x.B}{x.No}→{x.Oc}"));
        var oldLinks = Links(e.QuestionOutcomes.Select(q => (q.Booklet, q.QuestionNo, q.LearningOutcomeId)));
        db.QuestionOutcomes.RemoveRange(e.QuestionOutcomes);
        e.QuestionOutcomes.Clear();
        e.QuestionOutcomes.AddRange(req.Links
            .Select(l => l with { Booklet = l.Booklet.Trim().ToUpperInvariant() })
            .Where(l => outcomeIds.Contains(l.LearningOutcomeId) && questions.Contains((l.Booklet, l.QuestionNo)))
            .DistinctBy(l => (l.Booklet, l.QuestionNo, l.LearningOutcomeId))
            .Select(l => new QuestionOutcome { Booklet = l.Booklet, QuestionNo = l.QuestionNo, LearningOutcomeId = l.LearningOutcomeId }));
        e.IsCompleted = true;
        var newLinks = Links(e.QuestionOutcomes.Select(q => (q.Booklet, q.QuestionNo, q.LearningOutcomeId)));
        if (e.FinalizedAt is not null && oldLinks != newLinks) await Log(e, "Soru-ÖÇ eşleşmesi değişti", null, oldLinks, newLinks);
        if (e.FinalizedAt is null)
        {
            e.FinalizedAt = DateTime.UtcNow;
            await Log(e, "Sonuçlar kesinleşti", null, null, $"{e.Students.Count(s => s.Attended)} öğrenci");
        }
        Advance(e, 5);
        await db.SaveChangesAsync();
        return await ToDtoAsync(e);
    }

    /// <summary>
    /// "Yapay Zeka ile Eşleştir" (Kaan, kaan/oc-eslestirme): soru kağıdı iki bağımsız turda değerlendirilir; iki turun da önerdiği
    /// işaretler Links, yalnız birinin önerdikleri Uncertain olarak döner (arayüz bunları işaretlemeden vurgular). Adaylar dersin
    /// çıktıları ve (sorumluysa) Bologna'da olup derse eklenmemiş çıktılardır; önerilen Bologna çıktısı derse eklenir.
    /// Eşleşmeleri kaydetmez. İlk turun önerisi saklanır: onaylanınca sonraki isteme örnek olur, uyum paneli isabeti ölçer.
    /// </summary>
    /// <summary>
    /// Kitapçık kağıtlarını yapay zekâyla karşılaştırır (temel: alfabetik ilk kitapçık). Aynı soru (sırası ya da şıkları değişmiş olsa da)
    /// soru bankasında tek soru sayılsın diye ortak koda bağlanır; diğer kitapçıkta ÖÇ eşleşmesi boş olan soru temeldekini alır.
    /// Farklı sorulara dokunulmaz.
    /// </summary>
    public async Task<BookletMatchDto> MatchBookletsAsync(int id)
    {
        var e = await LoadAsync(id, forEdit: true);
        var docs = await db.ExamDocuments.Where(d => d.ExamId == e.Id).OrderBy(d => d.Booklet).ToListAsync();
        if (docs.Count < 2) throw AppException.BadRequest("Karşılaştırmak için en az iki kitapçığın soru kağıdını yükleyin.");
        var basis = docs[0].Booklet;
        var (model, raw) = await ai.MatchBookletsAsync(docs.Select(d => (d.Booklet, d.ContentType, d.Data)).ToList());
        ExamQuestion? Q(string b, int no) => e.Questions.FirstOrDefault(q => q.Booklet == b && q.No == no);

        var pairs = new List<BookletPairDto>();
        var summary = new List<string>();
        foreach (var b in docs.Skip(1).Select(d => d.Booklet))
        {
            // Model sistemde olmayan soru ya da aynı temel soruyu iki kez verirse o eşleşme atılır.
            var mine = raw.Where(m => m.Booklet.Trim().ToUpperInvariant() == b && Q(b, m.QuestionNo) is not null)
                .DistinctBy(m => m.QuestionNo).ToList();
            var used = new HashSet<int>();
            foreach (var q in e.QuestionsOf(b))
            {
                var m = mine.FirstOrDefault(x => x.QuestionNo == q.No);
                var baseNo = m is not null && Q(basis, m.BaseQuestionNo) is not null && used.Add(m.BaseQuestionNo) ? m.BaseQuestionNo : 0;
                pairs.Add(new BookletPairDto(b, q.No, baseNo));
            }
            var same = pairs.Where(p => p.Booklet == b && p.BaseNo > 0).ToList();
            var other = pairs.Where(p => p.Booklet == b && p.BaseNo == 0).Select(p => p.No).ToList();
            var order = same.All(p => p.No == p.BaseNo) ? "aynı sırada" : "sırası farklı";
            summary.Add(other.Count == 0
                ? $"Kitapçık {b}: {same.Count} sorunun tamamı {basis} ile aynı ({order})."
                : same.Count == 0
                    ? $"Kitapçık {b}: soruların hiçbiri {basis} ile aynı değil; ayrı sorular olarak kaydedildi."
                    : $"Kitapçık {b}: {same.Count} soru {basis} ile aynı ({order}); farklı soru: {string.Join(", ", other.Select(n => $"{b}-{n}"))}.");

            foreach (var p in same)
            {
                var a = Q(basis, p.BaseNo)!;
                var q = Q(b, p.No)!;
                a.BankCode ??= $"{e.Course.Code}-{e.Course.AcademicYear[..4]}{ExcelExport.ExamTypeName(e.Type)[0]}-{basis}{a.No:00}".ToUpperInvariant();
                if (q.BankCode is null) q.BankCode = a.BankCode;
                else if (q.BankCode != a.BankCode) summary.Add($"{b}-{q.No} sorusunun kendi kodu ({q.BankCode}) olduğu için {basis}-{a.No} ile birleştirilmedi.");
                // Aynı soru aynı çıktıları ölçer: eşin ÖÇ'leri temeldekiyle eşitlenir (temelde hiç yoksa dokunulmaz).
                var baseLinks = e.QuestionOutcomes.Where(o => o.Booklet == basis && o.QuestionNo == a.No).Select(o => o.LearningOutcomeId).ToList();
                if (baseLinks.Count > 0)
                {
                    e.QuestionOutcomes.RemoveAll(o => o.Booklet == b && o.QuestionNo == q.No);
                    e.QuestionOutcomes.AddRange(baseLinks.Select(id => new QuestionOutcome { Booklet = b, QuestionNo = q.No, LearningOutcomeId = id }));
                }
            }
        }
        await Log(e, "Kitapçıklar karşılaştırıldı", string.Join(", ", docs.Select(d => d.Booklet)), null, $"{model}: {string.Join(" ", summary)} · {ai.TakeUsage()}");
        await db.SaveChangesAsync();
        return new BookletMatchDto(basis, summary, pairs, model);
    }

    public async Task<OutcomeSuggestionDto> SuggestOutcomesAsync(int id, string booklet)
    {
        var e = await LoadAsync(id, forEdit: true);
        booklet = (booklet ?? "").Trim().ToUpperInvariant();
        var doc = await QuestionPaperAsync(e, booklet);
        var questionNos = e.Questions.Where(q => q.Booklet == booklet).Select(q => q.No).Order().ToList();
        if (questionNos.Count == 0) throw AppException.BadRequest($"Kitapçık {booklet} için soru yok.");

        // Aday numaraları: dersteki çıktılar kendi ÖÇ numarasıyla, Bologna'dan eklenebilecekler sonrakilerle (örneklerdeki ÖÇ numaraları tutarlı kalsın).
        var existing = e.Course.Outcomes.OrderBy(o => o.OrderNo).ToList();
        var catalogOnly = AccessService.IsResponsible(await access.MeAsync(), e.Course)
            ? BolognaCatalog.NotYetAdded(e.Course.Code, existing.Select(o => o.Description)) : [];
        var next = existing.Count == 0 ? 1 : existing.Max(o => o.OrderNo) + 1;
        var candidates = existing.Select(o => (o.OrderNo, o.Description)).Concat(catalogOnly.Select((d, i) => (OrderNo: next + i, Description: d))).ToList();
        if (candidates.Count == 0) throw AppException.BadRequest("Önce dersin öğrenme çıktılarını ekleyin.");
        var known = candidates.Select(c => c.OrderNo).ToHashSet();

        var examples = await ApprovedExamplesAsync(e);
        var runs = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            try { return (Ok: true, Result: await ai.SuggestOutcomesAsync(doc.ContentType, doc.Data, candidates, questionNos, examples), Error: (AppException?)null); }
            catch (AppException ex) { return (Ok: false, Result: default((string Model, List<AiOutcomeSuggestion> Suggestions)), Error: ex); }
        }));
        var ok = runs.Where(r => r.Ok).Select(r => r.Result).ToList();
        if (ok.Count == 0) throw runs[0].Error!;

        // Tur başına soru → (birincil, ikincil) çiftleri; sistemde olmayan soru ve çıktı atılır, soru başına ilk öneri geçerli.
        List<AiOutcomeSuggestion> Valid(List<AiOutcomeSuggestion> raw) =>
            raw.Where(s => questionNos.Contains(s.QuestionNo) && known.Contains(s.Primary)).DistinctBy(s => s.QuestionNo).OrderBy(s => s.QuestionNo).ToList();
        HashSet<(int Q, int O)> Pairs(List<AiOutcomeSuggestion> v) =>
            v.SelectMany(s => s.Secondary != s.Primary && known.Contains(s.Secondary) ? new[] { (s.QuestionNo, s.Primary), (s.QuestionNo, s.Secondary) } : [(s.QuestionNo, s.Primary)]).ToHashSet();
        var first = Valid(ok[0].Suggestions);
        var firstPairs = Pairs(first);
        var secondPairs = ok.Count > 1 ? Pairs(Valid(ok[1].Suggestions)) : firstPairs;
        var agreed = firstPairs.Intersect(secondPairs).ToHashSet();
        var uncertain = firstPairs.Union(secondPairs).Except(agreed).ToHashSet();

        var warnings = new List<string>();
        // Word kağıdında gönderilemeyen görsel/grafik (yapay zekâ ancak "[görsel: okunamadı]" görür; hoca da bilsin).
        if (doc.ContentType == DocumentTypes[".docx"]) warnings.AddRange(PaperParts.DocxParts(doc.Data).Warnings);
        if (ok.Count == 1) warnings.Add("Doğrulama turu yapılamadı; öneriler tek değerlendirmeden geldi. Tüm işaretleri dikkatle kontrol edin.");
        var empty = questionNos.Where(no => !agreed.Any(p => p.Q == no) && !uncertain.Any(p => p.Q == no)).ToList();
        if (empty.Count > 0) warnings.Add($"Şu sorular için öğrenme çıktısı önerilemedi: {string.Join(", ", empty)}. Bunları elle işaretleyin.");
        if (uncertain.Count > 0)
            warnings.Add($"{uncertain.Count} öneride iki değerlendirme farklı sonuç verdi; turuncu çerçeveli kutular işaretlenmedi, kağıda bakıp karar verin.");

        // Önerilen Bologna çıktıları derse eklenir ki tabloda işaretlenebilsin.
        var byNo = existing.ToDictionary(o => o.OrderNo);
        foreach (var no in agreed.Concat(uncertain).Select(p => p.O).Distinct().Where(n => !byNo.ContainsKey(n)).Order())
            e.Course.Outcomes.Add(byNo[no] = new LearningOutcome { OrderNo = no, Description = candidates.First(c => c.OrderNo == no).Description });
        var model = string.Join(" / ", ok.Select(r => r.Model).Distinct());
        await Log(e, "Yapay zekâ ÖÇ önerisi", $"Kitapçık {booklet}", null,
            $"{model}: {questionNos.Count - empty.Count}/{questionNos.Count} soru, {uncertain.Count} belirsiz, {examples.Count} onaylı örnek · {ai.TakeUsage()}");
        await db.SaveChangesAsync();

        // İlk turun önerisini sakla (kitapçığın önceki önerisinin yerine).
        await db.AiQuestionSuggestions.Where(x => x.ExamId == e.Id && x.Booklet == booklet).ExecuteDeleteAsync();
        db.AiQuestionSuggestions.AddRange(first.Select(s => new AiQuestionSuggestion
        {
            ExamId = e.Id, Booklet = booklet, QuestionNo = s.QuestionNo, Summary = s.Summary.Trim() is { Length: > 500 } t ? t[..500] : s.Summary.Trim(),
            PrimaryOutcomeId = byNo[s.Primary].Id, SecondaryOutcomeId = s.Secondary != s.Primary && byNo.TryGetValue(s.Secondary, out var sec) ? sec.Id : null,
            Model = ok[0].Model,
        }));
        await db.SaveChangesAsync();

        List<QuestionOutcomeDto> Links(IEnumerable<(int Q, int O)> pairs) =>
            pairs.OrderBy(p => p.Q).ThenBy(p => p.O).Select(p => new QuestionOutcomeDto(booklet, p.Q, byNo[p.O].Id)).ToList();
        return new OutcomeSuggestionDto(model, booklet, Links(agreed), Links(uncertain),
            e.Course.Outcomes.OrderBy(o => o.OrderNo).Select(o => new OutcomeDto(o.Id, o.OrderNo, o.Description)).ToList(),
            first.Select(s => new QuestionNoteDto(s.QuestionNo, s.Summary.Trim(), s.Reason.Trim())).ToList(), warnings);
    }

    /// <summary>
    /// Az örnekli istem için onaylı örnekler: aynı ders kodunun (diğer yıllar dahil) tamamlanmış diğer sınavlarında yapay zekânın özetlediği
    /// sorular ve öğretim elemanının o sorulara kaydettiği ÖÇ'ler. ÖÇ'ler bu dersin ÖÇ'lerine açıklama metniyle eşlenir; eşlenemeyen atlanır.
    /// </summary>
    async Task<List<string>> ApprovedExamplesAsync(Exam e)
    {
        const int MaxExamples = 20;
        var current = e.Course.Outcomes.GroupBy(o => o.Description.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().OrderNo);
        var rows = await (
            from s in db.AiQuestionSuggestions
            join x in db.Exams on s.ExamId equals x.Id
            where x.Id != e.Id && x.IsCompleted && x.Course.Code == e.Course.Code && s.Summary != ""
            orderby s.CreatedAt descending
            select new
            {
                s.Summary,
                Approved = x.QuestionOutcomes.Where(q => q.Booklet == s.Booklet && q.QuestionNo == s.QuestionNo).Select(q => q.LearningOutcome.Description).ToList(),
            }).Take(MaxExamples * 3).ToListAsync();
        return rows
            .Select(r => (r.Summary, Nos: r.Approved.Select(d => current.GetValueOrDefault(d.Trim().ToLowerInvariant())).Where(n => n > 0).Distinct().Order().ToList()))
            .Where(r => r.Nos.Count > 0)
            .DistinctBy(r => r.Summary)
            .Take(MaxExamples)
            .Select(r => $"- \"{r.Summary}\" -> {string.Join(", ", r.Nos.Select(n => $"ÖÇ{n}"))}")
            .ToList();
    }

    /// <summary>
    /// Kitapçığın kendi kağıdı. Tek kitapçıklı sınavda eldeki kağıt kullanılır; çok kitapçıklıda başka kitapçığın kağıdı
    /// kullanılmaz, çünkü soru sırası farklıdır ve işaretler yanlış sorulara düşer.
    /// </summary>
    async Task<ExamDocument> QuestionPaperAsync(Exam e, string booklet)
    {
        var own = await db.ExamDocuments.FindAsync(e.Id, booklet);
        if (own is not null) return own;
        var any = await db.ExamDocuments.Where(d => d.ExamId == e.Id).OrderBy(d => d.Booklet).FirstOrDefaultAsync()
                  ?? throw AppException.BadRequest("Yapay zekâ için önce sınavın soru kağıdını yükleyin.");
        if (e.Booklets().Count > 1) throw AppException.BadRequest($"{booklet} kitapçığının soru kağıdı yüklenmemiş.");
        return any;
    }

    /// <summary>
    /// Yapay zekâ ile soru kağıdından cevap anahtarı okuma. Kaydetmez: okunanlar anahtar ekranına dolar, öğretim elemanı
    /// kontrol edip "Uygula" dediğinde kesinleşir. Okunamayan soru boş kalır ve notu döner; geçersiz cevap da okunamadı sayılır.
    /// </summary>
    public async Task<AnswerKeySuggestionDto> ReadAnswerKeyAsync(int id, string booklet, int questionCount)
    {
        var e = await LoadAsync(id, forEdit: true);
        booklet = booklet.Trim().ToUpperInvariant();
        if (questionCount is < 1 or > 200) throw AppException.BadRequest("Soru sayısı 1 ile 200 arasında olmalıdır.");
        var doc = await QuestionPaperAsync(e, booklet);

        var (model, raw) = await ai.ReadAnswerKeyAsync(doc.ContentType, doc.Data, booklet, questionCount);
        var byNo = raw.Where(a => a.QuestionNo >= 1 && a.QuestionNo <= questionCount).GroupBy(a => a.QuestionNo).ToDictionary(g => g.Key, g => g.First());
        var answers = new List<string>();
        var notes = new List<string>();
        for (var q = 1; q <= questionCount; q++)
        {
            var a = byNo.GetValueOrDefault(q);
            var letters = string.Concat((a?.Answer ?? "").ToUpperInvariant().Where(char.IsLetter).Distinct().Order());
            var valid = letters.Length > 0 && letters.All(c => c is >= 'A' and <= 'E');
            answers.Add(valid ? letters : "");
            if (!valid)
                notes.Add($"Soru {q}: " + (string.IsNullOrWhiteSpace(a?.Note) ? letters.Length > 0 ? $"geçersiz cevap ({letters})" : "anahtar bulunamadı" : a.Note.Trim()));
            else if (!string.IsNullOrWhiteSpace(a?.Note))
                notes.Add($"Soru {q}: {a.Note.Trim()}");
        }
        if (doc.ContentType == DocumentTypes[".docx"]) notes.InsertRange(0, PaperParts.DocxParts(doc.Data).Warnings);
        await Log(e, "Yapay zekâ cevap anahtarı okuma", $"Kitapçık {booklet}", null, $"{model}: {answers.Count(x => x.Length > 0)}/{questionCount} soru · {ai.TakeUsage()}");
        await db.SaveChangesAsync();
        return new AnswerKeySuggestionDto(model, booklet, answers, notes);
    }

    // ---------- Değerlendirme ve iyileştirme ----------

    /// <summary>
    /// Yapay zekâ iyileştirme önerileri. Gönderilen veri anonim istatistiktir (soru/ÖÇ başarı oranı, şık dağılımı); öğrenci adı ve numarası yok.
    /// Her önerinin dayanağı (soru, oran, ÖÇ) sistemce rapordan yazılır; dayanağı veride olmayan öneri atılır. Kaydetmez.
    /// </summary>
    public async Task<ImprovementsDto> SuggestImprovementsAsync(int id)
    {
        var e = await LoadAsync(id, forEdit: true);
        var g = await terms.GradingForAsync(e.Course);
        var r = ReportBuilder.Build(e, g.PassThreshold, g.OutcomeTarget);
        if (r.AttendedCount == 0) throw AppException.BadRequest("Öneri için önce sınav sonuçları girilmeli.");

        var (model, raw) = await ai.SuggestImprovementsAsync(StatisticsText(r));
        var list = raw.Select(s => (Basis: Basis(r, s), Text: s.Suggestion.Trim()))
            .Where(x => x.Basis.Length > 0 && x.Text.Length > 0)
            .Take(10)
            .Select(x => new ImprovementSuggestionDto(x.Basis, x.Text))
            .ToList();
        await Log(e, "Yapay zekâ iyileştirme önerisi", null, null, $"{model}: {list.Count} öneri · {ai.TakeUsage()}");
        await db.SaveChangesAsync();
        return new ImprovementsDto(model, list);
    }

    /// <summary>Sınavın kendisinin (ölçme aracı) yapay zekâ değerlendirmesi; girdi anonim istatistik ve hocanın notu. Kaydetmez.</summary>
    public async Task<ExamEvaluationDto> EvaluateExamAsync(int id, string? note)
    {
        var e = await LoadAsync(id, forEdit: true);
        var g = await terms.GradingForAsync(e.Course);
        var r = ReportBuilder.Build(e, g.PassThreshold, g.OutcomeTarget);
        if (r.AttendedCount == 0) throw AppException.BadRequest("Değerlendirme için önce sınav sonuçları girilmeli.");
        var text = (note ?? "").Trim();
        if (text.Length > 8000) text = text[..8000];
        var (model, evaluation) = await ai.EvaluateExamAsync(StatisticsText(r), text);
        if (evaluation.Length == 0) throw AppException.BadRequest("Yapay zekâ değerlendirme üretemedi; tekrar deneyin.");
        await Log(e, "Yapay zekâ sınav değerlendirmesi", null, null, $"{model} · {ai.TakeUsage()}");
        await db.SaveChangesAsync();
        return new ExamEvaluationDto(model, evaluation);
    }

    static string Pct(decimal d) => $"%{Fmt(d)}";

    /// <summary>En çok seçilen yanlış şık ve oranı (çoktan seçmeli).</summary>
    static (string Option, decimal Rate)? TopWrong(QuestionStatDto q)
    {
        var wrong = q.Options.Where(o => o.Key.Length == 1 && !q.CorrectAnswer.Contains(o.Key)).OrderByDescending(o => o.Value).FirstOrDefault();
        return wrong.Key is null || q.StudentCount == 0 ? null : (wrong.Key, Statistics.Percent(wrong.Value, q.StudentCount));
    }

    static string StatisticsText(ExamReportDto r)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Sınav: {r.CourseName} ({ExcelExport.ExamTypeName(r.Type)}), {r.Format switch { ExamFormat.MultipleChoice => "çoktan seçmeli", ExamFormat.Mixed => "karma (çoktan seçmeli + klasik)", _ => "klasik" }}; giren {r.AttendedCount} öğrenci; ortalama {Fmt(r.Stats.Mean)}/{Fmt(r.MaxScore)}; geçme oranı {Pct(r.PassRate)}.");
        sb.AppendLine("Sorular:");
        foreach (var q in r.Questions)
        {
            var outcomes = string.Join(", ", r.Outcomes.Where(o => o.QuestionNos.GetValueOrDefault(q.Booklet)?.Contains(q.No) == true).Select(o => $"ÖÇ{o.OrderNo}"));
            var options = q.Options.Count == 0 ? "" : $"; doğru {q.CorrectAnswer}; şıklar: {string.Join(", ", q.Options.OrderBy(o => o.Key).Select(o => $"{o.Key} {o.Value}"))}";
            var disc = q.Discrimination is { } d ? $"; ayırt edicilik {d:0.00}" : "";
            sb.AppendLine($"- Kitapçık {q.Booklet} Soru {q.No}: başarı {Pct(q.SuccessRate)}{disc}{options}; ÖÇ: {(outcomes.Length > 0 ? outcomes : "-")}");
        }
        foreach (var rel in r.Reliability.Where(x => x.Alpha is not null))
            sb.AppendLine($"Güvenirlik (Cronbach alfa) kitapçık {rel.Booklet}: {rel.Alpha:0.00}");
        sb.AppendLine("Öğrenme çıktıları:");
        foreach (var o in r.Outcomes.Where(o => o.SuccessRate is not null))
            sb.AppendLine($"- ÖÇ{o.OrderNo} ({o.Description}): başarı {Pct(o.SuccessRate!.Value)}; sorular: {string.Join("; ", o.QuestionNos.Select(b => $"{b.Key}: {string.Join(",", b.Value)}"))}");
        return sb.ToString();
    }

    static string Basis(ExamReportDto r, AiImprovement s)
    {
        var parts = new List<string>();
        var booklet = string.IsNullOrWhiteSpace(s.Booklet) ? r.Booklets.FirstOrDefault() : s.Booklet.Trim().ToUpperInvariant();
        if (r.Questions.FirstOrDefault(q => q.Booklet == booklet && q.No == s.QuestionNo) is { } q)
        {
            var wrong = TopWrong(q);
            parts.Add($"{(r.Booklets.Count > 1 ? $"Kitapçık {q.Booklet} " : "")}Soru {q.No}: başarı {Pct(q.SuccessRate)}"
                + (wrong is { } w ? $", en çok seçilen yanlış şık {w.Option} ({Pct(w.Rate)})" : ""));
        }
        if (r.Outcomes.FirstOrDefault(o => o.OrderNo == s.OutcomeNo) is { SuccessRate: { } rate } o)
            parts.Add($"ÖÇ{o.OrderNo}: başarı {Pct(rate)}");
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// Aynı ders kodunun bu sınavdan önce açılmış, değerlendirme notu yazılmış sınavları (önceki sınav ve önceki yıllar; yeniden eskiye).
    /// Önceki yılın dersi başka öğretim elemanındaysa onun ders kaydı okunamaz; bu yüzden erişim bu sınava bakabilmekle sınırlıdır
    /// ve yalnız değerlendirme metni paylaşılır, öğrenci verisi değil.
    /// </summary>
    public async Task<List<PreviousEvaluationDto>> PreviousEvaluationsAsync(int id)
    {
        var e = await LoadAsync(id, forEdit: false);
        var rows = await db.Exams
            .Where(x => x.Id != e.Id && x.ImprovementNote != null && x.CreatedAt < e.CreatedAt && x.Course.Code == e.Course.Code
                        && x.Course.DepartmentId == e.Course.DepartmentId && x.Course.Active)
            .Include(x => x.Course).ThenInclude(c => c.Instructor)
            .Include(x => x.Components).Include(x => x.Questions)
            .Include(x => x.Students).ThenInclude(s => s.ComponentScores)
            .AsSplitQuery()
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync();
        var result = new List<PreviousEvaluationDto>();
        foreach (var x in rows)
        {
            // Önlemin etkisini görmek için o sınavın sonucu: kendi dönemindeki geçme eşiğiyle.
            var s = ReportBuilder.Summary(x, (await terms.GradingForAsync(x.Course)).PassThreshold);
            result.Add(new PreviousEvaluationDto(x.Id, x.Course.AcademicYear, x.Course.Instructor?.FullName ?? "—", x.Type, x.CreatedAt, x.ImprovementNote!,
                s.Mean is { } m && x.MaxScore > 0 ? Statistics.R(m / x.MaxScore * 100) : null, s.PassRate));
        }
        return result;
    }

    /// <summary>Öğretim elemanının değerlendirme notu (yapay zekâ önerilerinden kabul ettikleri ve/veya kendi yazdığı).</summary>
    public async Task<ExamDetailDto> SaveImprovementNoteAsync(int id, SaveImprovementNoteRequest req)
    {
        var e = await LoadAsync(id, forEdit: true);
        var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
        if (note?.Length > 8000) throw AppException.BadRequest("Değerlendirme notu en çok 8000 karakter olabilir.");
        if (note != e.ImprovementNote)
        {
            await Log(e, "Değerlendirme notu", null, e.ImprovementNote, note);
            e.ImprovementNote = note;
            await db.SaveChangesAsync();
        }
        return await ToDtoAsync(e);
    }

    // ---------- Rapor ----------

    public async Task<ExamReportDto> ReportAsync(int id)
    {
        var e = await LoadAsync(id, forEdit: false);
        var g = await terms.GradingForAsync(e.Course);
        var c = await db.Courses.Include(x => x.Instructor).Include(x => x.CoInstructor).Include(x => x.Department).ThenInclude(d => d.Faculty).FirstAsync(x => x.Id == e.CourseId);
        var report = ReportBuilder.Build(e, g.PassThreshold, g.OutcomeTarget) with
        {
            Header = new ReportHeaderDto(c.AcademicYear, AccessService.SeasonName(c.Season), c.Department.Faculty.Name, c.Department.Name, CourseService.Teachers(c), ReportDoc.Now()),
        };
        // Dekan / bölüm başkanı: öğrenci kimliği ve puanı yok; yalnız toplu istatistik, soru ve ÖÇ analizi.
        return AccessService.Supervises(await access.MeAsync()) ? ReportBuilder.Aggregate(report) : report;
    }
}
