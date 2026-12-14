using System.Globalization;
using ClosedXML.Excel;

namespace Sds.Api.Services;

public record ClassListEntry(string StudentNo, string FullName);

/// <summary>
/// OBİS'ten alınan .xlsx sınıf listesini okur. Başlık satırı ilk 15 satırda aranır:
/// "No/Numara" sütunu zorunlu; ad için "Ad Soyad" tek sütun ya da "Adı" + "Soyadı" ikilisi.
/// Başlık bulunamazsa 1. sütun numara, 2. sütun ad soyad kabul edilir.
/// </summary>
public static class ClassListParser
{
    static readonly CultureInfo Tr = new("tr-TR");

    public static List<ClassListEntry> Parse(Stream xlsx)
    {
        using var wb = new XLWorkbook(xlsx);
        var ws = wb.Worksheets.First();
        var lastRow = ws.LastRowUsed()?.RowNumber() ?? 0;
        var lastCol = ws.LastColumnUsed()?.ColumnNumber() ?? 0;

        int headerRow = 0, noCol = 1, nameCol = 2, surnameCol = 0;
        for (var r = 1; r <= Math.Min(15, lastRow) && headerRow == 0; r++)
        {
            int n = 0, full = 0, first = 0, last = 0;
            for (var c = 1; c <= lastCol; c++)
            {
                var h = Norm(ws.Cell(r, c).GetString());
                if (h.Length == 0) continue;
                if (n == 0 && (h.Contains("numara") || h == "no" || h.EndsWith(" no") || h.Contains("öğrenci no"))) n = c;
                else if (h.Replace(" ", "").Replace("-", "").Contains("adsoyad") || h.Contains("isim soyisim")) full = c;
                else if (h.Contains("soyad") || h == "soyisim") last = c;
                else if (h.Split(' ').Contains("ad") || h == "isim") first = c;
            }
            if (n > 0 && (full > 0 || first > 0))
            {
                headerRow = r;
                noCol = n;
                nameCol = full > 0 ? full : first;
                surnameCol = full > 0 ? 0 : last;
            }
        }

        var list = new List<ClassListEntry>();
        for (var r = headerRow + 1; r <= lastRow; r++)
        {
            var no = ws.Cell(r, noCol).GetString().Trim();
            // "Toplam: 25" gibi alt bilgi satırlarını atla: numara boşluksuz ve en az 3 rakam içermeli.
            if (no.Length == 0 || no.Contains(' ') || no.Count(char.IsDigit) < 3) continue;
            var name = ws.Cell(r, nameCol).GetString().Trim();
            if (surnameCol > 0) name = $"{name} {ws.Cell(r, surnameCol).GetString().Trim()}".Trim();
            list.Add(new ClassListEntry(no, name));
        }
        return list;
    }

    static string Norm(string s) => s.Trim().ToLower(Tr).Replace(".", "").Replace("ı", "i").Replace("i̇", "i")
        .Replace("adi", "ad").Replace("soyadi", "soyad").Replace("numarasi", "numara");
}
