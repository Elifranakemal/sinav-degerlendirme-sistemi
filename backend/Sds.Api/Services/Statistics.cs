namespace Sds.Api.Services;

public record SummaryStats(int Count, decimal Mean, decimal Median, decimal StdDev, decimal Min, decimal Max);

public static class Statistics
{
    public static SummaryStats Summarize(IReadOnlyCollection<decimal> values)
    {
        if (values.Count == 0) return new SummaryStats(0, 0, 0, 0, 0, 0);
        var sorted = values.OrderBy(x => x).ToArray();
        var mean = sorted.Average();
        var mid = sorted.Length / 2;
        var median = sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
        // Sınıfın tamamı ölçüldüğü için popülasyon standart sapması.
        var variance = sorted.Sum(x => (double)((x - mean) * (x - mean))) / sorted.Length;
        return new SummaryStats(sorted.Length, R(mean), R(median), R((decimal)Math.Sqrt(variance)), sorted[0], sorted[^1]);
    }

    /// <summary>Puanları 100'lük ölçeğe çevirip 10'ar puanlık aralıklara sayar (100 son aralığa dahil).</summary>
    public static int[] Histogram(IEnumerable<decimal> scores, decimal maxScore, int buckets = 10)
    {
        var counts = new int[buckets];
        if (maxScore <= 0) return counts;
        foreach (var s in scores)
        {
            var pct = s / maxScore * 100;
            var i = (int)Math.Floor(pct / (100m / buckets));
            counts[Math.Clamp(i, 0, buckets - 1)]++;
        }
        return counts;
    }

    /// <summary>Madde analizi için en az öğrenci (kitapçık başına); altında ayırt edicilik ve alfa güvenilir değil, gösterilmez.</summary>
    public const int MinItemAnalysisCount = 30;

    /// <summary>Pearson korelasyonu; değişkenlerden biri sabitse (herkes aynı puanı aldıysa) tanımsız: null.</summary>
    public static double? Correlation(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        double ma = a.Average(), mb = b.Average(), sab = 0, saa = 0, sbb = 0;
        for (var i = 0; i < a.Count; i++)
        {
            double da = a[i] - ma, db = b[i] - mb;
            sab += da * db;
            saa += da * da;
            sbb += db * db;
        }
        return saa == 0 || sbb == 0 ? null : sab / Math.Sqrt(saa * sbb);
    }

    /// <summary>Cronbach alfa: k/(k-1) · (1 − Σ var(madde) / var(toplam)). rows[öğrenci][madde]; en az 2 madde, toplam varyansı 0 ise null.</summary>
    public static double? CronbachAlpha(IReadOnlyList<double[]> rows)
    {
        var k = rows.Count == 0 ? 0 : rows[0].Length;
        if (k < 2) return null;
        static double Var(IEnumerable<double> xs) { var l = xs.ToList(); var m = l.Average(); return l.Sum(x => (x - m) * (x - m)) / l.Count; }
        var totalVar = Var(rows.Select(r => r.Sum()));
        if (totalVar == 0) return null;
        var itemVar = Enumerable.Range(0, k).Sum(j => Var(rows.Select(r => r[j])));
        return k / (k - 1.0) * (1 - itemVar / totalVar);
    }

    /// <summary>
    /// İki değerlendiricinin evet/hayır kararları için Cohen kappa: (po − pe) / (1 − pe).
    /// İkisi de hep aynı sınıfı seçtiyse (pe = 1) tanımsız: null.
    /// </summary>
    public static double? CohenKappa(IReadOnlyCollection<(bool A, bool B)> pairs)
    {
        if (pairs.Count == 0) return null;
        double n = pairs.Count, both = pairs.Count(p => p.A && p.B), none = pairs.Count(p => !p.A && !p.B);
        double a = pairs.Count(p => p.A), b = pairs.Count(p => p.B);
        var po = (both + none) / n;
        var pe = (a * b + (n - a) * (n - b)) / (n * n);
        return pe >= 1 ? null : (po - pe) / (1 - pe);
    }

    public static decimal Percent(decimal part, decimal whole) => whole <= 0 ? 0 : R(part / whole * 100);

    public static decimal R(decimal x) => Math.Round(x, 2, MidpointRounding.AwayFromZero);
}

public static class LetterGrades
{
    public record Band(string Letter, decimal Min);

    /// <summary>Şartlı geçer notlar: öğrencinin dönem ortalaması 4 üzerinden 2,5 ve üstüyse geçer (ortalama bu sistemde yok).</summary>
    public static readonly HashSet<string> ConditionalLetters = ["DC", "DD"];

    public static List<Band> ParseScale(string scale) =>
        scale.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split(':'))
            .Select(p => new Band(p[0].Trim(), decimal.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture)))
            .OrderByDescending(b => b.Min)
            .ToList();

    public static string FormatScale(IEnumerable<Band> bands) =>
        string.Join(',', bands.OrderByDescending(b => b.Min).Select(b => $"{b.Letter}:{b.Min.ToString(System.Globalization.CultureInfo.InvariantCulture)}"));

    public static string LetterFor(decimal score, IReadOnlyList<Band> bands) =>
        bands.FirstOrDefault(b => score >= b.Min)?.Letter ?? bands.LastOrDefault()?.Letter ?? "";
}
