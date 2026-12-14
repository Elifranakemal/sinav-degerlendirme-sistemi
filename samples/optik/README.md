# Test optik dosyaları

Hocaların verdiği `örnek.txt` düzeninde: ad 0-12 · sınav türü 13 (V/F/B) · numara 14-22 · boşluk · cevaplar 24+.
İlk satır `CEVAP ANAHTARI` + o kitapçığın anahtarı. Öğrenciler `../demo-sinif-listesi.xlsx` ile aynı (40 kişi).
Yeniden üretmek için: `python samples/optik/uret.py` (sabit tohum, çıktı hep aynı).

| Dosya | Sınav | İçerik |
|---|---|---|
| `vize-A.txt` + `vize-B.txt` | Vize, 20 soru | İki kitapçık, anahtarları farklı. 2 öğrenci sınava girmemiş (listede var, optikte yok). |
| `vize-A-ansi.txt` | Vize | `vize-A.txt`'nin Windows-1254 kodlamalı kopyası; Türkçe harfler aynı okunmalı. |
| `final-A.txt` | Final, 25 soru | Tek kitapçık, 40 öğrenci. |
| `butunleme-A.txt` | Bütünleme, 20 soru | En zayıf 12 öğrenci. |
| `hatali-durumlar.txt` | Vize, 20 soru | Uç durumlar, aşağıda. |

`hatali-durumlar.txt` (sınıf listesiyle yüklenince beklenen):

- Anahtarın 6. sorusu boş → iptal, herkese doğru sayılır (uyarı).
- 233301001 iki kez geçer (uyarı); ilki tam doğru (100).
- 233301002 ilk 10 soruyu boş bırakmış → yalnız iptal soru (5).
- 233301003 `*` çift işaret, 233301004 `F` geçersiz işaret → o sorular yanlış.
- 233301005 kısa satır → kalan sorular boş (30).
- `33301006` numaranın ilk hanesi eksik → listedeki 233301006 **önerilir** (uyarı); hoca Veri Eşleştirme'de onaylayınca eşleşir.
- 239999999 listede yok → "yalnız optikte".
- 233301007 satırında tür `F` → vize dosyasında tür uyuşmazlığı (uyarı).
- Boş satır atlanır; 233301009 küçük harfle işaretlemiş → büyük harf gibi okunur (100).

Bu beklentiler `Sds.Tests` içindeki `Edge_case_optic_sample_scores_and_warns_as_documented` testinde doğrulanır.
