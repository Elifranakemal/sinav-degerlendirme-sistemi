# Sınav Değerlendirme Sistemi

Selçuk Üniversitesi Teknoloji Fakültesi için sınav başarısı analiz ve değerlendirme sistemi. Öğretim elemanı optik okuyucu çıktısını ve sınıf listesini yükler; sistem puanlar, soru ve öğrenme çıktısı (ÖÇ) başarısını, madde analizini ve dönem değerlendirmesini çıkarır. Bölüm başkanı ve dekan raporları salt okunur görür.

- **Backend:** ASP.NET Core 8, EF Core, PostgreSQL
- **Frontend:** React + TypeScript (Vite), nginx
- **Ders ve öğretim elemanları:** Bologna Bilgi Sistemi ve üniversitenin akademik personel sayfalarından aktarılır.
- **Yapay zekâ (isteğe bağlı):** Google Gemini ile soru kağıdından ÖÇ önerisi, cevap anahtarı okuma, iyileştirme önerileri ve sınav değerlendirme metni. Gemini'ye öğrenci kimliği gönderilmez.

## Çalıştırma (Docker)

```bash
cp .env.example .env      # DB_PASSWORD ve JWT_KEY zorunlu; diğerleri isteğe bağlı
docker compose up -d --build
```

Arayüz: http://localhost:8080. İlk açılışta veritabanı kurulur ve yalnız bir admin hesabı açılır; geçici şifresi `docker compose logs api` çıktısında bir kez görünür ve ilk girişte değiştirilir.

Sunucuda HTTPS için sertifikayı `./certs/fullchain.pem` ve `./certs/privkey.pem` olarak koyup:

```bash
docker compose -f docker-compose.yml -f docker-compose.https.yml up -d --build
```

E-posta (hesap açma, şifre sıfırlama) için SMTP ayarları ve kurumsal giriş (OpenID Connect) seçenekleri `docker-compose.yml` ile `.env.example` içinde açıklanmıştır.

## Geliştirme

```bash
cd backend && dotnet run --project Sds.Api --launch-profile http   # :5260 (PostgreSQL localhost:5432)
cd frontend && npm install && npm run dev                           # :5173
cd backend && dotnet test
```

## Örnek veriler

`samples/` altındaki optik dosyaları, sınıf listeleri ve soru kağıtları elle test içindir; içlerindeki öğrenci adları ve numaraları üretilmiştir.
