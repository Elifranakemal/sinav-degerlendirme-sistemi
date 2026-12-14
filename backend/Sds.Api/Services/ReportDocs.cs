using Sds.Api.Domain;
using Sds.Api.Dtos;
using static Sds.Api.Services.ReportDoc;

namespace Sds.Api.Services;

/// <summary>Rapor türlerinin içeriği (<see cref="ReportDoc"/> üretir). Değerler ekrandaki DTO'lardan gelir; ayrı hesap yok.</summary>
public static class ReportDocs
{
    static string[] H(params string[] h) => h;
    static string[] R(params string[] r) => r;
    static string Pct(decimal? d) => d is null ? "Ölçülmedi" : $"%{F(d)}";
    static string Mask(string n) => ReportBuilder.MaskName(n);

    /// <summary>Başarı dağılımı: aralık başına öğrenci sayısı.</summary>
    internal static ReportChart? DistributionChart(IReadOnlyCollection<HistogramBin> d) => d.Count == 0 ? null :
        new([.. d.Select(b => b.Label)], [.. d.Select(b => (decimal?)b.Count)], Math.Max(1, d.Max(b => b.Count)));

    /// <summary>Soru başarısı (%): ilk kitapçığın soruları (diğer kitapçıklar aynı soruların sırası değişmiş hâlidir).</summary>
    internal static ReportChart? QuestionChart(ExamReportDto r)
    {
        var qs = r.Questions.Where(q => q.Booklet == r.Questions.FirstOrDefault()?.Booklet).ToList();
        return qs.Count == 0 ? null : new([.. qs.Select(q => $"S{q.No}")], [.. qs.Select(q => (decimal?)q.SuccessRate)]);
    }

    /// <summary>ÖÇ başına hedefi sağlayan öğrenci oranı; hedefin altı kırmızı.</summary>
    internal static ReportChart? OutcomeChart(IEnumerable<(int No, decimal? Rate)> o, int target, string prefix = "ÖÇ")
    {
        var l = o.ToList();
        return l.Count == 0 ? null : new([.. l.Select(x => $"{prefix}{x.No}")], [.. l.Select(x => x.Rate)], 100, target);
    }

    static ReportChart? ExamOutcomeChart(ExamReportDto r) => OutcomeChart(r.Outcomes.Select(o => (o.OrderNo, o.AchievedRate)), r.OutcomeTarget);

    static List<string[]> ExamInfo(ExamReportDto r) =>
        ReportInfo(r.Header?.AcademicYear, r.Header?.Season, r.Header?.Faculty, r.Header?.Department, $"{r.CourseCode} - {r.CourseName}",
            r.Header?.Instructor, ExcelExport.ExamTypeName(r.Type));

    /// <summary>Sınav raporu (ekrandaki rapor): özet, dağılım, sorular, çıktılar, öğrenciler.</summary>
    public static ReportDoc Exam(ExamReportDto r)
    {
        var s = new List<ReportSection>
        {
            new("Sınıf geneli", [], [R("Kayıtlı / giren", $"{r.EnrolledCount} / {r.AttendedCount}"), R("Ortalama", F(r.Stats.Mean)), R("Medyan", F(r.Stats.Median)),
                R("Standart sapma", F(r.Stats.StdDev)), R("En düşük / en yüksek", $"{F(r.Stats.Min)} / {F(r.Stats.Max)}"),
                R($"Geçme oranı (eşik {r.PassThreshold})", $"%{F(r.PassRate)}")]),
            new("Başarı dağılımı", H("Aralık", "Öğrenci"), r.Distribution.Select(b => R(b.Label, b.Count.ToString())).ToList(), Chart: DistributionChart(r.Distribution)),
            new("Sorular", H("Kitapçık", "Soru", "Puan", "Doğru", "Başarı %", "Ayırt edicilik", "Üst-alt %27"),
                r.Questions.Select(q => R(q.Booklet, q.No.ToString(), F(q.Points), q.CorrectAnswer, F(q.SuccessRate), F(q.Discrimination), F(q.UpperLowerIndex))).ToList(),
                Chart: QuestionChart(r)),
            new("Öğrenme çıktıları", H("ÖÇ", "Tanım", "Başarı", "Sağlayan öğrenci %", "Hedef"),
                r.Outcomes.Select(o => R($"ÖÇ{o.OrderNo}", o.Description, Pct(o.SuccessRate), Pct(o.AchievedRate),
                    o.TargetMet switch { true => "Sağlandı", false => "Sağlanmadı", null => "Ölçülmedi" })).ToList(),
                $"Grafik: hedefi sağlayan öğrenci oranı (hedef %{r.OutcomeTarget}).", ExamOutcomeChart(r)),
        };
        if (r.Students.Count > 0)
            s.Add(new("Öğrenciler", H("Numara", "Ad soyad", "Kitapçık", "Puan"), r.Students.Select(x => R(x.StudentNo, x.FullName, x.Booklet, F(x.Score))).ToList()));
        if (r.Exemplars is { Count: > 0 })
            s.Add(new("Örnek kâğıtlar", H("Düzey", "Numara", "Ad soyad", "Puan"), r.Exemplars.Select(x => R(x.Level, x.StudentNo, x.FullName, F(x.Score))).ToList()));
        return new($"Sınav Raporu — {r.CourseCode} {r.CourseName}", ExamInfo(r), s);
    }

    /// <summary>
    /// Öğrenci Performans İncelemesi'nde ekranda süzülmüş liste: ids sırasıyla (ekrandaki sıra), giren/kalan/girmeyen öğrenciler,
    /// puan, başarı yüzdesi ve öğrenme çıktısı başarıları. Süzgeç açıklaması bilgi tablosuna yazılır.
    /// </summary>
    public static ReportDoc StudentList(ExamReportDto r, IReadOnlyList<int> ids, IReadOnlyList<string> filters, bool anonymous = false)
    {
        var byId = r.Students.ToDictionary(x => x.StudentId);
        var absent = (r.Absent ?? []).ToDictionary(x => x.StudentId);
        var head = H(["Numara", "Ad soyad", "Durum", "Kitapçık", $"Puan (/{F(r.MaxScore)})", "Başarı %", .. r.Outcomes.Select(o => $"ÖÇ{o.OrderNo} %")]);
        var rows = new List<string[]>();
        foreach (var id in ids.Distinct())
        {
            if (byId.TryGetValue(id, out var st))
                rows.Add(R([st.StudentNo, anonymous ? Mask(st.FullName) : st.FullName, st.MarkedFailed ? "Kaldı" : "Girdi", st.Booklet, F(st.Score),
                    F(r.MaxScore > 0 ? st.Score / r.MaxScore * 100 : 0), .. r.Outcomes.Select(o => st.OutcomeRates.TryGetValue(o.Id, out var v) ? F(v) : "")]));
            else if (absent.TryGetValue(id, out var ab))
                rows.Add(R([ab.StudentNo, anonymous ? Mask(ab.FullName) : ab.FullName, "Girmedi", "", "", "", .. r.Outcomes.Select(_ => "")]));
        }
        var info = ExamInfo(r);
        info.Add(R("Süzgeç", filters.Count > 0 ? string.Join(" | ", filters) : "Yok"));
        info.Add(R("Listelenen", $"{rows.Count} / {r.EnrolledCount} öğrenci"));
        var sections = new List<ReportSection>();
        if (DistributionChart(r.Distribution) is { } dist) sections.Add(new("Başarı dağılımı (sınıf geneli)", [], [], Chart: dist));
        if (ExamOutcomeChart(r) is { } oc) sections.Add(new("Öğrenme çıktıları — hedefi sağlayan öğrenci %", [], [], Chart: oc));
        sections.Add(new("Öğrenciler", head, rows));
        return new($"Öğrenci Listesi — {r.CourseCode} {r.CourseName}", info, sections);
    }

    /// <summary>Öğrenci performansı: tek öğrencinin puanı, cevapları ve çıktı başarısı; sınıf ortalamasıyla yan yana.</summary>
    public static ReportDoc Student(ExamReportDto r, StudentReportDto st, bool anonymous)
    {
        var name = anonymous ? Mask(st.FullName) : st.FullName;
        var outcomes = r.Outcomes.Select(o => R($"ÖÇ{o.OrderNo}", o.Description,
            st.OutcomeRates.TryGetValue(o.Id, out var v) ? $"%{F(v)}" : "Ölçülmedi", Pct(o.SuccessRate))).ToList();
        return new($"Öğrenci Performans Raporu — {st.StudentNo} {name}".Trim(), ExamInfo(r),
        [
            new("Sonuç", [], [R("Numara", st.StudentNo), R("Ad soyad", name), R("Kitapçık", st.Booklet),
                R("Puan", $"{F(st.Score)} / {F(r.MaxScore)}"), R("Sınıf ortalaması", F(r.Stats.Mean)), R("Durum", st.MarkedFailed ? "Kaldı (işaretli)" : st.Score / Math.Max(1, r.MaxScore) * 100 >= r.PassThreshold ? "Geçti" : "Kaldı")]),
            new("Cevaplar", H("Soru", "Cevap", "Doğru cevap", "Doğru mu", "Puan"),
                st.Answers.Select(a => R(a.No.ToString(), a.Open ? "(açık uçlu)" : a.Answer, r.Questions.FirstOrDefault(q => q.Booklet == st.Booklet && q.No == a.No)?.CorrectAnswer ?? "",
                    a.Correct ? "Evet" : "Hayır", F(a.Score))).ToList()),
            new("Öğrenme çıktısı başarısı", H("ÖÇ", "Tanım", "Öğrenci", "Sınıf"), outcomes, "Grafik: öğrencinin çıktı başına başarısı (%).",
                r.Outcomes.Count == 0 ? null : new([.. r.Outcomes.Select(o => $"ÖÇ{o.OrderNo}")], [.. r.Outcomes.Select(o => st.OutcomeRates.TryGetValue(o.Id, out var v) ? v : (decimal?)null)])),
        ]);
    }

    /// <summary>Dönem değerlendirme: vize/final/bütünleme birleşik sonuç, harf dağılımı ve dönem ÖÇ başarısı.</summary>
    public static ReportDoc Term(TermEvaluationDto t, List<string[]> info, bool anonymous) => new($"Dönem Değerlendirme Raporu — {t.CourseCode} {t.CourseName}", info,
    [
        new("Özet", [], [R("Ağırlıklar", $"Vize %{t.MidtermWeight}, final %{t.FinalWeight}"), R("Öğrenci", t.Stats.Count.ToString()), R("Ortalama", F(t.Stats.Mean)),
            R("Medyan", F(t.Stats.Median)), R("Standart sapma", F(t.Stats.StdDev)), R("Geçme eşiği", t.PassThreshold.ToString()), R("ÖÇ hedefi", $"%{t.OutcomeTarget}")]),
        new("Harf notu dağılımı", H("Harf", "Öğrenci"), t.LetterDistribution.Select(x => R(x.Key, x.Value.ToString())).ToList(),
            Chart: t.LetterDistribution.Count == 0 ? null : new([.. t.LetterDistribution.Keys], [.. t.LetterDistribution.Values.Select(v => (decimal?)v)], Math.Max(1, t.LetterDistribution.Values.Max()))),
        new("Öğrenme çıktıları (dönem)", H("ÖÇ", "Tanım", "Vize", "Final", "Bütünleme", "Dönem", "Sağlayan %", "Hedef"),
            t.Outcomes.Select(o => R($"ÖÇ{o.OrderNo}", o.Description, Pct(o.Midterm), Pct(o.Final), Pct(o.Makeup), Pct(o.Term), Pct(o.AchievedRate),
                o.TargetMet switch { true => "Sağlandı", false => "Sağlanmadı", null => "Ölçülmedi" })).ToList(),
            $"Grafik: dönem sonunda hedefi sağlayan öğrenci oranı (hedef %{t.OutcomeTarget}).", OutcomeChart(t.Outcomes.Select(o => (o.OrderNo, o.AchievedRate)), t.OutcomeTarget)),
        new("Öğrenciler", H("Numara", "Ad soyad", "Vize", "Final", "Bütünleme", "Ortalama", "Harf", "Durum"),
            t.Rows.Select(x => R(x.StudentNo, anonymous ? Mask(x.FullName) : x.FullName, F(x.Midterm), F(x.Final), F(x.Makeup), F(x.Average), x.Letter,
                x.Passed ? (x.Conditional ? "Şartlı geçti" : "Geçti") : "Kaldı")).ToList()),
    ]);

    /// <summary>Ders öğrenme çıktısı raporu: çıktı başına sınav ve dönem başarısı, hedef durumu. Öğrenci kimliği içermez.</summary>
    public static ReportDoc CourseOutcomes(TermEvaluationDto t, List<string[]> info, OutcomeComparisonDto? cmp = null) => new($"Ders Öğrenme Çıktısı Raporu — {t.CourseCode} {t.CourseName}", info,
    [
        .. cmp is { Years.Count: >= 2 } ? (ReportSection[])
        [
            new("Yıllar arası karşılaştırma (sağlayan öğrenci %)", H(["ÖÇ", .. cmp.Years]),
                cmp.Outcomes.Select(o => R([o.Description, .. cmp.Years.Select(y => o.Years.FirstOrDefault(x => x.AcademicYear == y) is { } v ? Pct(v.Rate) : "—")])).ToList(),
                cmp.Changes.Count == 0 ? null : "Tanım değişiklikleri: " + string.Join("; ", cmp.Changes)),
        ] : [],
        new("Öğrenme çıktıları", H("ÖÇ", "Tanım", "Vize", "Final", "Bütünleme", "Dönem", "Ölçülen öğrenci", "Sağlayan", "Sağlayan %", "Hedef"),
            t.Outcomes.Select(o => R($"ÖÇ{o.OrderNo}", o.Description, Pct(o.Midterm), Pct(o.Final), Pct(o.Makeup), Pct(o.Term), o.MeasuredCount.ToString(),
                o.AchievedCount.ToString(), Pct(o.AchievedRate), o.TargetMet switch { true => "Sağlandı", false => "Sağlanmadı", null => "Ölçülmedi / yetersiz veri" })).ToList(),
            $"Hedef: sağlayan öğrenci oranı %{t.OutcomeTarget}; geçme eşiği {t.PassThreshold}. Ölçülmeyen çıktılar \"Ölçülmedi\" olarak gösterilir.",
            OutcomeChart(t.Outcomes.Select(o => (o.OrderNo, o.AchievedRate)), t.OutcomeTarget)),
    ]);

    /// <summary>İyileştirme raporu: değerlendirme notu, kararlaştırılan önlemler (önce/sonra başarı) ve önceki yılların notları.</summary>
    public static ReportDoc Improvement(ExamReportDto r, string? note, List<MeasureDto> measures, List<PreviousEvaluationDto> previous)
    {
        var s = new List<ReportSection>
        {
            new("Sınav özeti", [], [R("Giren öğrenci", r.AttendedCount.ToString()), R("Ortalama", F(r.Stats.Mean)), R("Geçme oranı", $"%{F(r.PassRate)}")]),
            new("Değerlendirme notu", [], [R("Not", string.IsNullOrWhiteSpace(note) ? "Girilmedi" : note)]),
            new("Kararlaştırılan önlemler", H("Önlem", "Hedef ÖÇ", "Durum", "Önce", "Sonra", "Sonraki yıl"),
                measures.Select(m => R(m.Text, m.OutcomeNo is { } n ? $"ÖÇ{n}" : "-", m.Status == MeasureStatus.Applied ? "Uygulandı" : "Planlandı",
                    m.Before is null ? "-" : $"%{F(m.Before)}", m.After is null ? "-" : $"%{F(m.After)}", m.AfterYear ?? "-")).ToList(),
                "Etki: hedef çıktının önlemin alındığı yıl ile sonraki ilk ölçülen yıl arasındaki başarı farkıdır."),
        };
        if (previous.Count > 0)
            s.Add(new("Önceki değerlendirmeler", H("Yıl", "Öğretim elemanı", "Sınav", "Ortalama %", "Geçme %", "Not"),
                previous.Select(p => R(p.AcademicYear, p.InstructorName, ExcelExport.ExamTypeName(p.Type), F(p.MeanPercent), F(p.PassRate), p.Note)).ToList()));
        return new($"İyileştirme Raporu — {r.CourseCode} {r.CourseName}", ExamInfo(r), s);
    }

    /// <summary>Bölüm ya da fakülte raporu (kapsama göre): bölüm özeti ve ders listesi; öğrenci kimliği içermez.</summary>
    public static ReportDoc Overview(OverviewDto o)
    {
        var faculty = o.Departments.Count > 1;
        var info = ReportInfo(year: o.AcademicYear, faculty: faculty ? o.Scope : null, department: faculty ? null : o.Scope);
        return new(faculty ? "Fakülte Raporu" : "Bölüm Raporu", info,
        [
            new("Bölümler", H("Bölüm", "Ders", "Öğretim elemanı", "Öğrenci", "Ortalama", "Geçme %"),
                o.Departments.Select(d => R(d.Name, d.CourseCount.ToString(), d.InstructorCount.ToString(), d.StudentCount.ToString(), F(d.MeanScore), F(d.PassRate))).ToList(),
                "Grafik: bölüm başına geçme oranı (%).", o.Departments.Count == 0 ? null : new([.. o.Departments.Select(d => d.Name)], [.. o.Departments.Select(d => d.PassRate)])),
            new("Dersler", H("Kod", "Ders", "Bölüm", "Öğretim elemanı", "Öğrenci", "Sınav", "Ortalama %", "Geçme %"),
                o.Courses.SelectMany(c => c.Exams.Count == 0
                    ? [R(c.Code, c.Name, c.DepartmentName, c.InstructorName, c.StudentCount.ToString(), "-", "-", "-")]
                    : c.Exams.Select(e => R(c.Code, c.Name, c.DepartmentName, c.InstructorName, c.StudentCount.ToString(), ExcelExport.ExamTypeName(e.Type), F(e.Mean), F(e.PassRate)))).ToList()),
        ]);
    }

    /// <summary>MÜDEK program çıktısı raporu.</summary>
    public static ReportDoc Mudek(MudekReportDto m) => new("MÜDEK Program Çıktısı Raporu", ReportInfo(year: m.AcademicYear, department: m.Department),
    [
        new("Özet", [], [R("Hedef", $"%{m.Target}"), R("Ders sayısı", m.CourseCount.ToString()), R("Değerlendirilen ders", m.EvaluatedCourseCount.ToString())]),
        new("Program çıktıları", H("PÇ", "Tanım", "Başarı", "Ölçülen katkı", "Hedef"),
            m.ProgramOutcomes.Select(p => R($"PÇ{p.No}", p.Description, Pct(p.Rate), p.MeasuredCount.ToString(),
                p.TargetMet switch { true => "Sağlandı", false => "Sağlanmadı", null => "Ölçülmedi" })).ToList(),
            $"Grafik: program çıktısı başarısı (hedef %{m.Target}).", OutcomeChart(m.ProgramOutcomes.Select(p => (p.No, p.Rate)), m.Target, "PÇ")),
        new("Katkı veren dersler", H("PÇ", "Ders", "ÖÇ", "Başarı"),
            m.ProgramOutcomes.SelectMany(p => p.Contributions.Select(c => R($"PÇ{p.No}", $"{c.CourseCode} {c.CourseName}", $"ÖÇ{c.OutcomeNo}", Pct(c.AchievedRate)))).ToList()),
    ]);
}
