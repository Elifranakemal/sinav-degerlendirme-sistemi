using Sds.Api.Domain;

namespace Sds.Api.Services;

public static class Scoring
{
    /// <summary>İptal edilen soru: herkes doğru sayılır.</summary>
    public const string CancelledMark = "*";

    /// <summary>Optik formdaki geçerli şıklar; başka bir harf (ör. "F") geçersiz işarettir ve yanlış sayılır.</summary>
    public const string Options = "ABCDE";

    public static string[] ParseKey(string answers) =>
        answers.Length == 0 ? Array.Empty<string>() : answers.Split(',').Select(x => x.Trim().ToUpperInvariant()).ToArray();

    public static string FormatKey(IEnumerable<string> key) => string.Join(',', key.Select(x => x.Trim().ToUpperInvariant()));

    /// <summary>Öğrencinin i. sorudaki işaretlemesi; satır kısaysa boş sayılır.</summary>
    public static char AnswerAt(string answers, int index) =>
        index < answers.Length ? char.ToUpperInvariant(answers[index]) : ' ';

    public static bool IsCorrect(char answer, string keyEntry) =>
        keyEntry == CancelledMark || (char.IsLetter(answer) && keyEntry.Contains(answer));

    /// <summary>Bir kitapçığın anahtarı ve sorularıyla soru bazlı puanlar (soru no -> puan).</summary>
    public static Dictionary<int, decimal> ScoreMultipleChoice(string answers, AnswerKey? key, IEnumerable<ExamQuestion> questions)
    {
        var entries = key is null ? Array.Empty<string>() : ParseKey(key.Answers);
        var scores = new Dictionary<int, decimal>();
        // Soru listesi yalnız çoktan seçmeli sorulardır; optikteki sırası listedeki sırasıdır (klasik sorular araya girebilir).
        foreach (var (q, i) in questions.OrderBy(q => q.No).Select((q, i) => (q, i)))
        {
            var correct = i < entries.Length && IsCorrect(AnswerAt(answers, i), entries[i]);
            scores[q.No] = correct ? q.Points : 0;
        }
        return scores;
    }

    /// <summary>
    /// Optikten gelen her öğrenciyi kendi kitapçığının anahtarıyla yeniden puanlar. Karmada elle girilen klasik soru puanları
    /// korunur (artık olmayan ya da yeni puanı aşan klasik soru puanı düşer); açık uçlu sınava dokunmaz.
    /// </summary>
    public static void Rescore(Exam e)
    {
        if (!e.HasOptic) return;
        foreach (var s in e.Students)
        {
            var booklet = e.BookletOf(s);
            var open = e.OpenQuestionsOf(booklet).ToDictionary(q => q.No, q => q.Points);
            s.QuestionScores.RemoveAll(q => !open.TryGetValue(q.QuestionNo, out var max) || q.Score > max);
            if (s.InOptic)
            {
                var scores = ScoreMultipleChoice(s.RawAnswers, e.AnswerKeys.FirstOrDefault(k => k.Booklet == booklet), e.McQuestionsOf(booklet));
                s.QuestionScores.AddRange(scores.Select(kv => new QuestionScore { QuestionNo = kv.Key, Score = kv.Value }));
            }
            s.RawScore = s.QuestionScores.Sum(q => q.Score);
        }
    }

    /// <summary>Toplamı sorulara eşit dağıtır; yuvarlama artığı son soruya eklenir.</summary>
    public static decimal[] DistributePoints(decimal maxScore, int questionCount)
    {
        if (questionCount <= 0) return Array.Empty<decimal>();
        var each = Math.Round(maxScore / questionCount, 2, MidpointRounding.ToZero);
        var points = Enumerable.Repeat(each, questionCount).ToArray();
        points[^1] += maxScore - each * questionCount;
        return points;
    }
}
