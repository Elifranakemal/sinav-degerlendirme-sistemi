# Sınav Değerlendirme Sistemi

Selçuk Üniversitesi Teknoloji Fakültesi için sınav başarısı analiz ve değerlendirme sistemi. Öğretim elemanı optik okuyucu çıktısını, sınıf listesini ve soru kağıdını yükler. Sistem şunları çıkarır:

- puanlar ve harf notları,
- soru ve öğrenme çıktısı (ÖÇ) başarısı,
- madde ve çeldirici analizi,
- yapay zekâ destekli sınav değerlendirmesi ve iyileştirme önerileri,
- dönem değerlendirmesi.

Analiz raporu bölüm başkanlığına gönderilir. Bölüm başkanı ve dekan raporları salt okunur görür.

## Özellikler

- **Sınav girişi (5 adım):**
  1. Dosya yükleme: optik `.txt`, OBİS sınıf listesi `.xlsx`, soru kağıdı (PDF/Word/görsel).
  2. Cevap anahtarı ve klasik sorular.
  3. Eşleştirme ve klasik puanlar.
  4. Not düzenleme: ek not, bonus, proje payı.
  5. Öğrenme çıktıları.
- **Sınav türleri:** çoktan seçmeli, açık uçlu ve karma.
- **Kitapçıklar:** A/B/… kitapçıkları desteklenir. Yapay zekâ kitapçıkları karşılaştırır: sırası değişen aynı soruyu bulur ve farklı soruyu işaretler.
- **Analiz raporu:**
  - ortalama, medyan, standart sapma ve dağılım,
  - soru başarısı, ayırt edicilik ve çeldiriciler,
  - ÖÇ başarısı ve yıllar arası karşılaştırma,
  - öğrenci listesi.
  - PDF, Word, Excel ve yazdırma çıktısı alınır.
- **Soru bankası:** her soru bir kod taşır. Aynı soru farklı kitapçık ya da yıllarda tek kayıt olarak, geçtiği yerlerle tutulur.
- **Dönem değerlendirmesi:** vize/final/bütünleme ağırlıkları, fakülteye özel notlandırma yönetmeliği ve harf notu.
- **Bologna entegrasyonu:** fakültenin dersleri, AKTS ve saatleri, ders öğrenme çıktıları, ÖÇ–PÇ matrisi ve dersin öğretim elemanları aktarılır. E-postalar üniversitenin akademik personel sayfalarından gelir. Ders ve hoca değişikliği aktif/pasif mekanizmasıyla yapılır.
- **Yetki ve denetim:**
  - Not değişikliği gerekçe ister. Eski ve yeni değer işlem kaydına yazılır.
  - Yardımcı öğretim elemanı gerekçeyle atanır.
  - Yönetici başka bir kullanıcının yerine geçebilir; bu işlem kayıt altındadır.
  - Hesap kilidi, ilk girişte şifre değiştirme ve otomatik yedek vardır.

## Roller

| Rol | Yapabildikleri |
|---|---|
| Sistem Yöneticisi | Kullanıcı/rol, fakülte/bölüm, Bologna aktarımı, dönemler, notlandırma yönetmeliği, optik şablonlar, işlem kayıtları ve sistem günlüğü. Not ve sınav girişi yapmaz. |
| Dekan | Fakültenin genel bakışı (salt okunur), fakülte dönemleri, bölüm başkanı ataması, fakülte notlandırma kuralı, optik şablon onayı, Bologna fakülte aktarımı. |
| Bölüm Başkanı | Bölüm dersleri (aktif/pasif, hoca ataması), analiz raporlarını alma ve talep etme, şifre taleplerini onaylama, MÜDEK. |
| Öğretim Elemanı | Kendi derslerinde sınav girişi, analiz ve rapor, yardımcı atama, analizi bölüm başkanına gönderme. |
| Yardımcı Öğretim Elemanı | Atandığı dersin sınavını düzenler (gerekçeyle) ve raporu görür. |

Ders veren dekan ya da bölüm başkanı aynı hesapla girer ve panelini seçer.

## Teknolojiler

- **Sunucu:** ASP.NET Core 8 (C#), Entity Framework Core, PostgreSQL 16, JWT, QuestPDF (PDF), OpenXML (Word/Excel).
- **Arayüz:** React + TypeScript, Vite, Tailwind CSS, TanStack Query, PDF.js.
- **Yapay zekâ:** Google Gemini API. Asıl model meşgulse otomatik olarak yedek modele geçilir.
- **Çalıştırma:** Docker. Yerelde ve sunucuda nginx'li `docker-compose.yml`, barındırma platformlarında tek konteynerli kök `Dockerfile` kullanılır.
- **Mimari:** katmanlı yapı (Controller → Service → EF Core). İş kuralları servislerde, controller'lar yalnız HTTP. `backend/Sds.Tests` altında xUnit testleri var.

## Yerel kurulum (Docker)

```bash
cp .env.example .env      # DB_PASSWORD ve JWT_KEY zorunlu; diğerleri isteğe bağlı
docker compose up -d --build
```

- Arayüz http://localhost:8080 adresinde açılır.
- İlk açılışta veritabanı kurulur ve yalnız bir admin hesabı açılır.
- Admin şifresi `ADMIN_PASSWORD` ile verilir. Boşsa rastgele üretilir ve `docker compose logs api` çıktısında bir kez görünür.
- İlk girişte şifre değiştirmek zorunludur.

İlk kurulumdan sonra:

1. Admin **Yönetim → Fakülte / Bölüm**'den fakülteyi Bologna'daki adıyla tanımlar.
2. Admin ya da dekan **Bologna'dan Fakülteyi Getir** ile bölümleri, dersleri ve öğretim elemanlarını aktarır.
3. Admin **Kullanıcılar ve Roller**'den dekanı ve bölüm başkanlarını atar.

HTTPS için sertifikayı `./certs/fullchain.pem` ve `./certs/privkey.pem` olarak koyun, sonra:

```bash
docker compose -f docker-compose.yml -f docker-compose.https.yml up -d --build
```

## Canlı ortam (Render + Neon)

Canlı sürüm tek konteynerle çalışır: kök `Dockerfile` arayüzü derler ve API'nin `wwwroot`'una koyar. Veritabanı Neon'dadır (ücretsiz PostgreSQL, süresi dolmaz).

1. **Neon:** yeni proje açın (bölge: Frankfurt) ve bağlantı adresini kopyalayın (`postgresql://...`).
2. **Render:** *New → Blueprint* ile bu depoyu seçin. `render.yaml` servisi tanımlar.
3. Render panelinde şu ortam değişkenlerini girin:
   - `ConnectionStrings__Default`: Neon adresi (URL biçimi kabul edilir),
   - `GEMINI_API_KEY`,
   - `App__Url`: Render'ın verdiği `https://...onrender.com` adresi.
   - `Jwt__Key` otomatik üretilir.
4. İlk açılışta tablolar kurulur.

Render'ın ücretsiz planında servis 15 dakika boşta kalınca uyur. İlk istek yaklaşık 50 saniye sürer.

## Yapılandırma

| Değişken | Açıklama |
|---|---|
| `ConnectionStrings__Default` / `DB_PASSWORD` | PostgreSQL bağlantısı |
| `Jwt__Key` / `JWT_KEY` | En az 32 karakterlik imza anahtarı |
| `GEMINI_API_KEY` | Yapay zekâ özellikleri. Anahtarı aistudio.google.com'dan ücretsiz alabilirsiniz. Boşsa yapay zekâ düğmeleri "anahtar tanımlı değil" der, geri kalan her şey çalışır. |
| `Ai__Model`, `Ai__FallbackModel`, `Ai__WriterModel` | Asıl, yedek ve değerlendirme metni modelleri |
| `ADMIN_EMAIL`, `ADMIN_PASSWORD` | İlk admin hesabı |
| `Smtp__*` | Hesap açma ve şifre sıfırlama e-postaları. SMTP yoksa şifre yenileme, bölüm başkanı onaylı "Şifremi Unuttum" akışıyla yapılır. |
| `Sso__*` | Kurumsal giriş (OpenID Connect, isteğe bağlı) |
| `SEED_DEMO` | `true` ise demo hesaplar ve örnek dersler açılır. Yalnız geliştirme içindir. |

API anahtarları ve şifreler depoya eklenmez: `.env` git dışındadır, canlıda platformun gizli değişkenleri kullanılır.

## Yapay zekâ ve gizlilik

Gemini'ye yalnız soru kağıdı, ÖÇ metinleri ve toplu istatistikler gider. Öğrenci adı ve numarası gönderilmez. Önerileri öğretim elemanı onaylar; son söz her zaman öğretim elemanındadır. Her çağrı, kullanılan model ve token sayısıyla işlem kaydına yazılır.

## Geliştirme

```bash
cd backend && dotnet run --project Sds.Api --launch-profile http   # :5260 (PostgreSQL localhost:5432)
cd frontend && npm install && npm run dev                           # :5173
cd backend && dotnet test
```

## Örnek veriler

`samples/` altındaki optik dosyaları, sınıf listeleri ve soru kağıtları yalnız test içindir. İçlerindeki öğrenci adları ve numaraları üretilmiştir. Canlı sisteme yüklenmez.
