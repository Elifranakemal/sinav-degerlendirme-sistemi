using Sds.Api.Domain;
using Sds.Api.Services;

namespace Sds.Tests;

public class ReportTests
{
    /// <summary>4 soruluk (25'er puan) A kitapçıklı sınav; ÖÇ1 = S1+S2, ÖÇ2 = S3+S4.</summary>
    static Exam BuildExam()
    {
        var course = new Course { Id = 1, Code = "BIL301", Name = "Veri Yapıları" };
        course.Outcomes.Add(new LearningOutcome { Id = 11, OrderNo = 1, Description = "ÖÇ1" });
        course.Outcomes.Add(new LearningOutcome { Id = 12, OrderNo = 2, Description = "ÖÇ2" });
        course.Outcomes.Add(new LearningOutcome { Id = 13, OrderNo = 3, Description = "Bağlanmamış" });

        var exam = new Exam { Id = 5, Course = course, Type = ExamType.Midterm, Format = ExamFormat.MultipleChoice, MaxScore = 100 };
        exam.Questions.AddRange(Enumerable.Range(1, 4).Select(n => new ExamQuestion { No = n, Points = 25 }));
        exam.AnswerKeys.Add(new AnswerKey { Booklet = "A", Answers = "A,B,C,D" });
        exam.QuestionOutcomes.AddRange(new[]
        {
            new QuestionOutcome { QuestionNo = 1, LearningOutcomeId = 11 }, new QuestionOutcome { QuestionNo = 2, LearningOutcomeId = 11 },
            new QuestionOutcome { QuestionNo = 3, LearningOutcomeId = 12 }, new QuestionOutcome { QuestionNo = 4, LearningOutcomeId = 12 },
        });

        void Add(string no, string answers, bool inOptic = true) =>
            exam.Students.Add(new ExamStudent { Exam = exam, StudentNo = no, FullName = no, Booklet = "A", RawAnswers = answers, InOptic = inOptic, InClassList = true });
        Add("1", "ABCD"); // 100
        Add("2", "ABXX"); // 50: ÖÇ1 tam, ÖÇ2 sıfır
        Add("3", "B   "); // 0
        Add("4", "", inOptic: false); // girmedi
        Scoring.Rescore(exam);
        return exam;
    }

    [Fact]
    public void Student_list_follows_the_given_order_and_filters_in_every_format()
    {
        var built = ReportBuilder.Build(BuildExam(), passThreshold: 50);
        // Bellekte kurulan sınavda kimlikler 0'dır; gerçek veritabanındaki gibi ayrı kimlik ver.
        var r = built with { Students = built.Students.Select((x, i) => x with { StudentId = i + 1 }).ToList(), Absent = (built.Absent ?? []).Select((x, i) => x with { StudentId = 100 + i }).ToList() };
        var ids = r.Students.Select(x => x.StudentId).Reverse().Concat((r.Absent ?? []).Select(x => x.StudentId)).ToList();
        var doc = ReportDocs.StudentList(r, ids, ["Durum: Girdi", "Puan aralığı: 0 - 100"]);
        var rows = doc.Sections.Single(s => s.Heading == "Öğrenciler").Rows;
        Assert.Contains(doc.Sections, s => s.Chart is not null); // sınıf geneli grafikleri listenin üstünde
        Assert.Equal(ids.Count, rows.Count);
        Assert.Equal(r.Students.Last().StudentNo, rows[0][0]); // ekrandaki sıra korunur
        Assert.Contains(doc.Info, i => i[0] == "Süzgeç" && i[1].Contains("Durum: Girdi"));
        Assert.Contains(rows, x => x[2] == "Girmedi" || (r.Absent ?? []).Count == 0);
        foreach (var f in new[] { "pdf", "xlsx", "docx" }) Assert.NotEmpty(doc.Render(f).Data);
    }

    [Fact]
    public void Report_renders_as_pdf_excel_and_word_with_the_same_header()
    {
        var r = ReportBuilder.Build(BuildExam(), passThreshold: 50) with
        {
            Header = new Sds.Api.Dtos.ReportHeaderDto("2026-2027", "Güz", "Mühendislik", "Bilgisayar", "Hoca", new DateTime(2026, 12, 9, 10, 0, 0)),
        };
        var doc = ReportDocs.Exam(r);
        Assert.Contains(doc.Info, i => i[0] == "Akademik yıl" && i[1] == "2026-2027");
        Assert.Contains(doc.Info, i => i[0] == "Sınav türü");
        Assert.Contains(doc.Info, i => i[0] == "Rapor tarihi");
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(doc.Render("pdf").Data, 0, 4));
        Assert.Equal("PK", System.Text.Encoding.ASCII.GetString(doc.Render("xlsx").Data, 0, 2));
        Assert.Equal("PK", System.Text.Encoding.ASCII.GetString(doc.Render("docx").Data, 0, 2));
        Assert.Throws<AppException>(() => doc.Render("exe"));
        // Grafikler (dağılım, soru, ÖÇ) Word'e PNG olarak gömülür; eski sınav raporu .docx'i de aynı grafikleri taşır.
        foreach (var docx in new[] { doc.Render("docx").Data, WordExport.ExamReport(r) })
        {
            using var pkg = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(new MemoryStream(docx), false);
            Assert.Equal(3, pkg.MainDocumentPart!.ImageParts.Count());
            Assert.All(pkg.MainDocumentPart.ImageParts, p => { using var s = p.GetStream(); Assert.Equal(0x89, s.ReadByte()); });
            // Şema sırası bozuksa Word dosyayı "onarılsın mı" diye açar.
            Assert.Empty(new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(pkg).Select(e => e.Description));
        }
        // Excel'de de aynı üç grafik resim olarak durur; dosya şemaya uygun açılır.
        foreach (var xlsx in new[] { doc.Render("xlsx").Data, ExcelExport.ExamReport(r) })
        {
            using var pkg = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(new MemoryStream(xlsx), false);
            Assert.Equal(3, pkg.WorkbookPart!.WorksheetParts.Sum(w => w.DrawingsPart?.ImageParts.Count() ?? 0));
            Assert.Empty(new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(pkg).Select(e => e.Description));
        }
    }

    [Fact]
    public void Item_analysis_needs_30_students_and_flags_constant_items()
    {
        var small = ReportBuilder.Build(BuildExam(), passThreshold: 50);
        Assert.All(small.Questions, q => Assert.Null(q.Discrimination)); // 3 öğrenci: yetersiz
        Assert.Null(Assert.Single(small.Reliability).Alpha);

        var exam = BuildExam();
        exam.Students.Clear();
        for (var i = 0; i < 30; i++)
            exam.Students.Add(new ExamStudent
            {
                Exam = exam, StudentNo = $"{i}", FullName = $"{i}", Booklet = "A", InOptic = true, InClassList = true,
                RawAnswers = i < 10 ? "ABCD" : i < 20 ? "ABXX" : "AXXX", // S1 herkes doğru; S2..S4 güçlü öğrencide doğru
            });
        Scoring.Rescore(exam);
        var r = ReportBuilder.Build(exam, passThreshold: 50);
        Assert.Null(r.Questions[0].Discrimination); // herkes doğru: ayırt edemez, tanımsız
        // S2 ilk 20 öğrencide, kalan toplam (S3+S4) ilk 10'da dolu: φ = (1/3 − 2/3·1/3) / (2/3·1/3) = 0,5
        Assert.Equal(0.5m, r.Questions[1].Discrimination);
        Assert.All(r.Questions.Skip(2), q => Assert.True(q.Discrimination > 0.5m));
        // Üst/alt %27 = 8'er öğrenci: S2'de üst grup hep doğru, alt grup hep yanlış; S1'de herkes doğru.
        Assert.Equal(0m, r.Questions[0].UpperLowerIndex);
        Assert.Equal(1m, r.Questions[1].UpperLowerIndex);
        Assert.Equal(8, r.Questions[1].UpperOptions!["B"]);
        Assert.Equal(8, r.Questions[1].LowerOptions!["Geçersiz"]); // 'X' geçerli şık değil
        Assert.Null(small.Questions[1].UpperLowerIndex);
        var rel = Assert.Single(r.Reliability);
        Assert.Equal(30, rel.StudentCount);
        Assert.InRange(rel.Alpha!.Value, 0.5m, 1m);
    }

    [Fact]
    public void Outcome_target_and_question_threshold_rate()
    {
        // ÖÇ1 = S1+S2: öğrenci 1 ve 2 tam (100), 3 sıfır -> sağlayan 2/3 = %66,67.
        // Soru eşiği: S1'i 1,2 doğru (2/3), S2'yi 1,2 doğru (2/3) -> ortalama %66,67.
        var r = ReportBuilder.Build(BuildExam(), passThreshold: 50, outcomeTarget: 60);
        var o1 = r.Outcomes.Single(o => o.Id == 11);
        Assert.Equal((2, 3, 66.67m, true, 66.67m), (o1.AchievedCount, o1.MeasuredCount, o1.AchievedRate, o1.TargetMet, o1.QuestionThresholdRate));
        // ÖÇ2 = S3+S4: yalnız öğrenci 1 -> %33,33 < %60 hedef.
        var o2 = r.Outcomes.Single(o => o.Id == 12);
        Assert.Equal((1, 33.33m, false), (o2.AchievedCount, o2.AchievedRate, o2.TargetMet));
        Assert.Equal(60, r.OutcomeTarget);
        Assert.False(ReportBuilder.Build(BuildExam(), passThreshold: 50, outcomeTarget: 70).Outcomes.Single(o => o.Id == 11).TargetMet);
    }

    [Fact]
    public void Exam_report_summary_question_and_outcome_stats()
    {
        var r = ReportBuilder.Build(BuildExam(), passThreshold: 50);

        Assert.Equal(4, r.EnrolledCount);
        Assert.Equal(3, r.AttendedCount);
        Assert.Equal(50m, r.Stats.Mean);
        Assert.Equal(66.67m, r.PassRate);
        Assert.Equal(1, r.Distribution[0].Count);
        Assert.Equal(1, r.Distribution[5].Count);
        Assert.Equal(1, r.Distribution[9].Count);

        var q1 = r.Questions[0];
        Assert.Equal(("A", 1, 3), (q1.Booklet, q1.No, q1.StudentCount));
        Assert.Equal(66.67m, q1.SuccessRate);
        Assert.Equal("A", q1.CorrectAnswer);
        Assert.Equal(2, q1.Options["A"]);
        Assert.Equal(1, q1.Options["B"]);
        Assert.Equal(1, r.Questions[2].Options["Boş"]);
        Assert.Equal(1, r.Questions[2].Options["Geçersiz"]); // "X"

        var o1 = r.Outcomes.Single(o => o.Id == 11);
        Assert.Equal(new[] { 1, 2 }, o1.QuestionNos["A"]);
        Assert.Equal(66.67m, o1.SuccessRate);
        Assert.Equal(2, o1.AchievedCount);
        var o2 = r.Outcomes.Single(o => o.Id == 12);
        Assert.Equal(33.33m, o2.SuccessRate);
        Assert.Equal(1, o2.AchievedCount);
        Assert.Null(r.Outcomes.Single(o => o.Id == 13).SuccessRate); // soru bağlı değil: "Ölçülmedi", %0 değil
        Assert.Null(r.Outcomes.Single(o => o.Id == 13).TargetMet);

        var st2 = r.Students.Single(s => s.StudentNo == "2");
        Assert.Equal(100m, st2.OutcomeRates[11]);
        Assert.Equal(0m, st2.OutcomeRates[12]);
        Assert.False(st2.Answers[2].Correct);
        Assert.Equal("X", st2.Answers[2].Answer);
    }

    [Fact]
    public void Booklets_with_different_questions_are_reported_separately_and_outcomes_use_own_mapping()
    {
        // B kitapçığı farklı sorulardan oluşuyor: 2 soru, 50'şer puan; B1 → ÖÇ2, B2 → ÖÇ1.
        var exam = BuildExam();
        exam.Questions.AddRange(new[] { new ExamQuestion { Booklet = "B", No = 1, Points = 50 }, new ExamQuestion { Booklet = "B", No = 2, Points = 50 } });
        exam.AnswerKeys.Add(new AnswerKey { Booklet = "B", Answers = "E,D" });
        exam.QuestionOutcomes.AddRange(new[]
        {
            new QuestionOutcome { Booklet = "B", QuestionNo = 1, LearningOutcomeId = 12 },
            new QuestionOutcome { Booklet = "B", QuestionNo = 2, LearningOutcomeId = 11 },
        });
        exam.Students.Add(new ExamStudent { Exam = exam, StudentNo = "5", FullName = "5", Booklet = "B", RawAnswers = "EA", InOptic = true, InClassList = true });
        Scoring.Rescore(exam);

        var r = ReportBuilder.Build(exam, 50);

        Assert.Equal(new[] { "A", "B" }, r.Booklets);
        Assert.Equal(6, r.Questions.Count);
        var b1 = r.Questions.Single(q => q.Booklet == "B" && q.No == 1);
        Assert.Equal(("E", 1, 100m), (b1.CorrectAnswer, b1.StudentCount, b1.SuccessRate));
        Assert.Equal(1, b1.Options["E"]);
        Assert.Equal(3, r.Questions.Single(q => q.Booklet == "A" && q.No == 1).StudentCount); // B'li öğrenci A istatistiğine girmez

        var st5 = r.Students.Single(s => s.StudentNo == "5");
        Assert.Equal("B", st5.Booklet);
        Assert.Equal(2, st5.Answers.Count);
        Assert.Equal(100m, st5.OutcomeRates[12]); // ÖÇ2'yi ölçen B1 doğru
        Assert.Equal(0m, st5.OutcomeRates[11]);   // ÖÇ1'i ölçen B2 yanlış

        // ÖÇ1: A'lılar 50+50+0 (her biri 50 üzerinden) + B'li 0 (50 üzerinden) = 100 / 200
        var o1 = r.Outcomes.Single(o => o.Id == 11);
        Assert.Equal(50m, o1.SuccessRate);
        Assert.Equal(new[] { 2 }, o1.QuestionNos["B"]);
    }

    [Fact]
    public void Adjusted_score_and_bonus_affect_final_score_capped_at_max()
    {
        var exam = BuildExam();
        var s = exam.Students.Single(x => x.StudentNo == "2");
        s.Bonus = 60;
        Assert.Equal(100, s.FinalScore);
        s.AdjustedScore = 70;
        Assert.Equal(70, s.FinalScore);
    }

    [Fact]
    public void Components_blend_exam_score_with_each_weighted_score_on_exam_scale()
    {
        var project = new ExamComponent { Kind = ProjectKind.Project, Name = "Proje", Weight = 20 };
        var exam = new Exam { MaxScore = 50, Components = { project } };
        var s = new ExamStudent { Exam = exam, RawScore = 40 };
        s.ComponentScores.Add(new ComponentScore { ExamComponent = project, Score = 90 });
        Assert.Equal(41m, s.FinalScore); // 40 * 0.8 + (90 / 100 * 50) * 0.2

        var quiz = new ExamComponent { Kind = ProjectKind.Quiz, Name = "Quiz 1", Weight = 10 };
        exam.Components.Add(quiz);
        Assert.Equal(37m, s.FinalScore); // quiz notu yok: 0 sayılır -> 40 * 0.7 + 9
        s.ComponentScores.Add(new ComponentScore { ExamComponent = quiz, Score = 60 });
        Assert.Equal(40m, s.FinalScore); // + (60 / 100 * 50) * 0.1 = 3

        project.Weight = quiz.Weight = 0;
        Assert.Equal(40m, s.FinalScore);
    }

    [Fact]
    public void Term_outcomes_combine_exams_per_student_with_makeup_and_reweighting()
    {
        var course = new Course { Id = 1, Code = "BIL301", Name = "VY" };
        course.Outcomes.Add(new LearningOutcome { Id = 11, OrderNo = 1, Description = "ÖÇ1" });
        course.Outcomes.Add(new LearningOutcome { Id = 12, OrderNo = 2, Description = "ÖÇ2" });
        course.Outcomes.Add(new LearningOutcome { Id = 13, OrderNo = 3, Description = "Hiç ölçülmedi" });
        // Her sınav 2 soru (50'şer), anahtar "A,B"; ÖÇ1 = S1 her sınavda, ÖÇ2 = S2 yalnız vizede.
        void E(ExamType t, bool outcome2, params (string no, string answers)[] rows)
        {
            var e = new Exam { Course = course, Type = t, Format = ExamFormat.MultipleChoice, MaxScore = 100, IsCompleted = true, CreatedAt = DateTime.UtcNow };
            e.Questions.AddRange(new[] { new ExamQuestion { No = 1, Points = 50 }, new ExamQuestion { No = 2, Points = 50 } });
            e.AnswerKeys.Add(new AnswerKey { Booklet = "A", Answers = "A,B" });
            e.QuestionOutcomes.Add(new QuestionOutcome { QuestionNo = 1, LearningOutcomeId = 11 });
            if (outcome2) e.QuestionOutcomes.Add(new QuestionOutcome { QuestionNo = 2, LearningOutcomeId = 12 });
            foreach (var (no, answers) in rows)
                e.Students.Add(new ExamStudent { Exam = e, StudentNo = no, FullName = no, Booklet = "A", RawAnswers = answers, InOptic = true, InClassList = true });
            Scoring.Rescore(e);
            course.Exams.Add(e);
        }
        E(ExamType.Midterm, true, ("1", "AB"), ("2", "AX"));
        E(ExamType.Final, false, ("1", "XX"), ("2", "XX"));
        E(ExamType.Makeup, false, ("2", "AX"));

        var r = TermEvaluationBuilder.Build(course, new GradingSettings()); // vize %40, final %60, eşik 50, hedef %70
        var o1 = r.Outcomes.Single(o => o.Id == 11);
        // Öğrenci 1: 100·0,4 + 0·0,6 = 40; öğrenci 2: 100·0,4 + 100 (bütünleme)·0,6 = 100 -> ortalama 70, sağlayan 1/2
        Assert.Equal((100m, 0m, 100m, 70m), (o1.Midterm!.Value, o1.Final!.Value, o1.Makeup!.Value, o1.Term!.Value));
        Assert.Equal((1, 2, 50m, false), (o1.AchievedCount, o1.MeasuredCount, o1.AchievedRate, o1.TargetMet));
        // ÖÇ2 yalnız vizede: ağırlık vizeye kalır -> öğrenci 1: 100, öğrenci 2: 0
        var o2 = r.Outcomes.Single(o => o.Id == 12);
        Assert.Equal((null, 50m, 2), (o2.Final, o2.Term, o2.MeasuredCount));
        var o3 = r.Outcomes.Single(o => o.Id == 13);
        Assert.Equal((null, null, 0), (o3.Term, o3.TargetMet, o3.MeasuredCount));
    }

    [Fact]
    public void Term_evaluation_uses_makeup_instead_of_final_and_letter_scale()
    {
        var course = new Course { Id = 1, Code = "BIL301", Name = "VY" };
        Exam E(ExamType t, params (string no, decimal score)[] rows)
        {
            var e = new Exam { Course = course, Type = t, MaxScore = 100, IsCompleted = true, CreatedAt = DateTime.UtcNow };
            foreach (var (no, score) in rows)
                e.Students.Add(new ExamStudent { Exam = e, StudentNo = no, FullName = "Ö" + no, InOptic = true, RawScore = score });
            course.Exams.Add(e);
            return e;
        }
        E(ExamType.Midterm, ("1", 80), ("2", 40), ("3", 70));
        E(ExamType.Final, ("1", 90), ("2", 30));
        E(ExamType.Makeup, ("2", 70));
        E(ExamType.Final, ("99", 50)).IsCompleted = false; // yarım kalan giriş: yok sayılmalı

        var r = TermEvaluationBuilder.Build(course, new GradingSettings());

        Assert.Equal(3, r.Rows.Count);

        var s1 = r.Rows.Single(x => x.StudentNo == "1");
        Assert.Equal(86m, s1.Average); // 80*.4 + 90*.6
        Assert.Equal("BA", s1.Letter); // Selçuk ölçeği: BA 80-87
        Assert.True(s1.Passed);
        var s2 = r.Rows.Single(x => x.StudentNo == "2");
        Assert.Equal(58m, s2.Average); // 40*.4 + 70*.6 (bütünleme finalin yerine)
        Assert.Equal("DC", s2.Letter);
        Assert.False(s2.Passed); // DC şartlı: dönem ortalamasına bağlı
        Assert.True(s2.Conditional);
        var s3 = r.Rows.Single(x => x.StudentNo == "3");
        Assert.Null(s3.Average); // finale/bütünlemeye girmedi
        Assert.Equal("FF", s3.Letter);
        Assert.False(s3.Passed);

        // Vizede "kaldı" işaretlenen öğrenci ortalaması ne olursa olsun FF.
        course.Exams[0].Students.Single(x => x.StudentNo == "1").MarkedFailed = true;
        var failed = TermEvaluationBuilder.Build(course, new GradingSettings()).Rows.Single(x => x.StudentNo == "1");
        Assert.Equal(("FF", false), (failed.Letter, failed.Passed));
        Assert.Equal(1, r.LetterDistribution["FF"]);
    }

    static Course TermCourse(params (ExamType t, (string no, decimal score)[] rows)[] exams)
    {
        var course = new Course { Id = 1, Code = "BIL301", Name = "VY" };
        foreach (var (t, rows) in exams)
        {
            var e = new Exam { Course = course, Type = t, MaxScore = 100, IsCompleted = true, CreatedAt = DateTime.UtcNow };
            foreach (var (no, score) in rows)
                e.Students.Add(new ExamStudent { Exam = e, StudentNo = no, FullName = "Ö" + no, InOptic = true, RawScore = score });
            course.Exams.Add(e);
        }
        return course;
    }

    [Fact]
    public void Makeup_counts_only_for_students_at_DC_or_below()
    {
        // vize %40, final %60: öğrenci 1 = 50*.4+50*.6 = 50 (DC), öğrenci 2 = 80*.4+80*.6 = 80 (BA), öğrenci 3 = 20*.4+20*.6 = 20 (FF)
        var course = TermCourse(
            (ExamType.Midterm, [("1", 50m), ("2", 80m), ("3", 20m)]),
            (ExamType.Final, [("1", 50m), ("2", 80m), ("3", 20m)]),
            (ExamType.Makeup, [("1", 90m), ("2", 100m), ("3", 10m)]));

        var r = TermEvaluationBuilder.Build(course, new GradingSettings());

        var s1 = r.Rows.Single(x => x.StudentNo == "1");
        Assert.Equal((74m, false), (s1.Average, s1.MakeupIgnored)); // 50*.4 + 90*.6: bütünleme finalin yerine
        var s2 = r.Rows.Single(x => x.StudentNo == "2");
        Assert.Equal((80m, true), (s2.Average, s2.MakeupIgnored)); // BA: bütünleme hakkı yok, final geçerli
        var s3 = r.Rows.Single(x => x.StudentNo == "3");
        Assert.Equal((14m, false), (s3.Average, s3.MakeupIgnored)); // FF: girebilir; kötü bütünleme de finalin yerine geçer (20*.4+10*.6)
    }

    [Fact]
    public void Multiple_midterms_are_averaged_into_the_midterm_share()
    {
        // Vize 1 = 80, Vize 2 = 40 -> vize payı 60; final 100 -> 60*.4 + 100*.6 = 84
        var course = TermCourse(
            (ExamType.Midterm, [("1", 80m)]),
            (ExamType.Midterm2, [("1", 40m)]),
            (ExamType.Final, [("1", 100m)]));

        var row = TermEvaluationBuilder.Build(course, new GradingSettings()).Rows.Single();

        Assert.Equal((60m, 84m), (row.Midterm, row.Average));
    }

    [Fact]
    public void Missing_midterm_counts_as_zero_in_the_midterm_average()
    {
        var course = TermCourse(
            (ExamType.Midterm, [("1", 80m), ("2", 80m)]),
            (ExamType.Midterm2, [("1", 80m)]),
            (ExamType.Final, [("1", 100m), ("2", 100m)]));

        var rows = TermEvaluationBuilder.Build(course, new GradingSettings()).Rows;

        Assert.Equal(92m, rows.Single(x => x.StudentNo == "1").Average); // 80*.4 + 100*.6
        Assert.Equal(76m, rows.Single(x => x.StudentNo == "2").Average); // (80+0)/2=40 -> 40*.4 + 60
    }

    [Fact]
    public void Midterm_shares_weight_the_midterms_within_the_midterm_share()
    {
        // Vize 1 = 80 (%75), Vize 2 = 40 (%25) -> 70; final 100 -> 70*.4 + 100*.6 = 88
        var course = TermCourse(
            (ExamType.Midterm, [("1", 80m)]),
            (ExamType.Midterm2, [("1", 40m)]),
            (ExamType.Final, [("1", 100m)]));
        course.MidtermShares = "75,25,0";

        var row = TermEvaluationBuilder.Build(course, new GradingSettings()).Rows.Single();

        Assert.Equal((70m, 88m), (row.Midterm, row.Average));
    }
}
