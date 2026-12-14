using Sds.Api.Domain;
using Sds.Api.Dtos;

namespace Sds.Api.Services;

/// <summary>
/// Sınav analiz raporunu üretir. Exam; Course.Outcomes, Questions, AnswerKeys, Students.QuestionScores ve
/// QuestionOutcomes yüklenmiş olarak verilmelidir. Kitapçıkların soruları farklı olabileceğinden soru istatistikleri
/// kitapçık bazında, öğrenme çıktısı başarısı ise her öğrencinin kendi kitapçığındaki eşleşmeye göre hesaplanır.
/// </summary>
public static class ReportBuilder
{
    public static ExamReportDto Build(Exam exam, int passThreshold, int outcomeTarget = 70)
    {
        var booklets = exam.Booklets();
        var attended = exam.Students.Where(s => s.Attended).OrderBy(s => s.StudentNo).ToList();
        var scores = attended.Select(s => s.FinalScore).ToList();

        static decimal QScore(ExamStudent s, int no) => s.QuestionScores.FirstOrDefault(x => x.QuestionNo == no)?.Score ?? 0;

        var questionStats = new List<QuestionStatDto>();
        var reliability = new List<ReliabilityDto>();
        foreach (var booklet in booklets)
        {
            var group = attended.Where(s => exam.BookletOf(s) == booklet).ToList();
            var key = Scoring.ParseKey(exam.AnswerKeys.FirstOrDefault(k => k.Booklet == booklet)?.Answers ?? "");
            // Madde analizi (KTK): öğrenci × soru puan matrisi; kitapçıkların soruları farklı olduğundan kitapçık başına.
            var items = exam.QuestionsOf(booklet).ToList();
            var enough = group.Count >= Statistics.MinItemAnalysisCount;
            var matrix = group.Select(s => items.Select(q => (double)QScore(s, q.No)).ToArray()).ToList();
            var totals = matrix.Select(r => r.Sum()).ToList();
            static decimal? Round(double? d) => d is { } v ? Statistics.R((decimal)v) : null;
            reliability.Add(new ReliabilityDto(booklet, group.Count, enough ? Round(Statistics.CronbachAlpha(matrix)) : null));
            foreach (var (q, j) in items.Select((q, j) => (q, j)))
            {
                // Düzeltilmiş madde-toplam korelasyonu: soru puanı ile o soru hariç toplam puan.
                var discrimination = enough
                    ? Round(Statistics.Correlation(matrix.Select(r => r[j]).ToList(), matrix.Select((r, i) => totals[i] - r[j]).ToList()))
                    : null;
                var total = group.Sum(s => QScore(s, q.No));
                // Üst/alt %27 grupları toplam puana göre (yeterli öğrenci varsa); klasik D indeksi ve şık dağılımı bunlardan.
                var n27 = Math.Max(1, (int)Math.Round(group.Count * 0.27));
                var ranked = enough ? group.Select((s, i) => (s, t: totals[i])).OrderByDescending(x => x.t).Select(x => x.s).ToList() : [];
                var upper = ranked.Take(n27).ToList();
                var lower = ranked.TakeLast(n27).ToList();
                decimal? ulIndex = enough && q.Points > 0
                    ? Statistics.R((upper.Sum(s => QScore(s, q.No)) - lower.Sum(s => QScore(s, q.No))) / (q.Points * n27))
                    : null;
                var open = exam.IsOpen(booklet, q.No); // şık dağılımı yalnız optikle okunan sorularda
                Dictionary<string, int> Dist(IEnumerable<ExamStudent> xs)
                {
                    var d = new Dictionary<string, int>();
                    foreach (var s in xs)
                    {
                        var a = Scoring.AnswerAt(s.RawAnswers, exam.OpticIndex(q.No));
                        var label = Scoring.Options.Contains(a) ? a.ToString() : a == '*' ? "Çift" : a == ' ' ? "Boş" : "Geçersiz";
                        d[label] = d.GetValueOrDefault(label) + 1;
                    }
                    return d;
                }
                var options = open ? new Dictionary<string, int>() : Dist(group);
                questionStats.Add(new QuestionStatDto(
                    booklet, q.No, q.Points, group.Count,
                    SuccessRate: Statistics.Percent(total, q.Points * group.Count),
                    AverageScore: group.Count == 0 ? 0 : Statistics.R(total / group.Count),
                    CorrectAnswer: !open && exam.OpticIndex(q.No) < key.Length ? key[exam.OpticIndex(q.No)] : "",
                    Options: options,
                    Discrimination: discrimination,
                    UpperLowerIndex: ulIndex,
                    UpperOptions: enough && !open ? Dist(upper) : null,
                    LowerOptions: enough && !open ? Dist(lower) : null));
            }
        }

        // Çıktı -> kitapçık -> soru numaraları.
        var mapping = exam.QuestionOutcomes
            .GroupBy(x => x.LearningOutcomeId)
            .ToDictionary(g => g.Key, g => g.GroupBy(x => x.Booklet).ToDictionary(b => b.Key, b => b.Select(x => x.QuestionNo).Distinct().OrderBy(n => n).ToList()));
        var points = exam.Questions.ToDictionary(q => (q.Booklet, q.No), q => q.Points);

        List<int> NosFor(int outcomeId, ExamStudent s) =>
            mapping.GetValueOrDefault(outcomeId)?.GetValueOrDefault(exam.BookletOf(s)) ?? new List<int>();
        (decimal Earned, decimal Max) OutcomeTotals(int outcomeId, ExamStudent s)
        {
            var nos = NosFor(outcomeId, s);
            var booklet = exam.BookletOf(s);
            return (nos.Sum(n => QScore(s, n)), nos.Sum(n => points.GetValueOrDefault((booklet, n))));
        }

        var outcomeStats = exam.Course.Outcomes.OrderBy(o => o.OrderNo).Select(o =>
        {
            var totals = attended.Select(s => OutcomeTotals(o.Id, s)).ToList();
            var achieved = totals.Count(t => t.Max > 0 && Statistics.Percent(t.Earned, t.Max) >= passThreshold);
            var measured = totals.Count(t => t.Max > 0);
            var max = totals.Sum(t => t.Max);
            decimal? achievedRate = measured > 0 ? Statistics.Percent(achieved, measured) : null;
            // Soru eşiği yöntemi: ÖÇ'nün her sorusunda (kitapçığındaki öğrenciler arasında) puanın eşik yüzdesini alanların oranı, sonra ortalama.
            var questionRates = (mapping.GetValueOrDefault(o.Id) ?? new Dictionary<string, List<int>>())
                .SelectMany(b => b.Value.Select(no => (Booklet: b.Key, No: no)))
                .Select(x => (x, Points: points.GetValueOrDefault((x.Booklet, x.No)), Group: attended.Where(s => exam.BookletOf(s) == x.Booklet).ToList()))
                .Where(x => x.Points > 0 && x.Group.Count > 0)
                .Select(x => Statistics.Percent(x.Group.Count(s => QScore(s, x.x.No) / x.Points * 100 >= passThreshold), x.Group.Count))
                .ToList();
            return new OutcomeStatDto(o.Id, o.OrderNo, o.Description,
                mapping.GetValueOrDefault(o.Id) ?? new Dictionary<string, List<int>>(),
                max > 0 ? Statistics.Percent(totals.Sum(t => t.Earned), max) : null, achieved,
                measured, achievedRate, achievedRate is { } ar ? ar >= outcomeTarget : null,
                questionRates.Count > 0 ? Statistics.R(questionRates.Average()) : null);
        }).ToList();

        var students = attended.Select(s =>
        {
            var booklet = exam.BookletOf(s);
            var answers = exam.QuestionsOf(booklet).Select(q =>
            {
                var score = QScore(s, q.No);
                var open = exam.IsOpen(booklet, q.No);
                var answer = open ? "" : Scoring.AnswerAt(s.RawAnswers, exam.OpticIndex(q.No)).ToString().Trim();
                var correct = q.Points > 0 && (open ? score >= q.Points / 2 : score > 0);
                return new StudentAnswerDto(q.No, answer, correct, score, open);
            }).ToList();
            var rates = exam.Course.Outcomes
                .Select(o => (o.Id, T: OutcomeTotals(o.Id, s)))
                .Where(x => x.T.Max > 0)
                .ToDictionary(x => x.Id, x => Statistics.Percent(x.T.Earned, x.T.Max));
            return new StudentReportDto(s.StudentNo, s.FullName, booklet, s.FinalScore, answers, rates, s.Id, s.MarkedFailed, s.OpticLine is not null, s.OpticExtra);
        }).ToList();

        var hist = Statistics.Histogram(scores, exam.MaxScore);
        var bins = hist.Select((c, i) => new HistogramBin($"{i * 10}-{(i + 1) * 10}", c)).ToList();
        var passed = scores.Count(x => exam.MaxScore > 0 && x / exam.MaxScore * 100 >= passThreshold);

        return new ExamReportDto(
            exam.Id, exam.CourseId, exam.Course.Code, exam.Course.Name, exam.Type, exam.Format, booklets, exam.MaxScore,
            EnrolledCount: exam.Students.Count(s => s.InClassList),
            AttendedCount: attended.Count,
            PassRate: Statistics.Percent(passed, attended.Count),
            Stats: Statistics.Summarize(scores),
            Distribution: bins, Questions: questionStats, Outcomes: outcomeStats, Students: students, Reliability: reliability,
            PassThreshold: passThreshold, OutcomeTarget: outcomeTarget,
            Absent: exam.Students.Where(s => !s.Attended).OrderBy(s => s.StudentNo)
                .Select(s => new AbsentStudentDto(s.Id, s.StudentNo, s.FullName, s.AbsenceReason)).ToList(),
            Exemplars: Exemplars(students), ExtraLabel: ExtraInfo(exam)?.Label, ExtraIsIdentity: ExtraInfo(exam)?.Identity ?? true);
    }

    /// <summary>Sınavın okunduğu şablonda "ek alan" tanımlıysa adı (yoksa null).</summary>
    static (string Label, bool Identity)? ExtraInfo(Exam e)
    {
        if (e.OpticTemplateJson is null) return null;
        try
        {
            var t = System.Text.Json.JsonSerializer.Deserialize<List<OpticFormSettings>>(e.OpticTemplateJson)?.FirstOrDefault(x => x.ExtraStart >= 0);
            if (t is null) return null;
            var kind = OpticExtraKinds.Find(t.ExtraKind);
            // Türü seçilmeyen (serbest) alan kimlik sayılır: gizli raporda maskelenir.
            return (string.IsNullOrWhiteSpace(t.ExtraLabel) ? kind?.Label ?? "Ek alan" : t.ExtraLabel, kind?.Identity ?? true);
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>En yüksek, medyana en yakın ve en düşük puanlı öğrenci ("kaldı" işaretliler hariç); en az 3 öğrenci gerekir.</summary>
    static List<ExemplarDto> Exemplars(List<StudentReportDto> students)
    {
        var ranked = students.Where(s => !s.MarkedFailed).OrderBy(s => s.Score).ThenBy(s => s.StudentNo).ToList();
        if (ranked.Count < 3) return [];
        ExemplarDto Pick(string level, StudentReportDto s) => new(level, s.StudentId, s.StudentNo, s.FullName, s.Score);
        return [Pick("Yüksek", ranked[^1]), Pick("Orta", ranked[ranked.Count / 2]), Pick("Düşük", ranked[0])];
    }

    internal static string MaskName(string n) => string.Join(' ', n.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => p[0] + "."));

    /// <summary>
    /// Toplu paylaşım için kimlik bilgisini gizler: öğrenci numarası kimlik sayılmaz ve kalır; optikle gelen ad soyad yalnız baş harflere,
    /// optikteki "ek alan" kimlik bilgisiyse (kimlik no ya da türü seçilmemiş serbest alan) "•••"e indirilir; salon, sıra no, grup, ders kodu kalır.
    /// </summary>
    public static ExamReportDto Anonymize(ExamReportDto r) => r with
    {
        Students = r.Students.Select(s => s with { FullName = MaskName(s.FullName), Extra = string.IsNullOrEmpty(s.Extra) || !r.ExtraIsIdentity ? s.Extra : "•••" }).ToList(),
        Absent = r.Absent?.Select(a => a with { FullName = MaskName(a.FullName) }).ToList(),
        Exemplars = r.Exemplars?.Select(x => x with { FullName = MaskName(x.FullName) }).ToList(),
    };

    /// <summary>Öğrenci düzeyindeki satırları çıkarır (dekan / bölüm başkanı görünümü); sayılar ve dağılım aynen kalır.</summary>
    public static ExamReportDto Aggregate(ExamReportDto r) => r with { Students = [], Absent = [], Exemplars = null };

    /// <summary>Ders kartları ve dekan/bölüm başkanı görünümü için sınavın kısa özeti.</summary>
    public static ExamSummaryDto Summary(Exam e, int passThreshold)
    {
        var attended = e.Students.Where(s => s.Attended).Select(s => s.FinalScore).ToList();
        decimal? mean = e.IsCompleted && attended.Count > 0 ? Statistics.R(attended.Average()) : null;
        decimal? pass = e.IsCompleted && attended.Count > 0
            ? Statistics.Percent(attended.Count(x => e.MaxScore > 0 && x / e.MaxScore * 100 >= passThreshold), attended.Count)
            : null;
        var questionCount = e.Booklets().Select(b => e.QuestionsOf(b).Count).DefaultIfEmpty(0).Max();
        return new ExamSummaryDto(e.Id, e.Type, e.Format, questionCount, e.CurrentStep, e.IsCompleted, e.CreatedAt, attended.Count, mean, pass);
    }
}

public static class TermEvaluationBuilder
{
    /// <summary>
    /// Dönem sonu notu: vize * vizeAğırlığı + (bütünleme ?? final) * finalAğırlığı. Vize payı, derste yapılan vizelerin (Vize 1-3) ortalamasıdır.
    /// Her sınav kendi maksimum puanından 100'lük ölçeğe çevrilir. Final ve bütünlemeye girmeyen öğrenci kalır.
    /// Bütünleme yalnız vize+final sonucu DC ve altında kalan (şartlı geçen ya da kalan) öğrenci için geçerlidir; diğerinin bütünleme puanı yok sayılır.
    /// </summary>
    public static TermEvaluationDto Build(Course course, GradingSettings settings)
    {
        var bands = LetterGrades.ParseScale(settings.LetterScale);
        var failLetter = bands.LastOrDefault()?.Letter ?? "FF";

        Exam? Latest(ExamType t) => course.Exams.Where(e => e.Type == t && e.IsCompleted).OrderByDescending(e => e.CreatedAt).FirstOrDefault();
        var mids = new[] { ExamType.Midterm, ExamType.Midterm2, ExamType.Midterm3 }.Select(Latest).OfType<Exam>().ToList();
        var fin = Latest(ExamType.Final);
        var mak = Latest(ExamType.Makeup);

        static Dictionary<string, decimal> Scores(Exam? e) => e is null
            ? new()
            : e.Students.Where(s => s.Attended).GroupBy(s => s.StudentNo)
                .ToDictionary(g => g.Key, g => e.MaxScore > 0 ? Statistics.R(g.First().FinalScore / e.MaxScore * 100) : 0);

        // Herhangi bir değerlendirme sınavında "kaldı" işaretlenen öğrenci ortalamasından bağımsız kalır.
        var all = mids.Append(fin).Append(mak).OfType<Exam>().ToList();
        var failed = all.SelectMany(e => e.Students).Where(s => s.MarkedFailed).Select(s => s.StudentNo).ToHashSet();
        var midS = mids.Select(Scores).ToList();
        // Vizelerin vize payındaki ağırlıkları (ders ayarı); hepsi 0 ise eşit sayılır.
        var midW = mids.Select(e => (decimal)course.MidtermShareOf(e.Type)).ToList();
        if (midW.Sum() == 0) midW = midW.Select(_ => 1m).ToList();
        var finS = Scores(fin);
        var makS = Scores(mak);

        // Yalnız değerlendirmeye giren (tamamlanmış, en güncel) sınavların öğrencileri; yarım kalan girişler sayılmaz.
        var names = all.SelectMany(e => e.Students)
            .Where(s => s.InClassList || s.Attended)
            .GroupBy(s => s.StudentNo)
            .ToDictionary(g => g.Key, g => g.Select(x => x.FullName).FirstOrDefault(n => n.Length > 0) ?? "");

        var makeupAllowed = new HashSet<string>();
        var rows = names.Keys.OrderBy(x => x).Select(no =>
        {
            var vizes = midS.Select(s => s.TryGetValue(no, out var a) ? a : (decimal?)null).ToList();
            decimal? m = vizes.Any(v => v is not null) ? Statistics.R(vizes.Select((v, i) => (v ?? 0) * midW[i]).Sum() / midW.Sum()) : null;
            decimal? f = finS.TryGetValue(no, out var b) ? b : null;
            decimal? k = makS.TryGetValue(no, out var c) ? c : null;
            // Bütünleme hakkı: vize + final sonucu DC ve altı (şartlı geçer ya da kalır). Final yoksa 0 sayılır.
            var preLetter = LetterGrades.LetterFor(Statistics.R(((m ?? 0) * settings.MidtermWeight + (f ?? 0) * settings.FinalWeight) / 100), bands);
            var canMakeup = preLetter == failLetter || LetterGrades.ConditionalLetters.Contains(preLetter);
            if (canMakeup) makeupAllowed.Add(no);
            var ignored = k is not null && !canMakeup;
            var effectiveFinal = ignored ? f : k ?? f;
            if (effectiveFinal is null)
                return new TermRowDto(no, names[no], m, f, k, null, failLetter, false, false, null, ignored);
            var avg = Statistics.R(((m ?? 0) * settings.MidtermWeight + effectiveFinal.Value * settings.FinalWeight) / 100);
            var letter = failed.Contains(no) ? failLetter : LetterGrades.LetterFor(avg, bands);
            var conditional = LetterGrades.ConditionalLetters.Contains(letter);
            return new TermRowDto(no, names[no], m, f, k, avg, letter, letter != failLetter && !conditional, conditional, null, ignored);
        }).ToList();

        var dist = bands.ToDictionary(b => b.Letter, b => rows.Count(r => r.Letter == b.Letter));
        var (outcomes, byStudent) = Outcomes(course, settings, mids, midW, fin, mak, makeupAllowed);
        rows = rows.Select(r => r with { OutcomeRates = byStudent.GetValueOrDefault(r.StudentNo) }).ToList();
        return new TermEvaluationDto(course.Id, course.Code, course.Name, settings.MidtermWeight, settings.FinalWeight, rows, dist,
            Statistics.Summarize(rows.Where(r => r.Average.HasValue).Select(r => r.Average!.Value).ToList()),
            outcomes, settings.PassThreshold, settings.OutcomeTarget);
    }

    /// <summary>
    /// Dönem içi ÖÇ birleştirme, öğrenci bazında: ÖÇ% = vize% · vizeAğ. + (bütünleme varsa bütünleme, yoksa final)% · finalAğ.
    /// ÖÇ bir sınavda ölçülmediyse ağırlık ölçüldüğü sınavlar arasında yeniden dağıtılır; hiçbirinde ölçülmediyse öğrenci için yok.
    /// </summary>
    static (List<TermOutcomeDto>, Dictionary<string, Dictionary<int, decimal>>) Outcomes(Course course, GradingSettings settings, List<Exam> mids, List<decimal> midW, Exam? fin, Exam? mak, HashSet<string> makeupAllowed)
    {
        ExamReportDto? Report(Exam? e) => e is null ? null : ReportBuilder.Build(e, settings.PassThreshold, settings.OutcomeTarget);
        var (midRs, finR, makR) = (mids.Select(Report).ToList(), Report(fin), Report(mak));
        static Dictionary<string, Dictionary<int, decimal>> ByStudent(ExamReportDto? r) =>
            r?.Students.GroupBy(s => s.StudentNo).ToDictionary(g => g.Key, g => g.First().OutcomeRates) ?? new();
        var midS = midRs.Select(ByStudent).ToList();
        var (finS, makS) = (ByStudent(finR), ByStudent(makR));
        var students = midS.SelectMany(x => x.Keys).Union(finS.Keys).Union(makS.Keys).ToList();
        static decimal? Rate(Dictionary<string, Dictionary<int, decimal>> s, string no, int outcome) =>
            s.TryGetValue(no, out var rates) && rates.TryGetValue(outcome, out var r) ? r : null;
        static decimal? ExamRate(ExamReportDto? r, int outcome) => r?.Outcomes.FirstOrDefault(o => o.Id == outcome)?.SuccessRate;
        // Birden çok vizede ölçülen ÖÇ'nün vize başarısı, ölçüldüğü vizelerin ortalamasıdır.
        // Ağırlıklı ortalama; ölçülmeyen (null) vizenin ağırlığı ölçülenlere dağılır.
        static decimal? Avg(IEnumerable<decimal?> xs, IReadOnlyList<decimal> w)
        {
            var l = xs.Select((x, i) => (x, w: w[i])).Where(t => t.x is not null).ToList();
            var sum = l.Sum(t => t.w);
            return l.Count == 0 ? null : sum == 0 ? l.Average(t => t.x!.Value) : l.Sum(t => t.x!.Value * t.w) / sum;
        }

        var perStudent = new Dictionary<string, Dictionary<int, decimal>>();
        var list = course.Outcomes.OrderBy(o => o.OrderNo).Select(o =>
        {
            var terms = students.Select(no =>
            {
                var m = Avg(midS.Select(s => Rate(s, no, o.Id)), midW);
                var f = Rate(makeupAllowed.Contains(no) && makS.ContainsKey(no) ? makS : finS, no, o.Id); // bütünlemeye giren için bütünleme finalin yerine
                var weight = (m is null ? 0 : settings.MidtermWeight) + (f is null ? 0 : settings.FinalWeight);
                if (weight == 0) return (decimal?)null;
                var v = ((m ?? 0) * settings.MidtermWeight + (f ?? 0) * settings.FinalWeight) / weight;
                (perStudent.TryGetValue(no, out var d) ? d : perStudent[no] = [])[o.Id] = Statistics.R(v);
                return v;
            }).OfType<decimal>().ToList();
            var achieved = terms.Count(t => t >= settings.PassThreshold);
            decimal? achievedRate = terms.Count > 0 ? Statistics.Percent(achieved, terms.Count) : null;
            return new TermOutcomeDto(o.Id, o.OrderNo, o.Description, Avg(midRs.Select(r => ExamRate(r, o.Id)), midW), ExamRate(finR, o.Id), ExamRate(makR, o.Id),
                terms.Count > 0 ? Statistics.R(terms.Average()) : null, achieved, terms.Count, achievedRate,
                achievedRate is { } ar ? ar >= settings.OutcomeTarget : null);
        }).ToList();
        return (list, perStudent);
    }
}
