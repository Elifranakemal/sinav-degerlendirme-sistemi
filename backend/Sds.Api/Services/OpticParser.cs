using System.Text;
using Sds.Api.Domain;

namespace Sds.Api.Services;

public record OpticRecord(int Line, string StudentNo, string FullName, string Booklet, string ExamType, string Answers, string Extra = "");

/// <param name="AnswerKey">Cevap anahtarı satırındaki işaretlemeler; dosyada anahtar yoksa null.</param>
/// <param name="AnswerKeyLine">Anahtar satırının numarası (1 tabanlı).</param>
public record OpticParseResult(string? AnswerKey, int? AnswerKeyLine, List<OpticRecord> Records)
{
    /// <summary>Tanımlı alanların sağında işaret bulunan öğrenci satırı sayısı: cevap alanı formdaki soru sayısından kısa olabilir.</summary>
    public int OverflowLines { get; init; }

    /// <summary>Kitapçık → anahtar. Anahtar satırı kitapçık belirtmiyorsa (ilk satır / "CEVAP ANAHTARI") anahtarı "".</summary>
    public Dictionary<string, string> Keys { get; init; } = new();
}

/// <summary>
/// Optik okuyucunun ürettiği sabit genişlikli .txt dosyasını, admin panelindeki
/// <see cref="OpticFormSettings"/> sütun aralıklarına göre ayrıştırır.
/// </summary>
public static class OpticParser
{
    static OpticParser() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>Önce katı UTF-8 dener; geçersiz bayt varsa Türkçe Windows kod sayfasına (1254) düşer.</summary>
    public static string Decode(byte[] bytes)
    {
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(bytes).TrimStart('﻿');
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1254).GetString(bytes);
        }
    }

    public static OpticParseResult Parse(string text, OpticFormSettings s)
    {
        var records = new List<OpticRecord>();
        var keys = new Dictionary<string, string>();
        string? key = null;
        int? keyLine = null;
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var firstContentLine = true;
        var overflow = 0;
        // Satırdaki son tanımlı sütun; cevaplar satır sonuna kadar okunuyorsa (eski kayıt) taşma olmaz.
        var lastColumn = s.AnswersEnd < 0 ? int.MaxValue
            : new[] { s.AnswersEnd, s.StudentNoEnd, s.NameEnd, s.ExamTypeEnd, s.BookletEnd, s.ExtraEnd }.Max();
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;

            var answers = (s.AnswersEnd >= 0 ? Slice(line, s.AnswersStart, s.AnswersEnd) : s.AnswersStart < line.Length ? line[s.AnswersStart..] : "").TrimEnd();
            var no = Slice(line, s.StudentNoStart, s.StudentNoEnd).Trim();
            var booklet = Slice(line, s.BookletStart, s.BookletEnd).Trim().ToUpperInvariant();
            // Anahtar: şablondaki anahtar numarasıyla gelen her satır (kitapçık başına), ya da ayara göre ilk satır / "CEVAP ANAHTARI" yazan satır.
            var keyByNo = !string.IsNullOrEmpty(s.AnswerKeyStudentNo) && no == s.AnswerKeyStudentNo;
            if (keyByNo || (key is null && ((s.FirstLineIsAnswerKey && firstContentLine) || IsAnswerKeyLabel(line))))
            {
                keys.TryAdd(keyByNo ? booklet : "", answers);
                key ??= answers;
                keyLine ??= i + 1;
                firstContentLine = false;
                continue;
            }
            firstContentLine = false;
            if (no.Length == 0) continue;

            records.Add(new OpticRecord(
                Line: i + 1,
                StudentNo: no,
                FullName: NormalizeSpaces(Slice(line, s.NameStart, s.NameEnd)),
                Booklet: booklet,
                ExamType: Slice(line, s.ExamTypeStart, s.ExamTypeEnd).Trim().ToUpperInvariant(),
                Answers: answers,
                Extra: Slice(line, s.ExtraStart, s.ExtraEnd).Trim()));
            if (lastColumn < line.Length - 1 && !string.IsNullOrWhiteSpace(line[(lastColumn + 1)..])) overflow++;
        }
        return new OpticParseResult(key, keyLine, records) { Keys = keys, OverflowLines = overflow };
    }

    /// <summary>
    /// Dosyayı her şablonla okur, numaraları bilinen öğrencilerle (sınıf listesi) en çok eşleşen şablonu seçer;
    /// eşitlikte aktif format, sonra rakamdan oluşan numara sayısı, sonra şablon sırası belirler.
    /// </summary>
    public static (OpticFormSettings Template, OpticParseResult Result) ParseBest(string text, IReadOnlyList<OpticFormSettings> templates, IReadOnlySet<string> knownNos) =>
        templates.Select(t => (Template: t, Result: Parse(text, t)))
            .OrderByDescending(x => x.Result.Records.Count(r => knownNos.Contains(r.StudentNo)))
            .ThenByDescending(x => x.Result.Records.Count(r => ParseExamType(r.ExamType) is not null)) // sınav türü sütunu V/F/B okunan şablon doğru düzendir
            .ThenByDescending(x => x.Template.IsActive) // okumalar eşitse aktif format
            .ThenByDescending(x => x.Template.IsActive && x.Template.FacultyId != null) // fakültenin aktifi ortak aktiften önce
            .ThenByDescending(x => x.Result.Records.Count(r => r.StudentNo.All(char.IsDigit)))
            .ThenBy(x => x.Template.Id)
            .First();

    /// <summary>Optikteki sınav türü kodu: V/F/B (ya da 1/2/3).</summary>
    public static ExamType? ParseExamType(string code) => code switch
    {
        "V" or "1" => ExamType.Midterm,
        "F" or "2" => ExamType.Final,
        "B" or "3" => ExamType.Makeup,
        _ => null,
    };

    static bool IsAnswerKeyLabel(string line) =>
        line.TrimStart().StartsWith("CEVAP ANAHTAR", StringComparison.OrdinalIgnoreCase);

    static string Slice(string line, int start, int endInclusive)
    {
        if (start < 0 || start >= line.Length || endInclusive < start) return "";
        var end = Math.Min(endInclusive, line.Length - 1);
        return line.Substring(start, end - start + 1);
    }

    static string NormalizeSpaces(string s) => string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));
}

