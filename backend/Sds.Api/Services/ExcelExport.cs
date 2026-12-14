using ClosedXML.Excel;
using Sds.Api.Dtos;

namespace Sds.Api.Services;

public static class ExcelExport
{
    public static byte[] ExamReport(ExamReportDto r)
    {
        using var wb = new XLWorkbook();

        var summary = wb.AddWorksheet("Özet");
        var head = r.Header is { } h
            ? new (string, object)[]
            {
                ("Akademik Yıl", h.AcademicYear), ("Dönem", h.Season), ("Fakülte", h.Faculty), ("Bölüm", h.Department),
                ("Öğretim Elemanı", h.Instructor), ("Rapor Tarihi", h.ReportDate.ToString("dd.MM.yyyy HH:mm")),
            }
            : [];
        var rows = head.Concat(new (string, object)[]
        {
            ("Ders", $"{r.CourseCode} - {r.CourseName}"),
            ("Sınav", ExamTypeName(r.Type)),
            ("Kitapçıklar", string.Join(", ", r.Booklets)),
            ("Soru Sayısı", string.Join(" / ", r.Booklets.Select(b => $"{b}: {r.Questions.Count(q => q.Booklet == b)}"))),
            ("Maks. Puan", r.MaxScore),
            ("Kayıtlı Öğrenci", r.EnrolledCount),
            ("Sınava Giren", r.AttendedCount),
            ("Ortalama", r.Stats.Mean),
            ("Medyan", r.Stats.Median),
            ("Standart Sapma", r.Stats.StdDev),
            ("Min", r.Stats.Min),
            ("Maks", r.Stats.Max),
            ("Başarı Oranı (%)", r.PassRate),
        }).ToArray();
        for (var i = 0; i < rows.Length; i++)
        {
            summary.Cell(i + 1, 1).Value = rows[i].Item1;
            summary.Cell(i + 1, 2).Value = XLCellValue.FromObject(rows[i].Item2);
        }
        summary.Column(1).Style.Font.Bold = true;
        summary.Columns().AdjustToContents();

        // PDF/Word'deki grafiklerin aynısı (resim); verisi diğer sayfalarda.
        var charts = wb.AddWorksheet("Grafikler");
        charts.ShowGridLines = false;
        var row = 1;
        foreach (var (title, chart) in new[] { ("Başarı dağılımı", ReportDocs.DistributionChart(r.Distribution)), ("Soru başarısı (%)", ReportDocs.QuestionChart(r)),
            ($"Öğrenme çıktıları — hedefi sağlayan öğrenci % (hedef %{r.OutcomeTarget})", ReportDocs.OutcomeChart(r.Outcomes.Select(o => (o.OrderNo, o.AchievedRate)), r.OutcomeTarget)) })
        {
            if (chart is null) continue;
            charts.Cell(row, 1).Value = title;
            charts.Cell(row++, 1).Style.Font.SetBold().Font.SetFontSize(12);
            row += ReportDoc.ExcelChart(charts, row, chart) + 1;
        }

        var students = wb.AddWorksheet("Öğrenciler");
        var header = new List<string> { "Öğrenci No", "Ad Soyad", "Kitapçık", "Puan" };
        var extraCol = r.ExtraLabel is null ? 0 : 1; // optikteki "ek alan" varsa Puan'dan sonra bir sütun
        if (extraCol == 1) header.Add(r.ExtraLabel!);
        var maxQuestions = r.Students.Select(s => s.Answers.Count).DefaultIfEmpty(0).Max();
        header.AddRange(Enumerable.Range(1, maxQuestions).Select(n => $"S{n}"));
        for (var c = 0; c < header.Count; c++) students.Cell(1, c + 1).Value = header[c];
        for (var i = 0; i < r.Students.Count; i++)
        {
            var s = r.Students[i];
            students.Cell(i + 2, 1).Value = s.StudentNo;
            students.Cell(i + 2, 2).Value = s.FullName;
            students.Cell(i + 2, 3).Value = s.Booklet;
            students.Cell(i + 2, 4).Value = s.Score;
            if (extraCol == 1) students.Cell(i + 2, 5).Value = s.Extra ?? "";
            foreach (var a in s.Answers) students.Cell(i + 2, 4 + extraCol + a.No).Value = a.Score;
        }
        ReportDoc.ExcelHead(students.Range(1, 1, 1, students.LastColumnUsed()?.ColumnNumber() ?? 1));
        students.Columns().AdjustToContents();

        // Ekrandaki öğrenci listesiyle aynı: sınava girmeyenler.
        var absent = wb.AddWorksheet("Sınava Girmeyenler");
        string[] ah = { "Öğrenci No", "Ad Soyad" };
        for (var c = 0; c < ah.Length; c++) absent.Cell(1, c + 1).Value = ah[c];
        var absentRows = r.Absent ?? [];
        for (var i = 0; i < absentRows.Count; i++)
        {
            absent.Cell(i + 2, 1).Value = absentRows[i].StudentNo;
            absent.Cell(i + 2, 2).Value = absentRows[i].FullName;
        }
        ReportDoc.ExcelHead(absent.Range(1, 1, 1, absent.LastColumnUsed()?.ColumnNumber() ?? 1));
        absent.Columns().AdjustToContents();

        var questions = wb.AddWorksheet("Sorular");
        string[] qh = { "Kitapçık", "Soru", "Puan", "Doğru Cevap", "Öğrenci", "Başarı (%)", "Ortalama", "Ayırt Edicilik", "Üst-Alt %27 İndeksi", "Üst %27 Şıklar", "Alt %27 Şıklar" };
        for (var c = 0; c < qh.Length; c++) questions.Cell(1, c + 1).Value = qh[c];
        for (var i = 0; i < r.Questions.Count; i++)
        {
            var q = r.Questions[i];
            questions.Cell(i + 2, 1).Value = q.Booklet;
            questions.Cell(i + 2, 2).Value = q.No;
            questions.Cell(i + 2, 3).Value = q.Points;
            questions.Cell(i + 2, 4).Value = q.CorrectAnswer;
            questions.Cell(i + 2, 5).Value = q.StudentCount;
            questions.Cell(i + 2, 6).Value = q.SuccessRate;
            questions.Cell(i + 2, 7).Value = q.AverageScore;
            questions.Cell(i + 2, 8).Value = q.Discrimination is { } d ? d : "-";
            questions.Cell(i + 2, 9).Value = q.UpperLowerIndex is { } ul ? ul : "-";
            string Dist(Dictionary<string, int>? o) => o is null ? "-" : string.Join(", ", o.OrderBy(x => x.Key).Select(x => $"{x.Key}:{x.Value}"));
            questions.Cell(i + 2, 10).Value = Dist(q.UpperOptions);
            questions.Cell(i + 2, 11).Value = Dist(q.LowerOptions);
        }
        ReportDoc.ExcelHead(questions.Range(1, 1, 1, questions.LastColumnUsed()?.ColumnNumber() ?? 1));

        var outcomes = wb.AddWorksheet("Öğrenme Çıktıları");
        string[] oh = { "No", "Çıktı", "Sorular", "Başarı (%)", "Sağlayan Öğrenci", "Sağlayan (%)", $"Hedef (%{r.OutcomeTarget})", "Soru Eşiği Yöntemi (%)" };
        for (var c = 0; c < oh.Length; c++) outcomes.Cell(1, c + 1).Value = oh[c];
        for (var i = 0; i < r.Outcomes.Count; i++)
        {
            var o = r.Outcomes[i];
            outcomes.Cell(i + 2, 1).Value = $"ÖÇ{o.OrderNo}";
            outcomes.Cell(i + 2, 2).Value = o.Description;
            outcomes.Cell(i + 2, 3).Value = string.Join(" · ", o.QuestionNos.OrderBy(b => b.Key).Select(b => $"{b.Key}: {string.Join(", ", b.Value)}"));
            if (o.SuccessRate is { } rate) outcomes.Cell(i + 2, 4).Value = rate;
            else outcomes.Cell(i + 2, 4).Value = "Ölçülmedi";
            outcomes.Cell(i + 2, 5).Value = o.MeasuredCount > 0 ? $"{o.AchievedCount}/{o.MeasuredCount}" : "-";
            if (o.AchievedRate is { } ar) outcomes.Cell(i + 2, 6).Value = ar;
            outcomes.Cell(i + 2, 7).Value = o.TargetMet switch { true => "Sağlandı", false => "Sağlanmadı", null => "Ölçülmedi" };
            if (o.QuestionThresholdRate is { } qr) outcomes.Cell(i + 2, 8).Value = qr;
        }
        ReportDoc.ExcelHead(outcomes.Range(1, 1, 1, outcomes.LastColumnUsed()?.ColumnNumber() ?? 1));
        outcomes.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>Bölüm/fakülte raporu: bölüm özeti ve ders listesi. Toplu rapordur; öğrenci adı ya da numarası içermez.</summary>
    public static byte[] Overview(OverviewDto o)
    {
        using var wb = new XLWorkbook();
        var info = wb.AddWorksheet("Özet");
        (string, object)[] rows = [("Kapsam", o.Scope), ("Akademik Yıl", o.AcademicYear), ("Rapor Tarihi", ReportDoc.Now().ToString("dd.MM.yyyy HH:mm")),
            ("Ders Sayısı", o.Courses.Count), ("Öğrenci Sayısı", o.Departments.Sum(d => d.StudentCount))];
        for (var i = 0; i < rows.Length; i++)
        {
            info.Cell(i + 1, 1).Value = rows[i].Item1;
            info.Cell(i + 1, 2).Value = XLCellValue.FromObject(rows[i].Item2);
        }
        info.Column(1).Style.Font.Bold = true;
        info.Columns().AdjustToContents();

        var depts = wb.AddWorksheet("Bölümler");
        string[] dh = ["Bölüm", "Ders", "Öğretim Elemanı", "Öğrenci", "Ortalama (100 üzerinden)", "Başarı Oranı (%)"];
        for (var c = 0; c < dh.Length; c++) depts.Cell(1, c + 1).Value = dh[c];
        for (var i = 0; i < o.Departments.Count; i++)
        {
            var d = o.Departments[i];
            depts.Cell(i + 2, 1).Value = d.Name;
            depts.Cell(i + 2, 2).Value = d.CourseCount;
            depts.Cell(i + 2, 3).Value = d.InstructorCount;
            depts.Cell(i + 2, 4).Value = d.StudentCount;
            if (d.MeanScore is { } m) depts.Cell(i + 2, 5).Value = m;
            if (d.PassRate is { } p) depts.Cell(i + 2, 6).Value = p;
        }
        depts.Row(1).Style.Font.Bold = true;
        depts.Columns().AdjustToContents();

        var courses = wb.AddWorksheet("Dersler");
        string[] ch = ["Bölüm", "Kod", "Ders", "Öğretim Elemanı", "Öğrenci", "Sınav", "Giren", "Ortalama", "Başarı (%)"];
        for (var c = 0; c < ch.Length; c++) courses.Cell(1, c + 1).Value = ch[c];
        var row = 2;
        foreach (var c in o.Courses)
            foreach (var e in c.Exams.Count > 0 ? c.Exams.Cast<ExamSummaryDto?>() : [null])
            {
                courses.Cell(row, 1).Value = c.DepartmentName;
                courses.Cell(row, 2).Value = c.Code;
                courses.Cell(row, 3).Value = c.Name;
                courses.Cell(row, 4).Value = c.InstructorName;
                courses.Cell(row, 5).Value = c.StudentCount;
                if (e is not null)
                {
                    courses.Cell(row, 6).Value = ExamTypeName(e.Type);
                    courses.Cell(row, 7).Value = e.AttendedCount;
                    if (e.Mean is { } mean) courses.Cell(row, 8).Value = mean;
                    if (e.PassRate is { } pass) courses.Cell(row, 9).Value = pass;
                }
                row++;
            }
        courses.Row(1).Style.Font.Bold = true;
        courses.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>MÜDEK raporu: PÇ başarı özeti ve her PÇ'ye katkı veren ders ÖÇ'leri. Öğrenci kimliği içermez.</summary>
    public static byte[] Mudek(MudekReportDto r)
    {
        using var wb = new XLWorkbook();
        var sum = wb.AddWorksheet("Program Çıktıları");
        sum.Cell(1, 1).Value = $"{r.Department} · {r.AcademicYear} · Hedef %{r.Target} · {r.EvaluatedCourseCount}/{r.CourseCount} ders değerlendirildi";
        sum.Cell(1, 1).Style.Font.Bold = true;
        string[] h = ["PÇ", "Program Çıktısı", "Ölçülen ÖÇ", "Başarı (%)", "Durum"];
        for (var c = 0; c < h.Length; c++) sum.Cell(3, c + 1).Value = h[c];
        for (var i = 0; i < r.ProgramOutcomes.Count; i++)
        {
            var p = r.ProgramOutcomes[i];
            sum.Cell(i + 4, 1).Value = $"PÇ{p.No}";
            sum.Cell(i + 4, 2).Value = p.Description;
            sum.Cell(i + 4, 3).Value = $"{p.MeasuredCount}/{p.Contributions.Count}";
            if (p.Rate is { } rate) sum.Cell(i + 4, 4).Value = rate;
            sum.Cell(i + 4, 5).Value = p.TargetMet switch { true => "Sağlandı", false => "Sağlanmadı", null => "Ölçülmedi" };
        }
        sum.Row(3).Style.Font.Bold = true;
        sum.Columns().AdjustToContents();

        var det = wb.AddWorksheet("ÖÇ Katkıları");
        string[] dh = ["PÇ", "Ders Kodu", "Ders", "ÖÇ", "Öğrenme Çıktısı", "Sağlayan Öğrenci (%)", "Ölçülen Öğrenci"];
        for (var c = 0; c < dh.Length; c++) det.Cell(1, c + 1).Value = dh[c];
        var row = 2;
        foreach (var p in r.ProgramOutcomes)
            foreach (var x in p.Contributions)
            {
                det.Cell(row, 1).Value = $"PÇ{p.No}";
                det.Cell(row, 2).Value = x.CourseCode;
                det.Cell(row, 3).Value = x.CourseName;
                det.Cell(row, 4).Value = $"ÖÇ{x.OutcomeNo}";
                det.Cell(row, 5).Value = x.OutcomeDescription;
                if (x.AchievedRate is { } a) det.Cell(row, 6).Value = a; else det.Cell(row, 6).Value = "Ölçülmedi";
                det.Cell(row, 7).Value = x.MeasuredCount;
                row++;
            }
        det.Row(1).Style.Font.Bold = true;
        det.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public static byte[] Audit(List<AuditLogDto> logs)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("İşlem Kayıtları");
        string[] h = ["No", "Tarih", "Kişi", "İşlem", "Ders", "Sınav", "Konu", "Önceki değer", "Yeni değer", "Gerekçe"];
        for (var c = 0; c < h.Length; c++) ws.Cell(1, c + 1).Value = h[c];
        for (var i = 0; i < logs.Count; i++)
        {
            var a = logs[i];
            ws.Cell(i + 2, 1).Value = a.Id;
            string?[] v = [a.At.ToLocalTime().ToString("dd.MM.yyyy HH:mm"), a.UserName, a.Action, a.Course, a.Exam, a.Subject, a.OldValue, a.NewValue, a.Reason];
            for (var c = 0; c < v.Length; c++) ws.Cell(i + 2, c + 2).Value = v[c] ?? "";
        }
        ws.Row(1).Style.Font.Bold = true;
        ws.Columns().AdjustToContents(1, 100);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public static string ExamTypeName(Domain.ExamType t) => t switch
    {
        Domain.ExamType.Midterm => "Vize",
        Domain.ExamType.Midterm2 => "Vize 2",
        Domain.ExamType.Midterm3 => "Vize 3",
        Domain.ExamType.Final => "Final",
        _ => "Bütünleme",
    };
}
