using Sds.Api.Domain;
using Sds.Api.Services;

namespace Sds.Tests;

public class ScoringTests
{
    static List<ExamQuestion> Questions(string booklet, params decimal[] points) =>
        points.Select((p, i) => new ExamQuestion { Booklet = booklet, No = i + 1, Points = p }).ToList();

    [Fact]
    public void Scores_against_key_counting_blank_double_and_invalid_marks_wrong()
    {
        var key = new AnswerKey { Booklet = "A", Answers = "A,B,C,D" };
        var qs = Questions("A", 25, 25, 25, 25);

        Assert.Equal(100, Scoring.ScoreMultipleChoice("abcd", key, qs).Values.Sum());
        // Boş (' '), çift işaret ('*'), geçersiz harf ('F') ve eksik satır sonu yanlış sayılır.
        var s = Scoring.ScoreMultipleChoice("A *F", key, qs);
        Assert.Equal(new Dictionary<int, decimal> { [1] = 25, [2] = 0, [3] = 0, [4] = 0 }, s);
        Assert.All(Scoring.ScoreMultipleChoice("AB", null, qs).Values, v => Assert.Equal(0, v));
    }

    [Fact]
    public void Cancelled_question_and_multiple_correct_options()
    {
        var key = new AnswerKey { Booklet = "A", Answers = "*,BC" };
        var qs = Questions("A", 50, 50);

        Assert.Equal(100, Scoring.ScoreMultipleChoice(" C", key, qs).Values.Sum());
        Assert.Equal(100, Scoring.ScoreMultipleChoice("EB", key, qs).Values.Sum());
        Assert.Equal(50, Scoring.ScoreMultipleChoice("ED", key, qs).Values.Sum());
    }

    [Fact]
    public void Rescore_uses_each_students_own_booklet_questions_and_key()
    {
        // A: 2 soru (50'şer), B: 4 soru (25'er) — kitapçıkların soruları ve sayıları farklı olabilir.
        var exam = new Exam { Format = ExamFormat.MultipleChoice };
        exam.Questions.AddRange(Questions("A", 50, 50));
        exam.Questions.AddRange(Questions("B", 25, 25, 25, 25));
        exam.AnswerKeys.Add(new AnswerKey { Booklet = "A", Answers = "A,B" });
        exam.AnswerKeys.Add(new AnswerKey { Booklet = "B", Answers = "D,C,B,A" });
        var a = new ExamStudent { Exam = exam, Booklet = "A", RawAnswers = "AX", InOptic = true };
        var b = new ExamStudent { Exam = exam, Booklet = "B", RawAnswers = "DCBE", InOptic = true };
        var unknown = new ExamStudent { Exam = exam, Booklet = "", RawAnswers = "AB", InOptic = true };
        var absent = new ExamStudent { Exam = exam, Booklet = "", InClassList = true };
        exam.Students.AddRange(new[] { a, b, unknown, absent });

        Scoring.Rescore(exam);

        Assert.Equal(50, a.RawScore);
        Assert.Equal(new[] { 1, 2 }, a.QuestionScores.Select(q => q.QuestionNo));
        Assert.Equal(75, b.RawScore);
        Assert.Equal(4, b.QuestionScores.Count);
        Assert.Equal(100, unknown.RawScore); // kitapçığı bilinmeyen ilk kitapçıkla (A) puanlanır
        Assert.Equal(0, absent.RawScore);
        Assert.Empty(absent.QuestionScores);
    }

    [Theory]
    [InlineData(100, 3)]
    [InlineData(100, 25)]
    [InlineData(70, 6)]
    public void DistributePoints_sums_to_max(decimal max, int n)
    {
        var p = Scoring.DistributePoints(max, n);
        Assert.Equal(n, p.Length);
        Assert.Equal(max, p.Sum());
    }
    [Fact]
    public void Multiple_correct_key_accepts_each_listed_option_but_not_others_or_double_marks()
    {
        var key = new AnswerKey { Booklet = "A", Answers = "AC,B" };
        var qs = Questions("A", 50, 50);

        Assert.Equal(100, Scoring.ScoreMultipleChoice("AB", key, qs).Values.Sum());
        Assert.Equal(100, Scoring.ScoreMultipleChoice("CB", key, qs).Values.Sum());
        Assert.Equal(50, Scoring.ScoreMultipleChoice("BB", key, qs).Values.Sum()); // B, 1. soruda doğru değil
        Assert.Equal(0, Scoring.ScoreMultipleChoice("*", key, qs).Values.Sum()); // çift işaret yanlış
        Assert.Equal(0, Scoring.ScoreMultipleChoice("  ", key, qs).Values.Sum()); // boş yanlış
    }
}

public class StatisticsTests
{
    [Fact]
    public void Correlation_and_cronbach_alpha_match_hand_computation()
    {
        Assert.Equal(1, Statistics.Correlation([1, 2, 3], [2, 4, 6])!.Value, 10);
        Assert.Equal(-1, Statistics.Correlation([1, 2, 3], [3, 2, 1])!.Value, 10);
        Assert.Null(Statistics.Correlation([1, 2, 3], [5, 5, 5])); // herkes aynı puan: tanımsız
        // Maddeler birebir aynı: Σvar = 4/3, var(toplam) = 8/3 -> α = 2·(1 − 1/2) = 1
        Assert.Equal(1, Statistics.CronbachAlpha([[1, 1], [2, 2], [3, 3]])!.Value, 10);
        // Ters yönlü maddeler: Σvar = 4/3, var(toplam) = 2/3 -> α = 2·(1 − 2) = −2
        Assert.Equal(-2, Statistics.CronbachAlpha([[1, 3], [2, 1], [3, 2]])!.Value, 10);
        Assert.Null(Statistics.CronbachAlpha([[1], [2]])); // tek madde
    }

    [Fact]
    public void Cohen_kappa_matches_hand_computation()
    {
        // n11=1, n10=2, n01=1, n00=0: po = 0,25; pe = (3·2 + 1·2)/16 = 0,5 -> κ = −0,5
        Assert.Equal(-0.5, Statistics.CohenKappa([(true, true), (true, false), (true, false), (false, true)])!.Value, 10);
        Assert.Equal(1, Statistics.CohenKappa([(true, true), (false, false)])!.Value, 10);
        Assert.Null(Statistics.CohenKappa([(true, true), (true, true)])); // hep aynı sınıf: tanımsız
        Assert.Null(Statistics.CohenKappa([]));
    }

    [Fact]
    public void Summarize_matches_hand_computation()
    {
        var s = Statistics.Summarize(new decimal[] { 24, 0, 12, 0, 8 });
        Assert.Equal(5, s.Count);
        Assert.Equal(8.8m, s.Mean);
        Assert.Equal(8m, s.Median);
        Assert.Equal(0m, s.Min);
        Assert.Equal(24m, s.Max);
        Assert.Equal(8.91m, s.StdDev); // sqrt(79.36)
    }

    [Fact]
    public void Histogram_scales_to_max_score_and_puts_full_marks_in_last_bin()
    {
        var h = Statistics.Histogram(new decimal[] { 0, 9.9m, 10, 50, 100 }, 100);
        Assert.Equal(new[] { 2, 1, 0, 0, 0, 1, 0, 0, 0, 1 }, h);
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 1, 0, 0, 0, 1 }, Statistics.Histogram(new decimal[] { 25, 50 }, 50));
    }

    [Fact]
    public void Letter_grades_from_scale()
    {
        var bands = LetterGrades.ParseScale("FF:0,AA:90,BA:80,BB:75,CB:70,CC:60,DC:50");
        Assert.Equal("AA", LetterGrades.LetterFor(90, bands));
        Assert.Equal("BA", LetterGrades.LetterFor(89.99m, bands));
        Assert.Equal("DC", LetterGrades.LetterFor(50, bands));
        Assert.Equal("FF", LetterGrades.LetterFor(49.5m, bands));
        Assert.Equal("AA:90,BA:80,BB:75,CB:70,CC:60,DC:50,FF:0", LetterGrades.FormatScale(bands));
    }
}
