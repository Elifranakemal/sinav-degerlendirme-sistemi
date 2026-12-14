# Bilgisayar Mühendisliği — örnek sınavlar (çoktan seçmeli)

Akademik yıl 2026-2027. Yalnız elle test içindir: istediğiniz dersin sınavını arayüzden yükleyip deneyin (hoca/ders bilgileri Bologna'dan gelir).
Yeniden üretmek: `python samples/bilgisayar-muhendisligi/uret.py` (sabit tohum, çıktı hep aynı).

## Bir dersi yükleme

1. Ders → Vize → Yeni Sınav Girişi → Çoktan Seçmeli.
2. Dosya Yükleme: `<ders>_vize_A.txt` (Kitapçık A) + **Kitapçık Dosyası Ekle** ile `<ders>_vize_B.txt` (Kitapçık B); sınıf listesi olarak `_NO.xlsx` ve `_IO.xlsx` ikisi birden → Yükle ve İlerle.
3. Cevap Anahtarı otomatik gelir → Uygula → İleri.
4. Veri Eşleştirme → **Sınava Girmeyenler**: README'de "optikte çıkmayan" yazan öğrenciye **Cevapları Gir** ile kağıttaki işaretlemeleri girin; isterseniz birini **Kaldı** işaretleyin.
5. Not Düzenleme: `<ders>_proje.xlsx` (Ek Not Türü: Proje, pay ör. %20) ya da Quiz + `<ders>_quiz.txt`; bonus için öğrenci seçip Bonus Ekle; sütun başlıklarıyla sıralayın.
6. Öğrenme Çıktıları: dersin README'sindeki tabloya göre işaretleyin → Kaydet ve Analizi Gör.
7. Final (`_final_A.txt`) ve Bütünleme (`_butunleme_A.txt`) için aynısı; ikisi tamamlanınca Dönem Değerlendirme açılır.

Numara: giriş yılı + 33 (fakülte) + 01 (bölüm) + sıra; İÖ sırası 501'den başlar (ör. 243301512).

| Yarıyıl | Kod | Ders | Klasör | NÖ + İÖ | Alttan alan |
|---|---|---|---|---|---|
| 1 | 3301151 | MATEMATİK-1 | `1-yariyil/3301151-matematik-1/` | 49 + 33 | 2 |
| 1 | 3301152 | FİZİK-1 | `1-yariyil/3301152-fizik-1/` | 47 + 33 | 0 |
| 1 | 3301153 | TÜRK DİLİ I | `1-yariyil/3301153-turk-dili-i/` | 47 + 33 | 0 |
| 1 | 3301154 | ATATÜRK İLKELERİ VE İNKILAP TARİHİ-1 | `1-yariyil/3301154-ataturk-ilkeleri-ve-inkilap-tarihi-1/` | 53 + 37 | 10 |
| 1 | 3301155 | YABANCI DİL-1 | `1-yariyil/3301155-yabanci-dil-1/` | 47 + 38 | 5 |
| 1 | 3301156 | BİLGİSAYAR MÜHENDİSLİĞİNE GİRİŞ | `1-yariyil/3301156-bilgisayar-muhendisligine-giris/` | 50 + 38 | 8 |
| 1 | 3301157 | İŞ SAĞLIĞI VE GÜVENLİĞİ-1 | `1-yariyil/3301157-is-sagligi-ve-guvenligi-1/` | 49 + 33 | 2 |
| 1 | 3301158 | LİNEER CEBİR | `1-yariyil/3301158-lineer-cebir/` | 47 + 39 | 6 |
| 2 | 3301251 | MATEMATİK-2 | `2-yariyil/3301251-matematik-2/` | 50 + 33 | 3 |
| 2 | 3301252 | FİZİK-2 | `2-yariyil/3301252-fizik-2/` | 47 + 33 | 0 |
| 2 | 3301253 | TÜRK DİLİ II | `2-yariyil/3301253-turk-dili-ii/` | 47 + 37 | 4 |
| 2 | 3301254 | ATATÜRK İLKELERİ VE İNKILAP TARİHİ-2 | `2-yariyil/3301254-ataturk-ilkeleri-ve-inkilap-tarihi-2/` | 47 + 33 | 0 |
| 2 | 3301255 | YABANCI DİL-2 | `2-yariyil/3301255-yabanci-dil-2/` | 53 + 39 | 12 |
| 2 | 3301256 | PROGRAMLAMA DİLİ-1 | `2-yariyil/3301256-programlama-dili-1/` | 47 + 35 | 2 |
| 2 | 3301257 | İŞ SAĞLIĞI VE GÜVENLİĞİ-2 | `2-yariyil/3301257-is-sagligi-ve-guvenligi-2/` | 50 + 38 | 8 |
| 2 | 3301258 | AYRIK MATEMATİK | `2-yariyil/3301258-ayrik-matematik/` | 49 + 33 | 2 |
| 3 | 3301351 | NESNEYE YÖNELİK PROGRAMLAMA DİLİ | `3-yariyil/3301351-nesneye-yonelik-programlama-dili/` | 45 + 34 | 6 |
| 3 | 3301352 | İŞLETİM SİSTEMLERİ | `3-yariyil/3301352-isletim-sistemleri/` | 45 + 28 | 0 |
| 3 | 3301353 | MANTIK DEVRELERİ-1 | `3-yariyil/3301353-mantik-devreleri-1/` | 50 + 28 | 5 |
| 3 | 3301354 | VERİ YAPILARI VE UYGULAMALARI | `3-yariyil/3301354-veri-yapilari-ve-uygulamalari/` | 45 + 32 | 4 |
| 3 | 3301355 | ELEKTRONİK DEVRE ELEMANLARI VE ÖLÇME | `3-yariyil/3301355-elektronik-devre-elemanlari-ve-olcme/` | 45 + 28 | 0 |
| 3 | 3301356 | SAYISAL YÖNTEMLER | `3-yariyil/3301356-sayisal-yontemler/` | 45 + 28 | 0 |
| 3 | 3301357 | iSTATİSTİK VE OLASILIK | `3-yariyil/3301357-istatistik-ve-olasilik/` | 45 + 31 | 3 |
| 4 | 3301451 | MÜHENDİSLİK MATEMATİĞİ | `4-yariyil/3301451-muhendislik-matematigi/` | 45 + 28 | 0 |
| 4 | 3301452 | PROGRAMLAMA DİLİ-2 | `4-yariyil/3301452-programlama-dili-2/` | 45 + 28 | 0 |
| 4 | 3301453 | MANTIK DEVRELERİ-2 | `4-yariyil/3301453-mantik-devreleri-2/` | 45 + 32 | 4 |
| 4 | 3301454 | VERİTABANI YÖNETİM SİSTEMLERİ | `4-yariyil/3301454-veritabani-yonetim-sistemleri/` | 51 + 28 | 6 |
| 4 | 3301455 | YAZILIM MÜHENDİSLİĞİ | `4-yariyil/3301455-yazilim-muhendisligi/` | 49 + 28 | 4 |
| 4 | 3301456 | MOBİL PROGRAMLAMA | `4-yariyil/3301456-mobil-programlama/` | 50 + 28 | 5 |
| 5 | 3301551 | MİKROİŞLEMCİLER VE MİKRODENETLEYİCİLER | `5-yariyil/3301551-mikroislemciler-ve-mikrodenetleyiciler/` | 45 + 35 | 4 |
| 5 | 3301552 | PROGRAMLAMA DİLİ-3 | `5-yariyil/3301552-programlama-dili-3/` | 50 + 37 | 11 |
| 5 | 3301553 | VERİ HABERLEŞMESİ VE AĞLAR | `5-yariyil/3301553-veri-haberlesmesi-ve-aglar/` | 45 + 37 | 6 |
| 5 | 3301554 | TEKNİK İNGİLİZCE | `5-yariyil/3301554-teknik-ingilizce/` | 51 + 36 | 11 |
| 6 | 3301651 | YAPAY ZEKA | `6-yariyil/3301651-yapay-zeka/` | 47 + 35 | 6 |
| 6 | 3301652 | OTOMATA TEORİSİ VE BİÇİMSEL DİLLER | `6-yariyil/3301652-otomata-teorisi-ve-bicimsel-diller/` | 50 + 36 | 10 |
| 6 | 3301653 | GÖRÜNTÜ İŞLEME | `6-yariyil/3301653-goruntu-isleme/` | 49 + 31 | 4 |
| 6 | 3301654 | MÜHENDİSLİK TASARIMI | `6-yariyil/3301654-muhendislik-tasarimi/` | 49 + 35 | 8 |
| 7 | 3301751 | BİLGİSAYAR MÜHENDİSLİĞİ UYGULAMALARI | `7-yariyil/3301751-bilgisayar-muhendisligi-uygulamalari/` | 39 + 36 | 0 |
| 7 | 3301752 | BİLGİSAYAR MİMARİSİ VE ORGANİZASYONU | `7-yariyil/3301752-bilgisayar-mimarisi-ve-organizasyonu/` | 39 + 36 | 0 |
| 7 | 3301753 | VERİ BİLİMİ | `7-yariyil/3301753-veri-bilimi/` | 39 + 36 | 0 |
| 7 | 3301754 | GİRİŞİMCİLİK VE PROJE YÖNETİMİ | `7-yariyil/3301754-girisimcilik-ve-proje-yonetimi/` | 39 + 36 | 0 |