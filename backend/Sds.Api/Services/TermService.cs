using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sds.Api.Data;
using Sds.Api.Domain;
using Sds.Api.Dtos;

namespace Sds.Api.Services;

/// <summary>
/// Akademik dönemler (yıl + güz/bahar): admin kapatır, yeniden açar, arşivler. Kapanışta notlandırma kuralı döneme dondurulur;
/// raporlar ve dönem değerlendirmesi dersin dönemine ait kuralı <see cref="GradingForAsync"/> ile alır.
/// </summary>
public class TermService(AppDbContext db, AccessService access, AuditService audit)
{
    List<GradingSettings>? live;

    /// <summary>
    /// Dersin dönemine ve fakültesine geçerli notlandırma kuralı: dönem kapalı/arşivse dondurulan, açıksa güncel kural;
    /// fakültenin kendi kuralı yoksa genel kural.
    /// </summary>
    public async Task<GradingSettings> GradingForAsync(Course c)
    {
        var lookup = await access.TermsAsync();
        var rules = lookup.Find(c.AcademicYear, c.Season, c.DepartmentId) is { GradingJson: { } json }
            ? Snapshot(json)
            : live ??= await db.GradingSettings.AsNoTracking().ToListAsync();
        return Pick(rules, lookup.FacultyOf.GetValueOrDefault(c.DepartmentId), c.AcademicYear, c.Season);
    }

    /// <summary>
    /// Verilen dönemde geçerli sürüm: fakültenin, yürürlük dönemi bu dönemi aşmayan en yeni sürümü; yoksa genel kuralın aynı biçimde seçilen sürümü.
    /// Böylece sonradan yazılan sürüm yalnız yürürlük döneminden itibaren uygulanır, önceki dönemlerin sonuçları kendiliğinden değişmez.
    /// </summary>
    public static GradingSettings Pick(List<GradingSettings> rules, int? fid, string year, TermSeason season)
    {
        GradingSettings? Latest(int? f) => rules.Where(g => g.FacultyId == f
                && (g.EffectiveYear is null || string.CompareOrdinal(g.EffectiveYear, year) is var cmp && (cmp < 0 || cmp == 0 && g.EffectiveSeason <= season)))
            .OrderBy(g => g.EffectiveYear ?? "").ThenBy(g => g.EffectiveSeason ?? 0).ThenBy(g => g.Id).LastOrDefault();
        // shortcut: fakültenin ilk sürümü sonraki bir dönemdeyse önceki dönemler genel kurala düşer; sorun olursa fakülte sürümü genel sürümden kopyalanır (Save zaten öyle yapıyor)
        return Latest(fid) ?? Latest(null) ?? rules.Where(g => g.FacultyId == null).OrderBy(g => g.Id).First();
    }

    /// <summary>Kapanışta dondurulan kurallar: tüm fakültelerinki (liste). Fakülte bazına geçmeden önce kapanan dönemde tek kural (nesne).</summary>
    static List<GradingSettings> Snapshot(string json) => json.TrimStart().StartsWith('[')
        ? JsonSerializer.Deserialize<List<GradingSettings>>(json)!
        : [JsonSerializer.Deserialize<GradingSettings>(json)!]; // eski kayıtta FacultyId yok: genel kural

    /// <summary>
    /// Yönerge: dekanlık kendi fakültesinin güz/bahar dönemlerini kapatır ve arşivler; admin bir fakülteyi ya da tüm fakülteleri
    /// (<paramref name="facultyId"/> null) yönetir. Gösterilen durum fakültenin geçerli durumudur (kendi kaydı, yoksa genel kayıt).
    /// </summary>
    public async Task<List<TermDto>> ListAsync(int? facultyId = null)
    {
        var fid = await ScopeAsync(facultyId);
        var terms = await db.AcademicTerms.ToListAsync();
        var counts = await db.Courses.Where(c => fid == null || c.Department.FacultyId == fid).GroupBy(c => new { c.AcademicYear, c.Season })
            .Select(g => new { g.Key.AcademicYear, g.Key.Season, Count = g.Count() }).ToListAsync();
        var keys = counts.Select(c => (c.AcademicYear, c.Season))
            .Concat(terms.Where(t => t.FacultyId == null || t.FacultyId == fid).Select(t => (t.AcademicYear, t.Season)))
            .Append((CourseService.CurrentAcademicYear(), TermSeason.Fall))
            .Append((CourseService.CurrentAcademicYear(), TermSeason.Spring))
            .Distinct();
        var results = await ResultsAsync(fid);
        return keys.OrderByDescending(k => k.Item1).ThenByDescending(k => k.Item2).Select(k =>
        {
            var t = Effective(terms, k.Item1, k.Item2, fid);
            var r = results.Where(x => x.Year == k.Item1 && x.Season == k.Item2).ToList();
            return new TermDto(k.Item1, k.Item2, t?.Status ?? TermStatus.Open,
                counts.FirstOrDefault(c => c.AcademicYear == k.Item1 && c.Season == k.Item2)?.Count ?? 0,
                t?.ClosedAt, t?.ArchivedAt, t?.GradingJson is { } json ? Describe(Snapshot(json)) : null, fid,
                r.Select(x => x.StudentNo).Distinct().Count(),
                r.Count > 0 ? Statistics.R(r.Average(x => x.Score)) : null,
                r.Count > 0 ? Statistics.Percent(r.Count(x => x.Score >= x.Pass), r.Count) : null);
        }).ToList();
    }

    record Result(string Year, TermSeason Season, string StudentNo, decimal Score, int Pass);

    /// <summary>Kapsamdaki tamamlanmış sınavların girenlerinin 100'lük puanları ve dersin dönemine ait geçme eşiği (dönemleri karşılaştırmak için).</summary>
    async Task<List<Result>> ResultsAsync(int? fid)
    {
        var courses = await db.Courses.Where(c => (fid == null || c.Department.FacultyId == fid) && c.Active && c.Exams.Any(e => e.IsCompleted))
            .Include(c => c.Exams).ThenInclude(e => e.Questions)
            .Include(c => c.Exams).ThenInclude(e => e.Students).ThenInclude(s => s.QuestionScores)
            .AsSplitQuery().ToListAsync();
        var list = new List<Result>();
        foreach (var c in courses)
        {
            var pass = (await GradingForAsync(c)).PassThreshold;
            list.AddRange(c.Exams.Where(e => e.IsCompleted && e.MaxScore > 0).SelectMany(e => e.Students.Where(s => s.Attended)
                .Select(s => new Result(c.AcademicYear, c.Season, s.StudentNo, s.FinalScore / e.MaxScore * 100, pass))));
        }
        return list;
    }

    static AcademicTerm? Effective(List<AcademicTerm> terms, string year, TermSeason season, int? fid) =>
        terms.FirstOrDefault(t => t.AcademicYear == year && t.Season == season && t.FacultyId == fid)
        ?? (fid is null ? null : terms.FirstOrDefault(t => t.AcademicYear == year && t.Season == season && t.FacultyId == null));

    /// <summary>Dekan kendi fakültesinde (admin seçtiği kapsamda) yeni dönemi gerekçeyle açar; dönem zaten kayıtlıysa 409.</summary>
    public async Task<List<TermDto>> OpenAsync(OpenTermRequest req)
    {
        var fid = await ScopeAsync(req.FacultyId);
        var year = req.AcademicYear.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(year, @"^(\d{4})-(\d{4})$") || int.Parse(year[5..]) != int.Parse(year[..4]) + 1)
            throw AppException.BadRequest("Akademik yıl 2026-2027 biçiminde olmalıdır.");
        if (string.IsNullOrWhiteSpace(req.Reason)) throw AppException.BadRequest("Dönem açma gerekçesi yazılmalıdır.");
        if (await db.AcademicTerms.AnyAsync(t => t.AcademicYear == year && t.Season == req.Season && (t.FacultyId == fid || t.FacultyId == null && t.Status != TermStatus.Open)))
            throw AppException.Conflict("Bu dönem zaten açılmış ya da kapatılmış.");
        db.AcademicTerms.Add(new AcademicTerm { AcademicYear = year, Season = req.Season, FacultyId = fid, Status = TermStatus.Open });
        var scope = fid is null ? "tüm fakülteler" : (await db.Faculties.FindAsync(fid))!.Name;
        await audit.AddAsync("Yeni dönem açıldı", subject: $"{year} {AccessService.SeasonName(req.Season)} · {scope}", newValue: "Açık", reason: req.Reason.Trim(), facultyId: fid);
        await db.SaveChangesAsync();
        access.ForgetTerms();
        return await ListAsync(fid);
    }

    /// <summary>
    /// Açık → Kapalı (kural dondurulur) → Arşiv. Kapalı dönem yeniden açılabilir. Arşivlenen dönemi arşivleyen kapsam
    /// (dekan kendi fakültesininkini, admin hepsini) gerekçe yazarak arşivden çıkarır (işlem kaydına yazılır).
    /// </summary>
    public async Task<List<TermDto>> SetStatusAsync(SetTermStatusRequest req)
    {
        var fid = await ScopeAsync(req.FacultyId);
        var year = req.AcademicYear.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(year, @"^\d{4}-\d{4}$")) throw AppException.BadRequest("Akademik yıl 2026-2027 biçiminde olmalıdır.");
        var all = await db.AcademicTerms.ToListAsync();
        var old = Effective(all, year, req.Season, fid)?.Status ?? TermStatus.Open;
        if (old == req.Status) return await ListAsync(fid);
        var reason = string.IsNullOrWhiteSpace(req.Reason) ? null : req.Reason.Trim();
        var t = all.FirstOrDefault(x => x.AcademicYear == year && x.Season == req.Season && x.FacultyId == fid);
        // Arşivden gerekçeyle çıkarılır; tüm fakülteler için (admin) arşivlenen dönemi dekan kendi kaydıyla açamaz.
        if (old == TermStatus.Archived && (reason is null || t?.Status != TermStatus.Archived))
            throw AppException.Conflict(reason is null ? "Arşivden çıkarmak için gerekçe yazılmalıdır." : "Bu dönemi tüm fakülteler için admin arşivledi; yalnız admin çıkarabilir.");
        if (t is null) db.AcademicTerms.Add(t = new AcademicTerm { AcademicYear = year, Season = req.Season, FacultyId = fid });

        if (req.Status == TermStatus.Open)
        {
            t.GradingJson = null; // yeniden açılan dönem güncel kurala döner; tekrar kapanınca yeniden dondurulur
            t.ClosedAt = null;
        }
        else
        {
            if (t.GradingJson is null)
            {
                t.GradingJson = JsonSerializer.Serialize(await db.GradingSettings.AsNoTracking().ToListAsync());
                t.ClosedAt = DateTime.UtcNow;
            }
            t.ArchivedAt = req.Status == TermStatus.Archived ? DateTime.UtcNow : null;
        }
        if (req.Status == TermStatus.Open) t.ArchivedAt = null;
        t.Status = req.Status;
        var scope = fid is null ? "tüm fakülteler" : (await db.Faculties.FindAsync(fid))!.Name;
        await audit.AddAsync("Dönem durumu değişti", subject: $"{year} {AccessService.SeasonName(req.Season)} · {scope}",
            oldValue: StatusName(old), newValue: StatusName(req.Status), reason: reason, facultyId: fid);
        await db.SaveChangesAsync();
        access.ForgetTerms();
        return await ListAsync(fid);
    }

    /// <summary>Dekan kendi fakültesi (istekteki yok sayılır); admin istediği fakülte ya da null (tüm fakülteler).</summary>
    async Task<int?> ScopeAsync(int? facultyId)
    {
        var me = await access.MeAsync();
        return me.Role switch
        {
            UserRole.Dean => me.FacultyId,
            UserRole.Admin => facultyId,
            _ => throw AppException.Forbidden("Dönemleri dekanlık (kendi fakültesi) ve admin yönetir."),
        };
    }

    static string StatusName(TermStatus s) => s switch { TermStatus.Closed => "Kapalı", TermStatus.Archived => "Arşiv", _ => "Açık" };

    static string Describe(List<GradingSettings> rules)
    {
        var g = rules.Where(r => r.FacultyId == null).OrderBy(r => r.EffectiveYear ?? "").ThenBy(r => r.EffectiveSeason ?? 0).Last();
        var own = rules.Where(r => r.FacultyId != null).Select(r => r.FacultyId).Distinct().Count();
        return $"vize %{g.MidtermWeight}, final %{g.FinalWeight}, geçme {g.PassThreshold}, ÖÇ hedefi %{g.OutcomeTarget}, {g.LetterScale}"
               + (own > 0 ? $" · {own} fakültenin kendi kuralı" : "");
    }
}
