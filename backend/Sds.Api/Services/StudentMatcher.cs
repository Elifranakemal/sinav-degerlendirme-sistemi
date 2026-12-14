namespace Sds.Api.Services;

public enum MatchStatus
{
    /// <summary>Optikte ve listede var.</summary>
    Matched,
    /// <summary>Numara farklı yazılmış ama tek adayla eşleşti (örn. baştaki hane eksik).</summary>
    FuzzyMatched,
    /// <summary>Optikte var, listede karşılığı yok — numara hatalı kodlanmış olabilir.</summary>
    OnlyInOptic,
    /// <summary>Listede var, optikte yok — sınava girmemiş.</summary>
    OnlyInList,
}

public record MatchedStudent(MatchStatus Status, string StudentNo, string FullName, OpticRecord? Optic);

public static class StudentMatcher
{
    const int MinSuffixLength = 5;

    public static List<MatchedStudent> Match(IReadOnlyList<OpticRecord> optic, IReadOnlyList<ClassListEntry> list)
    {
        var result = new List<MatchedStudent>();
        var remaining = list
            .GroupBy(x => x.StudentNo)
            .ToDictionary(g => g.Key, g => g.First());
        var unmatched = new List<OpticRecord>();

        foreach (var o in optic)
        {
            if (remaining.Remove(o.StudentNo, out var exact))
                result.Add(new MatchedStudent(MatchStatus.Matched, exact.StudentNo, Pick(exact.FullName, o.FullName), o));
            else
                unmatched.Add(o);
        }

        // Yalnız baştaki sıfırları farklı olan aynı numaradır; diğer benzerlikler (okunamayan/farklı hane, eksik hane) birleştirilmez,
        // Veri Eşleştirme'de öneri olarak gösterilir ve hoca onaylar (yönerge: şüpheli eşleşmeler onaysız birleştirilmez).
        foreach (var o in unmatched)
        {
            var candidates = remaining.Values.Where(l => o.StudentNo.TrimStart('0') is { Length: > 0 } n && l.StudentNo.TrimStart('0') == n).ToList();
            if (candidates.Count == 1)
            {
                var c = candidates[0];
                remaining.Remove(c.StudentNo);
                result.Add(new MatchedStudent(MatchStatus.FuzzyMatched, c.StudentNo, Pick(c.FullName, o.FullName), o));
            }
            else
            {
                result.Add(new MatchedStudent(MatchStatus.OnlyInOptic, o.StudentNo, o.FullName, o));
            }
        }

        result.AddRange(remaining.Values.Select(l => new MatchedStudent(MatchStatus.OnlyInList, l.StudentNo, l.FullName, null)));
        return result;
    }

    /// <summary>Baştaki sıfırlar ya da eksik/fazla baş haneler dışında aynı numara mı?</summary>
    public static bool SameNumber(string a, string b)
    {
        a = a.TrimStart('0');
        b = b.TrimStart('0');
        if (a == b) return a.Length > 0;
        var (shorter, longer) = a.Length <= b.Length ? (a, b) : (b, a);
        return shorter.Length >= MinSuffixLength && longer.EndsWith(shorter, StringComparison.Ordinal);
    }

    /// <summary>
    /// Listede bulunamayan optik numarası için tek aday ve gerekçesi: okunamayan hane (boşluk/işaret), tek farklı hane,
    /// eksik/fazla baş hane ya da aynı ad soyad. Birden çok aday kalırsa (ad da ayırt etmiyorsa) öneri yoktur.
    /// </summary>
    public static (T Candidate, string Reason)? Suggest<T>(string no, string name, IEnumerable<T> list, Func<T, string> listNo, Func<T, string> listName)
    {
        var scored = list.Select(c => (c, Reasons: NumberReasons(no, listNo(c)), SameName: Norm(name) is { Length: > 0 } n && Norm(listName(c)) == n)).ToList();
        var byNumber = scored.Where(x => x.Reasons.Count > 0).ToList();
        var pool = byNumber.Count > 1 ? byNumber.Where(x => x.SameName).ToList() : byNumber.Count == 1 ? byNumber : scored.Where(x => x.SameName).ToList();
        if (pool.Count != 1) return null;
        var pick = pool[0];
        var reasons = pick.Reasons.Concat(pick.SameName ? ["ad soyad aynı"] : Array.Empty<string>());
        return (pick.c, string.Join(", ", reasons));
    }

    static List<string> NumberReasons(string optic, string listNo)
    {
        var r = new List<string>();
        if (optic.Length == listNo.Length)
        {
            var unreadable = optic.Where((ch, i) => !char.IsDigit(ch)).Count();
            var differ = optic.Where((ch, i) => char.IsDigit(ch) && ch != listNo[i]).Count();
            if (unreadable > 0 && differ == 0) r.Add($"{unreadable} hane okunamamış");
            else if (unreadable == 0 && differ == 1) r.Add("tek hane farklı");
        }
        else if (SameNumber(optic, listNo)) r.Add("baş haneler eksik/fazla");
        return r;
    }

    /// <summary>Optik adı (kısalmış/ASCII olabilir) liste adıyla aynı kişiye benziyor mu: en az bir ad parçası ortak ya da biri diğerinin başı.</summary>
    public static bool NamesAgree(string opticName, string listName)
    {
        static string[] Tokens(string s) => Fold(s).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var (a, b) = (Tokens(opticName), Tokens(listName));
        return a.Length == 0 || b.Length == 0 || a.Any(x => x.Length >= 3 && b.Any(y => y.StartsWith(x) || x.StartsWith(y)));
    }

    static string Fold(string s) => Norm(s).Replace('İ', 'I').Replace('Ş', 'S').Replace('Ğ', 'G').Replace('Ü', 'U').Replace('Ö', 'O').Replace('Ç', 'C');

    static string Norm(string s) => string.Join(' ', s.ToUpper(new System.Globalization.CultureInfo("tr-TR")).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    static string Pick(string listName, string opticName) => string.IsNullOrWhiteSpace(listName) ? opticName : listName;
}
