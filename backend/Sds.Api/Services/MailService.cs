using System.Net.Mail;

namespace Sds.Api.Services;

/// <summary>
/// E-posta gönderimi. Smtp:Host verilmişse SMTP sunucusuna (ör. kurum sunucusu ya da yerel smtp4dev) gönderir;
/// verilmemişse e-postayı Smtp:PickupDirectory klasörüne (.eml) yazar — geliştirme ve demo içindir.
/// </summary>
public class MailService(IConfiguration config, ILogger<MailService> log)
{
    /// <summary>Arayüzün adresi; e-postadaki bağlantılar buna göre kurulur.</summary>
    public string AppUrl => (config["App:Url"] ?? "http://localhost:5173").TrimEnd('/');

    /// <summary>E-posta gerçekten gönderilebilir mi (SMTP tanımlı ya da geliştirme/demo klasörü). Giriş ekranı buna göre şifre yenileme yolunu seçer.</summary>
    public bool Enabled => !string.IsNullOrEmpty(config["Smtp:Host"]) || config["ASPNETCORE_ENVIRONMENT"] == "Development" || config.GetValue<bool>("Seed:Demo");

    public virtual async Task SendAsync(string to, string subject, string body)
    {
        using var msg = new MailMessage(config["Smtp:From"] ?? "sds@selcuk.edu.tr", to, subject, body);
        using var smtp = new SmtpClient();
        var host = config["Smtp:Host"];
        // Üretimde SMTP yoksa e-posta bir klasöre düşer ve kullanıcıya hiç ulaşmaz; "gönderildi" demek yerine hata verilir.
        if (!Enabled)
            throw new AppException(StatusCodes.Status503ServiceUnavailable, "E-posta sunucusu tanımlı değil (Smtp__Host); e-posta gönderilemedi. Sistem yöneticisine başvurun.");
        if (string.IsNullOrEmpty(host))
        {
            var dir = Path.GetFullPath(config["Smtp:PickupDirectory"] ?? "mails");
            Directory.CreateDirectory(dir);
            smtp.DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory;
            smtp.PickupDirectoryLocation = dir;
            log.LogInformation("E-posta {Dir} klasörüne yazıldı: {To} — {Subject}", dir, to, subject);
        }
        else
        {
            smtp.Host = host;
            smtp.Port = config.GetValue("Smtp:Port", 25);
            smtp.EnableSsl = config.GetValue("Smtp:Ssl", false);
            if (config["Smtp:User"] is { Length: > 0 } user) smtp.Credentials = new System.Net.NetworkCredential(user, config["Smtp:Password"]);
        }
        await smtp.SendMailAsync(msg);
    }
}
