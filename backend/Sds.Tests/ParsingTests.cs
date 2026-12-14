using System.Text;
using ClosedXML.Excel;
using Sds.Api.Domain;
using Sds.Api.Services;

namespace Sds.Tests;

public class OpticParserTests
{
    // Hocaların verdiği örnek.txt'nin birebir içeriği (ad 0-12, tür 13, numara 14-22, boşluk, cevaplar 24+).
    const string Sample =
        "CEVAP ANAHTARI          ABCDEABCDCEBAABCDEABCDCEBA   \n" +
        "AYŞEYILMAZKARF233301099 ABCDEABCDCEBAABCDEABCDCEBA\n" +
        "AKJHKAJHSKJHSF233301040 ABCDEABCDCEBAABFDEABCDCEBC\n" +
        "AKSJAKAKJLALAF233311036 ABCDEABCDCEBAABCDEABCDCEDC";

    [Fact]
    public void Template_that_reads_exam_type_codes_beats_one_with_same_numbers_but_garbage_types()
    {
        // Aynı numara sütunu, farklı tür sütunu: "numara 0-8, tür 9" dosyası, tür 18'i okuyan (ad harfi gelen) şablona eşit numara verir.
        const string file = "203301001VMURAT YILMAZ  ABCDE\n203301002VUMUT EKINCI  ABCDE";
        var wrong = new OpticFormSettings { Id = 1, Name = "wrong", FirstLineIsAnswerKey = false, StudentNoStart = 0, StudentNoEnd = 8, ExamTypeStart = 14, ExamTypeEnd = 14, NameStart = 10, NameEnd = 13, AnswersStart = 20, AnswersEnd = 40 };
        var right = new OpticFormSettings { Id = 2, Name = "right", FirstLineIsAnswerKey = false, StudentNoStart = 0, StudentNoEnd = 8, ExamTypeStart = 9, ExamTypeEnd = 9, NameStart = 10, NameEnd = 20, AnswersStart = 23, AnswersEnd = 40 };
        Assert.Equal("right", OpticParser.ParseBest(file, [wrong, right], new HashSet<string> { "203301001", "203301002" }).Template.Name);
    }

    [Fact]
    public void Active_template_wins_ties_but_a_better_reading_still_beats_it()
    {
        var plain = new OpticFormSettings { Id = 1, Name = "A", FirstLineIsAnswerKey = false };
        var active = new OpticFormSettings { Id = 2, Name = "B", FirstLineIsAnswerKey = false, IsActive = true };
        // Sınıf listesinde eşleşen numara yok: eşitlik, aktif format seçilir.
        Assert.Equal("B", OpticParser.ParseBest(Sample, [plain, active], new HashSet<string>()).Template.Name);
        // Numaralar yalnız diğer şablonla eşleşiyorsa o şablon seçilir (aktif olsa da kötü okuyan seçilmez).
        var bad = new OpticFormSettings { Id = 3, Name = "C", FirstLineIsAnswerKey = false, IsActive = true, StudentNoStart = 1, StudentNoEnd = 9 };
        Assert.Equal("A", OpticParser.ParseBest(Sample, [plain, bad], new HashSet<string> { "233301099", "233301040", "233311036" }).Template.Name);
    }

    [Fact]
    public void Reads_the_optional_extra_field_when_the_template_defines_it()
    {
        var text = $"{"ALI",-13}V233301001 {"AB",-26} SALON3" + '\n' + $"{"VELI",-13}V233301002 {"B",-26}       ";
        var t = new OpticFormSettings { FirstLineIsAnswerKey = false, AnswersEnd = 49, ExtraStart = 51, ExtraEnd = 56, ExtraLabel = "Salon" };
        var r = OpticParser.Parse(text, t);
        Assert.Equal(["SALON3", ""], r.Records.Select(x => x.Extra));
        Assert.Equal("AB", r.Records[0].Answers);
        Assert.Equal(0, r.OverflowLines); // ek alan taşma sayılmaz
        Assert.Equal("", OpticParser.Parse(text, new OpticFormSettings { FirstLineIsAnswerKey = false, AnswersEnd = 49 }).Records[0].Extra); // şablonda yoksa boş
    }

    [Fact]
    public void Parses_instructor_sample_with_answer_key_on_first_line()
    {
        var r = OpticParser.Parse(Sample, new OpticFormSettings());

        Assert.Equal("ABCDEABCDCEBAABCDEABCDCEBA", r.AnswerKey);
        Assert.Equal(1, r.AnswerKeyLine);
        Assert.Equal(3, r.Records.Count);
        Assert.Equal(new OpticRecord(2, "233301099", "AYŞEYILMAZKAR", "", "F", "ABCDEABCDCEBAABCDEABCDCEBA"), r.Records[0]);
        Assert.Equal("233311036", r.Records[2].StudentNo);
        Assert.All(r.Records, x => Assert.Equal(ExamType.Final, OpticParser.ParseExamType(x.ExamType)));
    }

    [Fact]
    public void Sample_scores_as_expected_against_its_own_key()
    {
        var r = OpticParser.Parse(Sample, new OpticFormSettings());
        var key = new AnswerKey { Booklet = "A", Answers = Scoring.FormatKey(r.AnswerKey!.Select(c => c.ToString())) };
        var qs = Enumerable.Range(1, 26).Select(n => new ExamQuestion { No = n, Points = 1 }).ToList();

        var correct = r.Records.Select(x => Scoring.ScoreMultipleChoice(x.Answers, key, qs).Values.Sum()).ToList();

        // 2. öğrenci 16. soruda geçersiz "F" ve 26. soruda yanlış; 3. öğrenci 25 ve 26. sorularda yanlış.
        Assert.Equal(new decimal[] { 26, 24, 24 }, correct);
    }

    [Fact]
    public void Finds_labelled_answer_key_anywhere_when_first_line_setting_is_off()
    {
        var text = "AYŞEYILMAZKARF233301099 ABC\nCEVAP ANAHTARI          ABD\n";
        var r = OpticParser.Parse(text, new OpticFormSettings { FirstLineIsAnswerKey = false });
        Assert.Equal("ABD", r.AnswerKey);
        Assert.Equal(2, r.AnswerKeyLine);
        Assert.Single(r.Records);
    }

    [Fact]
    public void Without_key_every_line_is_a_student()
    {
        var r = OpticParser.Parse("AYŞEYILMAZKARV233301099 ABC", new OpticFormSettings { FirstLineIsAnswerKey = false });
        Assert.Null(r.AnswerKey);
        Assert.Equal(ExamType.Midterm, OpticParser.ParseExamType(Assert.Single(r.Records).ExamType));
    }

    [Fact]
    public void Skips_blank_lines_and_tolerates_short_lines()
    {
        var text = "\n\nCEVAP ANAHTARI          AB\n\n              233301099\n";
        var r = Assert.Single(OpticParser.Parse(text, new OpticFormSettings()).Records);
        Assert.Equal("233301099", r.StudentNo);
        Assert.Equal("", r.FullName);
        Assert.Equal("", r.Answers);
        Assert.Equal(5, r.Line);
    }

    [Fact]
    public void Honors_custom_column_settings()
    {
        var s = new OpticFormSettings { StudentNoStart = 2, StudentNoEnd = 5, NameStart = 6, NameEnd = 9, BookletStart = 0, BookletEnd = 0, ExamTypeStart = 1, ExamTypeEnd = 1, AnswersStart = 10, FirstLineIsAnswerKey = false };
        var r = Assert.Single(OpticParser.Parse("B2" + "1234" + "ECE " + "DCBA", s).Records);
        Assert.Equal(("1234", "ECE", "B", "2", "DCBA"), (r.StudentNo, r.FullName, r.Booklet, r.ExamType, r.Answers));
    }

    [Fact]
    public void Answers_can_sit_before_other_fields_when_they_have_an_end()
    {
        // Cevaplar 0-3, ad 4-7, numara 8-11: cevaplar satırın başında.
        var s = new OpticFormSettings { AnswersStart = 0, AnswersEnd = 3, NameStart = 4, NameEnd = 7, StudentNoStart = 8, StudentNoEnd = 11, ExamTypeStart = 12, ExamTypeEnd = 12, FirstLineIsAnswerKey = true };
        var p = OpticParser.Parse("ABCD    0000 \n" + "DC A" + "ECE " + "1234" + "V", s);
        Assert.Equal("ABCD", p.AnswerKey);
        var r = Assert.Single(p.Records);
        Assert.Equal(("1234", "ECE", "V", "DC A"), (r.StudentNo, r.FullName, r.ExamType, r.Answers));
        Assert.Equal(0, p.OverflowLines);
        // Alanların sağında işaret: cevap alanı kısa tanımlanmış olabilir, yükleme uyarır.
        Assert.Equal(1, OpticParser.Parse("ABCD    0000 \n" + "DC A" + "ECE " + "1234" + "V" + "  E", s).OverflowLines);
    }

    [Fact]
    public void Decodes_utf8_and_falls_back_to_windows_1254()
    {
        Assert.Equal("ŞEYMA ĞÜLÇİN", OpticParser.Decode(Encoding.UTF8.GetBytes("ŞEYMA ĞÜLÇİN")));

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var ansi = Encoding.GetEncoding(1254).GetBytes("ŞEYMA ĞÜLÇİN");
        Assert.Equal("ŞEYMA ĞÜLÇİN", OpticParser.Decode(ansi));
    }
}

public class ClassListParserTests
{
    static MemoryStream Workbook(Action<IXLWorksheet> fill)
    {
        using var wb = new XLWorkbook();
        fill(wb.AddWorksheet("Liste"));
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void Reads_obis_style_list_with_title_rows_and_split_name_columns()
    {
        using var ms = Workbook(ws =>
        {
            ws.Cell(1, 1).Value = "BIL301 Veri Yapıları Sınıf Listesi";
            ws.Cell(3, 1).Value = "Sıra"; ws.Cell(3, 2).Value = "Öğrenci No"; ws.Cell(3, 3).Value = "Adı"; ws.Cell(3, 4).Value = "Soyadı";
            ws.Cell(4, 1).Value = 1; ws.Cell(4, 2).Value = "202100001"; ws.Cell(4, 3).Value = "Ali"; ws.Cell(4, 4).Value = "Veli";
            ws.Cell(5, 1).Value = 2; ws.Cell(5, 2).Value = 202100002; ws.Cell(5, 3).Value = "Ayşe"; ws.Cell(5, 4).Value = "Kaya";
            ws.Cell(7, 2).Value = "Toplam: 2";
        });

        var list = ClassListParser.Parse(ms);

        Assert.Equal(new[] { new ClassListEntry("202100001", "Ali Veli"), new ClassListEntry("202100002", "Ayşe Kaya") }, list);
    }

    [Fact]
    public void Reads_single_full_name_column()
    {
        using var ms = Workbook(ws =>
        {
            ws.Cell(1, 1).Value = "Numara"; ws.Cell(1, 2).Value = "Ad Soyad";
            ws.Cell(2, 1).Value = "202100005"; ws.Cell(2, 2).Value = "Can Öztürk";
        });
        Assert.Equal(new ClassListEntry("202100005", "Can Öztürk"), Assert.Single(ClassListParser.Parse(ms)));
    }

    [Fact]
    public void Falls_back_to_first_two_columns_without_header()
    {
        using var ms = Workbook(ws =>
        {
            ws.Cell(1, 1).Value = "202100009"; ws.Cell(1, 2).Value = "Zeynep Şahin";
        });
        Assert.Equal(new ClassListEntry("202100009", "Zeynep Şahin"), Assert.Single(ClassListParser.Parse(ms)));
    }
}

public class StudentMatcherTests
{
    static OpticRecord O(string no, string name = "") => new(1, no, name, "A", "1", "");

    [Fact]
    public void Matches_exact_numbers_and_reports_both_sides_of_mismatch()
    {
        var optic = new[] { O("202100001", "ALI VELI"), O("999999999") };
        var list = new[] { new ClassListEntry("202100001", "Ali Veli"), new ClassListEntry("202100002", "Ayşe Kaya") };

        var r = StudentMatcher.Match(optic, list);

        Assert.Contains(r, m => m.Status == MatchStatus.Matched && m.StudentNo == "202100001" && m.FullName == "Ali Veli");
        Assert.Contains(r, m => m.Status == MatchStatus.OnlyInOptic && m.StudentNo == "999999999");
        Assert.Contains(r, m => m.Status == MatchStatus.OnlyInList && m.StudentNo == "202100002" && m.Optic == null);
        Assert.Equal(3, r.Count);
    }

    [Fact]
    public void Only_leading_zeros_merge_automatically_other_differences_wait_for_approval()
    {
        var zero = Assert.Single(StudentMatcher.Match(new[] { O("0202100007") }, new[] { new ClassListEntry("202100007", "Can Öztürk") }));
        Assert.Equal((MatchStatus.FuzzyMatched, "202100007"), (zero.Status, zero.StudentNo));

        var missing = StudentMatcher.Match(new[] { O("02100007") }, new[] { new ClassListEntry("202100007", "Can Öztürk") });
        Assert.Equal(2, missing.Count); // eksik baş hane: birleştirilmez, öneri olur
        Assert.Contains(missing, m => m.Status == MatchStatus.OnlyInOptic);
    }

    [Theory]
    [InlineData("2133110 2", "AHMET MEHMET", "213311042", "1 hane okunamamış, ad soyad aynı")]
    [InlineData("223301027", "İSMAİL HAYTA", "203301027", "tek hane farklı, ad soyad aynı")]
    [InlineData("33301006", "X", "233301006", "baş haneler eksik/fazla")]
    [InlineData("999999999", "Ali Veli", "223301016", "ad soyad aynı")]
    [InlineData("999999999", "Başka Biri", null, null)]
    public void Suggests_single_candidate_with_reason(string no, string name, string? expectedNo, string? reason)
    {
        var list = new[] { ("213311042", "AHMET MEHMET"), ("203301027", "İSMAİL HAYTA"), ("233301006", "Y"), ("223301016", "ALİ VELİ") };
        var s = StudentMatcher.Suggest(no, name, list, x => x.Item1, x => x.Item2);
        Assert.Equal(expectedNo, s?.Candidate.Item1);
        Assert.Equal(reason, s?.Reason);
    }

    [Fact]
    public void No_suggestion_when_two_numbers_are_equally_close()
    {
        var list = new[] { ("203301027", "A"), ("223301028", "B") };
        Assert.Null(StudentMatcher.Suggest("223301027", "C", list, x => x.Item1, x => x.Item2));
    }

    [Fact]
    public void Does_not_fuzzy_match_when_ambiguous()
    {
        var list = new[] { new ClassListEntry("1200007", "A"), new ClassListEntry("2200007", "B") };
        var r = StudentMatcher.Match(new[] { O("200007") }, list);
        Assert.Contains(r, m => m.Status == MatchStatus.OnlyInOptic);
        Assert.Equal(2, r.Count(m => m.Status == MatchStatus.OnlyInList));
    }

    [Theory]
    [InlineData("202100001", "202100001", true)]
    [InlineData("0202100001", "202100001", true)]
    [InlineData("2100001", "202100001", true)]
    [InlineData("0001", "20210001", false)] // çok kısa sonek kabul edilmez
    [InlineData("202100001", "202100002", false)]
    public void SameNumber(string a, string b, bool expected) => Assert.Equal(expected, StudentMatcher.SameNumber(a, b));

    [Theory]
    [InlineData("AHMET YILMAZ", "Ahmet Yılmaz", true)]
    [InlineData("MEHMET OZDEMI", "Mehmet Özdemir", true)]
    [InlineData("AYSE KAYA", "Mehmet Demir", false)]
    [InlineData("", "Mehmet Demir", true)]
    public void NamesAgree(string optic, string list, bool expected) => Assert.Equal(expected, StudentMatcher.NamesAgree(optic, list));
}
