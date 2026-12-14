using System.Text.RegularExpressions;

namespace Sds.Api.Services;

/// <summary>Optik formdaki "ek alan"ın hazır türü: adı, kaç sütun olabileceği, değerin biçimi ve kimlik bilgisi sayılıp sayılmadığı.</summary>
/// <param name="Pattern">Okunan değerin uyması gereken düzenli ifade (arayüzde de aynısı kullanılır).</param>
/// <param name="Identity">Kimlik bilgisi sayılır: "Kimlikleri gizle" raporlarında maskelenir.</param>
public record ExtraKind(string Key, string Label, int MinLength, int MaxLength, string Pattern, string Hint, string[] Samples, bool Identity);

/// <summary>
/// Ek alan için tanımlı türler. Hoca serbest bir alan ekleyip biçimini tahmin etmesin diye ad, sütun sayısı ve değer biçimi burada belli;
/// uymayan değerler yüklemede uyarı verir. Türü seçilmeyen ("serbest") ek alan kimlik sayılır, yani gizli raporlarda maskelenir.
/// </summary>
public static class OpticExtraKinds
{
    const string Chars = "0-9A-Za-zÇĞİÖŞÜçğıöşü";

    public static readonly IReadOnlyList<ExtraKind> All =
    [
        new("kimlik", "Kimlik No", 11, 11, @"^\d{11}$", "11 haneli rakam (T.C. kimlik no)", ["12345678901", "10987654321", "11223344556"], true),
        new("salon", "Salon", 1, 6, $@"^[{Chars}\-]{{1,6}}$", "en çok 6 harf/rakam (ör. A101)", ["A101", "B203", "A101"], false),
        new("sira", "Sıra No", 1, 4, @"^\d{1,4}$", "en çok 4 haneli rakam (ör. 17)", ["17", "18", "19"], false),
        new("grup", "Grup / Şube", 1, 3, $@"^[{Chars}]{{1,3}}$", "en çok 3 harf/rakam (ör. A, B1)", ["A", "B", "A"], false),
        new("derskodu", "Ders Kodu", 7, 7, @"^\d{7}$", "7 haneli rakam (ör. 3301651)", ["3301651", "3301651", "3301652"], false),
    ];

    public static ExtraKind? Find(string? key) => All.FirstOrDefault(k => k.Key == key);

    public static bool Valid(ExtraKind k, string value) => Regex.IsMatch(value, k.Pattern);
}
