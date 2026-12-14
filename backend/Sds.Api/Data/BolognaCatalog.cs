using System.Text.Json;

namespace Sds.Api.Data;

public record CatalogCourse(string Code, string Name, int Semester, List<string> Outcomes);

/// <summary>
/// Bilgisayar Mühendisliği zorunlu dersleri ve ders öğrenme çıktıları (bologna.selcuk.edu.tr, 2026-10-27).
/// Dosya bir kez okunur; ders koduyla aranır.
/// </summary>
public static class BolognaCatalog
{
    static readonly Lazy<IReadOnlyList<CatalogCourse>> courses = new(() =>
    {
        using var json = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", "bologna-bilgisayar.json"));
        return JsonSerializer.Deserialize<List<CatalogCourse>>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
    });

    public static IReadOnlyList<CatalogCourse> All => courses.Value;

    /// <summary>Dersin Bologna'daki öğrenme çıktıları; ders katalogda yoksa boş liste.</summary>
    public static IReadOnlyList<string> OutcomesFor(string code) =>
        All.FirstOrDefault(c => string.Equals(c.Code, code.Trim(), StringComparison.OrdinalIgnoreCase))?.Outcomes ?? [];

    /// <summary>Dersin Bologna çıktılarından derse henüz eklenmemiş olanlar (boşluk ve büyük/küçük harf farkı yok sayılır).</summary>
    public static List<string> NotYetAdded(string code, IEnumerable<string> courseOutcomes)
    {
        var have = courseOutcomes.Select(Key).ToHashSet();
        return OutcomesFor(code).Where(d => !have.Contains(Key(d))).ToList();
    }

    public static string Key(string description) =>
        string.Join(' ', description.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLower(new System.Globalization.CultureInfo("tr-TR"));
}
