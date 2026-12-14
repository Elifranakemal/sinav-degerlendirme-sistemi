using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Sds.Api.Services;

/// <summary>Yapay zekânın bir soru için önerisi; ÖÇ'ler sıra numarasıyla (ÖÇ1, ÖÇ2...) verilir. Secondary 0 ise ikincil çıktı yok.</summary>
public record AiOutcomeSuggestion(int QuestionNo, int Primary, int Secondary, string Reason, string Summary = "");

/// <summary>Soru kağıdından okunan bir anahtar cevabı; Answer boşsa okunamadı, Note nedenini söyler.</summary>
public record AiKeyAnswer(int QuestionNo, string Answer, string Note);

/// <summary>Başarı verisine dayalı iyileştirme önerisi; dayandığı soru (Booklet + QuestionNo) ve/veya ÖÇ (OutcomeNo), yoksa 0.</summary>
public record AiImprovement(string Booklet, int QuestionNo, int OutcomeNo, string Suggestion);

/// <summary>Kitapçık <paramref name="Booklet"/> sorusu <paramref name="QuestionNo"/>, temel kitapçığın <paramref name="BaseQuestionNo"/> numaralı sorusuyla aynı (0: karşılığı yok).</summary>
public record AiBookletMatch(string Booklet, int QuestionNo, int BaseQuestionNo);

/// <summary>Çağrıların token kullanımı (Gemini usageMetadata); düşünme tokenları da çıkış gibi ücretlendirilir.</summary>
public record AiUsage(int Input, int Output, int Thinking)
{
    public int Total => Input + Output + Thinking;
    public override string ToString() => $"token: giriş {Input}, çıkış {Output}, düşünme {Thinking}, toplam {Total}";

    public static AiUsage From(string responseJson)
    {
        var u = JsonNode.Parse(responseJson)?["usageMetadata"];
        int N(string k) => u?[k]?.GetValue<int>() ?? 0;
        return new(N("promptTokenCount"), N("candidatesTokenCount"), N("thoughtsTokenCount"));
    }
}

/// <summary>
/// Soru kağıdı üzerinde yapay zekâ yardımı. Öğrenci verisi asla gönderilmez: yalnız soru kağıdı (ve ÖÇ listesi).
/// Hiçbir sonuç kendiliğinden kaydedilmez; öğretim elemanı onaylar.
/// </summary>
public interface IExamAi
{
    /// <summary>
    /// Her soru için birincil/ikincil ÖÇ, gerekçe ve kısa soru özeti. <paramref name="examples"/>: bu dersin öğretim elemanınca onaylanmış
    /// eşleşmeleri ("soru özeti -> ÖÇ") az örnekli istem için. Dönen Model: kullanılan model sürümü.
    /// </summary>
    Task<(string Model, List<AiOutcomeSuggestion> Suggestions)> SuggestOutcomesAsync(
        string contentType, byte[] document, IReadOnlyList<(int OrderNo, string Description)> outcomes, IReadOnlyList<int> questionNos,
        IReadOnlyList<string> examples);

    /// <summary>Kağıtta açıkça verilen doğru cevaplar (anahtar tablosu, işaretli şık...); yapay zekâ soruyu kendisi çözmez.</summary>
    Task<(string Model, List<AiKeyAnswer> Answers)> ReadAnswerKeyAsync(string contentType, byte[] document, string booklet, int questionCount);

    /// <summary>Anonim sınav istatistiklerinden (öğrenci adı/numarası yok) iyileştirme önerileri.</summary>
    Task<(string Model, List<AiImprovement> Suggestions)> SuggestImprovementsAsync(string examStatistics);

    /// <summary>Anonim istatistik + öğretim elemanının notundan sınavın kendisini (ölçme aracı olarak) değerlendiren kısa metin.</summary>
    Task<(string Model, string Text)> EvaluateExamAsync(string examStatistics, string teacherNote);

    /// <summary>
    /// Kitapçık kağıtlarını karşılaştırır; ilk kağıt temeldir. Diğer kitapçıkların her sorusu için temeldeki aynı sorunun numarası
    /// (şık ya da soru sırası farklı olabilir), temelde karşılığı yoksa 0.
    /// </summary>
    Task<(string Model, List<AiBookletMatch> Matches)> MatchBookletsAsync(IReadOnlyList<(string Booklet, string ContentType, byte[] Data)> papers);

    /// <summary>Son okumadan bu yana başarılı çağrıların toplam token kullanımı; okununca sıfırlanır (denetim kaydına yazılır).</summary>
    AiUsage TakeUsage();
}

/// <summary>
/// Google Gemini API (ücretsiz katman). Anahtar GEMINI_API_KEY ortam değişkeninden,
/// model "Ai:Model" ayarından (varsayılan gemini-flash-lite-latest: hızlı, ücretsiz katmanda yoğunluktan daha az etkilenen Flash-Lite takma adı).
/// </summary>
public class GeminiExamAi(HttpClient http, IConfiguration config) : IExamAi
{
    const string OutcomeInstructions = """
        Sen bir üniversite sınavını değerlendiren ölçme-değerlendirme uzmanısın. Ekteki soru kağıdındaki her soruyu,
        dersin öğrenme çıktılarından (ÖÇ) en doğrudan ölçtüğüyle (birincil) ve varsa ikinci derecede ölçtüğüyle (ikincil) eşleştir.
        Kurallar:
        - Yalnız verilen soru numaraları için öneri yaz; soru kağıdında bulamadığın soruyu atla.
        - Birincil ve ikincil ÖÇ'yi yalnız verilen listedeki numaralardan seç; ikincil yoksa 0 yaz, birincille aynı olamaz.
        - Her soruya birincil olarak en ÖZEL (konusu en dar uyan) ÖÇ'yi seç.
        - İkincil ÖÇ istisnadır, çoğu soruda 0 olur: yalnız soru ikinci bir ÖÇ'nün konusunu da doğrudan soruyorsa yaz. Dersin genel/kapsayıcı
          ÖÇ'sünü ("... kavramları hakkında bilgi sahibi olabilme" gibi) daha özel bir ÖÇ uyuyorsa ikincil olarak EKLEME.
        - Gerekçe Türkçe, tek kısa cümle: sorunun hangi bilgi ya da beceriyi istediğini ve ÖÇ ile bağını söyle.
        - Emin olmadığın eşleşmeyi uydurma; o soruyu atla. Öneriyi öğretim elemanı kontrol edip onaylayacak.
        - summary: sorunun ne istediğinin Türkçe, en fazla 15 kelimelik özeti (ör. "PIC16F84'te W register'ının işlevi").
        - Öğretim elemanının daha önce onayladığı örnekler verildiyse, onun eşleştirme anlayışına uy (hangi tür soruyu hangi ÖÇ'ye bağladığı).
        """;

    const string KeyInstructions = """
        Ekteki çoktan seçmeli sınav kağıdından cevap anahtarını çıkar. Doğru cevap kağıtta açıkça belirtilmiş olmalı:
        cevap anahtarı tablosu, işaretlenmiş/kalın/altı çizili şık ya da "Cevap: B" gibi bir ifade.
        Kurallar:
        - Soruyu kendin ÇÖZME, tahmin etme. Kağıtta doğru cevap açıkça yoksa answer boş ("") olsun ve note'a nedenini yaz
          (ör. "anahtar bulunamadı", "işaret okunamıyor").
        - answer yalnız A, B, C, D, E harflerinden oluşur; birden fazla doğru şık açıkça verilmişse hepsini yaz (ör. "AC").
        - Kağıtta birden fazla kitapçık varsa yalnız istenen kitapçığın anahtarını al.
        - Her soru numarası için tam bir kayıt yaz. note yalnız sorun varsa yazılır (okunamadı, belirsiz, çelişkili); sorunsuz okunan cevapta note boş ("") olsun. Notlar Türkçe ve kısa.
        """;

    const string ImprovementInstructions = """
        Sen deneyimli bir öğretim tasarımı ve ölçme-değerlendirme uzmanısın. Aşağıdaki anonim sınav istatistiklerine bakarak
        öğretim elemanına en fazla 6 somut iyileştirme önerisi yaz.
        Kurallar:
        - Her öneri verideki belirli bir soruya (booklet + questionNo) ve/veya bir öğrenme çıktısına (outcomeNo) dayanır; dayanmadığı alan için 0 (booklet için "") yaz.
        - Örnek öneri türleri: düşük başarılı konuya daha fazla ders süresi ayırmak, örnek soru çözümünü artırmak, öğrencilerin büyük kısmının aynı
          yanlış şıkkı seçtiği sorunun ifadesini/çeldiricisini incelemek, neredeyse herkesin bildiği ya da kimsenin bilemediği soruyu gözden geçirmek.
        - Öneri Türkçe, 1-2 cümle, uygulanabilir olsun. Sayı uydurma; oranlar sistemce önerinin yanına ayrıca eklenecek, metinde tekrar etmen gerekmez.
        - En önemli sorunlardan başla. Veri yeterince sorun göstermiyorsa daha az öneri yaz.
        """;

    const string EvaluationInstructions = """
        Sen deneyimli bir ölçme-değerlendirme uzmanısın. Aşağıdaki anonim istatistiklere ve öğretim elemanının notlarına bakarak
        öğrencilerin başarısını değil, SINAVIN KENDİSİNİ bir ölçme aracı olarak değerlendiren kısa bir metin yaz.
        Kurallar:
        - Türkçe, akademik ve sade; 2-4 kısa paragraf, toplam en fazla 220 kelime. Başlık, madde işareti ya da markdown kullanma.
        - Ele al: soru zorluk dağılımının dengesi (çok kolay >%85, çok zor <%25 başarılı sorular), ayırt edicilik (varsa; <0,20 zayıf),
          güvenirlik (Cronbach alfa varsa; ≥0,70 yeterli), öğrenme çıktılarının sorularla kapsanması, çoktan seçmelide işlemeyen çeldiriciler.
        - Öğretim elemanının notlarındaki değerlendirme ve önlemleri metne yedir; onlarla çelişme.
        - Son paragrafta sınavın genel niteliği hakkında tek cümlelik sonuç ve sonraki sınav için en önemli 1-2 düzenleme.
        - Verideki sayıları kullanabilirsin ama sayı uydurma; veride olmayan bilgi için yorum yapma.
        """;

    static object Obj(object properties, string[] required) => new { type = "OBJECT", properties, required };
    static object ListOf(object item, string name) => Obj(new Dictionary<string, object> { [name] = new { type = "ARRAY", items = item } }, [name]);

    static readonly object OutcomeSchema = ListOf(Obj(new
    {
        questionNo = new { type = "INTEGER" }, primary = new { type = "INTEGER" }, secondary = new { type = "INTEGER" }, reason = new { type = "STRING" },
        summary = new { type = "STRING" },
    }, ["questionNo", "primary", "secondary", "reason", "summary"]), "suggestions");

    static readonly object KeySchema = ListOf(Obj(new
    {
        questionNo = new { type = "INTEGER" }, answer = new { type = "STRING" }, note = new { type = "STRING" },
    }, ["questionNo", "answer", "note"]), "answers");

    static readonly object ImprovementSchema = ListOf(Obj(new
    {
        booklet = new { type = "STRING" }, questionNo = new { type = "INTEGER" }, outcomeNo = new { type = "INTEGER" }, suggestion = new { type = "STRING" },
    }, ["booklet", "questionNo", "outcomeNo", "suggestion"]), "suggestions");

    const string BookletInstructions = """
        Sana aynı sınavın farklı kitapçıklarının soru kağıtları sırayla verildi; ilki temel kitapçıktır.
        Temel dışındaki her kitapçığın her sorusu için temel kitapçıkta AYNI soruyu bul: soru kökü ve içeriği (şekil, tablo, grafik dahil) aynıysa
        aynı sorudur; soru sırası, şık sırası ya da küçük yazım farkı farklılık sayılmaz. Sayısal değerleri ya da istenen şey değişmişse farklı sorudur.
        Her soru için baseQuestionNo'ya temeldeki numarayı, karşılığı yoksa 0 yaz. Yalnız kağıtlarda gerçekten bulunan soru numaralarını kullan, tahmin etme.
        """;

    static readonly object BookletSchema = ListOf(Obj(new
    {
        booklet = new { type = "STRING" }, questionNo = new { type = "INTEGER" }, baseQuestionNo = new { type = "INTEGER" },
    }, ["booklet", "questionNo", "baseQuestionNo"]), "matches");

    static readonly object EvaluationSchema = Obj(new { evaluation = new { type = "STRING" } }, ["evaluation"]);

    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public async Task<(string Model, List<AiOutcomeSuggestion> Suggestions)> SuggestOutcomesAsync(
        string contentType, byte[] document, IReadOnlyList<(int OrderNo, string Description)> outcomes, IReadOnlyList<int> questionNos,
        IReadOnlyList<string> examples)
    {
        var shots = examples.Count == 0 ? "" : "Öğretim elemanının bu derste daha önce onayladığı eşleşmeler:\n" + string.Join("\n", examples) + "\n";
        var prompt = $"""
            {OutcomeInstructions}
            Öğrenme çıktıları:
            {string.Join("\n", outcomes.Select(o => $"ÖÇ{o.OrderNo}: {o.Description}"))}
            {shots}Soru numaraları: {string.Join(", ", questionNos)}
            """;
        var (model, r) = Parse<OutcomeResult>(await AskAsync(contentType, document, prompt, OutcomeSchema), Model);
        return (model, r?.Suggestions ?? []);
    }

    public async Task<(string Model, List<AiKeyAnswer> Answers)> ReadAnswerKeyAsync(string contentType, byte[] document, string booklet, int questionCount)
    {
        var prompt = $"{KeyInstructions}\nİstenen kitapçık: {booklet}\nSoru sayısı: {questionCount} (1'den {questionCount}'e kadar)";
        var (model, r) = Parse<KeyResult>(await AskAsync(contentType, document, prompt, KeySchema), Model);
        return (model, r?.Answers ?? []);
    }

    public async Task<(string Model, List<AiImprovement> Suggestions)> SuggestImprovementsAsync(string examStatistics)
    {
        var (model, r) = Parse<ImprovementResult>(await AskAsync(null, null, $"{ImprovementInstructions}\n{examStatistics}", ImprovementSchema), Model);
        return (model, r?.Suggestions ?? []);
    }

    public async Task<(string Model, List<AiBookletMatch> Matches)> MatchBookletsAsync(IReadOnlyList<(string Booklet, string ContentType, byte[] Data)> papers)
    {
        var docs = papers.Select((p, i) => ((string?)$"Kitapçık {p.Booklet} soru kağıdı{(i == 0 ? " (temel)" : "")}:", p.ContentType, p.Data)).ToList();
        var (model, r) = Parse<BookletResult>(await AskAsync(docs, $"{BookletInstructions}\nTemel kitapçık: {papers[0].Booklet}", BookletSchema), Model);
        return (model, r?.Matches ?? []);
    }

    public async Task<(string Model, string Text)> EvaluateExamAsync(string examStatistics, string teacherNote)
    {
        var note = string.IsNullOrWhiteSpace(teacherNote) ? "(yok)" : teacherNote;
        var prompt = $"{EvaluationInstructions}\n{examStatistics}\nÖğretim elemanının notları:\n{note}";
        var (model, r) = Parse<EvaluationResult>(await AskAsync(null, null, prompt, EvaluationSchema, WriterModel), WriterModel);
        return (model, r?.Evaluation?.Trim() ?? "");
    }

    string Model => config["Ai:Model"] ?? "gemini-flash-lite-latest";

    /// <summary>Serbest metin yazan işlem (sınav değerlendirmesi): eşleme değil yorum istediği için daha güçlü model.</summary>
    string WriterModel => config["Ai:WriterModel"] ?? "gemini-3.6-flash";

    int input, output, thinking;

    public AiUsage TakeUsage() => new(Interlocked.Exchange(ref input, 0), Interlocked.Exchange(ref output, 0), Interlocked.Exchange(ref thinking, 0));

    void Count(string responseJson)
    {
        var u = AiUsage.From(responseJson);
        Interlocked.Add(ref input, u.Input);
        Interlocked.Add(ref output, u.Output);
        Interlocked.Add(ref thinking, u.Thinking);
    }

    /// <summary>Asıl model yoğunken (429/5xx) ya da ulaşılamazken denenen yedek (Kaan: kaan/oc-eslestirme).</summary>
    string FallbackModel => config["Ai:FallbackModel"] ?? "gemini-3.6-flash";

    /// <summary>
    /// Geçici hatada (kota, yoğunluk, ağ) bekleyip yeniden dener, sonra yedek modele geçer; kalıcı hatada hemen durur.
    /// Dönen yanıttaki modelVersion hangi modelin cevap verdiğini söyler.
    /// </summary>
    Task<string> AskAsync(string? contentType, byte[]? document, string prompt, object schema, string? model = null) =>
        AskAsync(document is null ? [] : [(null, contentType!, document)], prompt, schema, model);

    /// <summary>Belgeler sırayla, her biri <c>Label</c> verilmişse önünde bir başlık metniyle gönderilir.</summary>
    async Task<string> AskAsync(IReadOnlyList<(string? Label, string ContentType, byte[] Data)> documents, string prompt, object schema, string? model = null)
    {
        var key = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
        if (string.IsNullOrWhiteSpace(key))
            throw new AppException(StatusCodes.Status503ServiceUnavailable, "Yapay zekâ anahtarı tanımlı değil: sunucuda GEMINI_API_KEY ayarlanmalı.");
        var parts = new List<object>();
        foreach (var d in documents)
        {
            if (d.Label is not null) parts.Add(new { text = d.Label });
            parts.AddRange(PaperParts.For(d.ContentType, d.Data).Parts);
        }
        parts.Add(new { text = prompt });
        var body = new
        {
            contents = new[] { new { role = "user", parts } },
            generationConfig = new { responseMimeType = "application/json", responseSchema = schema },
        };
        var primary = model ?? Model;
        var fallback = primary == FallbackModel ? Model : FallbackModel;
        (string Model, int Wait)[] plan = [(primary, 0), (primary, 4), (fallback, 2), (fallback, 8)];
        for (var i = 0; ; i++)
        {
            if (plan[i].Wait > 0) await Task.Delay(TimeSpan.FromSeconds(plan[i].Wait));
            try
            {
                var text = await SendAsync(plan[i].Model, key, body);
                Count(text);
                return text;
            }
            catch (AppException ex) when (i < plan.Length - 1 && ex.Status is StatusCodes.Status429TooManyRequests or StatusCodes.Status502BadGateway) { }
        }
    }

    async Task<string> SendAsync(string model, string key, object body)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent")
        {
            Content = JsonContent.Create(body),
        };
        req.Headers.Add("x-goog-api-key", key);

        HttpResponseMessage res;
        try { res = await http.SendAsync(req); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { throw new AppException(StatusCodes.Status502BadGateway, "Yapay zekâ servisine ulaşılamadı."); }
        using (res)
        {
            var text = await res.Content.ReadAsStringAsync();
            if (res.StatusCode == HttpStatusCode.TooManyRequests)
                throw new AppException(StatusCodes.Status429TooManyRequests, "Ücretsiz yapay zekâ kotası doldu; bir süre sonra yeniden deneyin.");
            if ((int)res.StatusCode >= 500)
                throw new AppException(StatusCodes.Status502BadGateway, "Yapay zekâ servisi şu an yoğun; biraz sonra yeniden deneyin.");
            if (res.StatusCode == HttpStatusCode.NotFound)
                throw AppException.BadRequest($"Yapay zekâ modeli bulunamadı ({model}); sunucudaki Ai:Model ayarını kontrol edin.");
            if (!res.IsSuccessStatusCode)
                throw new AppException(StatusCodes.Status400BadRequest, $"Yapay zekâ isteği başarısız ({(int)res.StatusCode}).");
            return text;
        }
    }

    /// <summary>generateContent yanıtından model sürümünü ve JSON sonucu çıkarır.</summary>
    public static (string Model, T? Result) Parse<T>(string responseJson, string requestedModel)
    {
        var root = JsonNode.Parse(responseJson)!;
        var candidate = root["candidates"]?[0];
        var json = string.Concat(candidate?["content"]?["parts"]?.AsArray().Select(p => p?["text"]?.GetValue<string>()) ?? []);
        if (json.Length == 0)
            throw new AppException(StatusCodes.Status502BadGateway, "Yapay zekâ bu doküman için sonuç vermedi.");
        var model = root["modelVersion"]?.GetValue<string>() ?? requestedModel;
        return (model, JsonSerializer.Deserialize<T>(json, Web));
    }

    public record OutcomeResult(List<AiOutcomeSuggestion> Suggestions);
    public record KeyResult(List<AiKeyAnswer> Answers);
    public record ImprovementResult(List<AiImprovement> Suggestions);
    public record EvaluationResult(string Evaluation);
    public record BookletResult(List<AiBookletMatch> Matches);
}
