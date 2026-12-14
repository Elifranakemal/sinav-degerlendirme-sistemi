"""Bilgisayar Mühendisliği: yarıyıl yarıyıl, ders ders elle yüklemelik çoktan seçmeli sınav dosyaları (sabit tohum, çıktı hep aynı).

- Dersler ve ÖÇ'ler Bologna'dan (backend/Sds.Api/Data/bologna-bilgisayar.json), her ders kendi yarıyıl klasöründe.
- Her sınıfın normal öğretim (NÖ) ve ikinci öğretim (İÖ) şubesi ayrı listedir; bazı derslerde üst sınıflardan alttan alanlar var.
- Optik düzeni hocaların örnek.txt'si (ad 0-12, tür 13, numara 14-22, boşluk, cevaplar 24+; ilk satır CEVAP ANAHTARI).
  Bir kitapçığın optiğinde iki şubenin öğrencileri birlikte; sınava girerken iki sınıf listesi birden yüklenir.
- Her vizede bir öğrenci optikte bilerek yok (okuyucu okumamış): kağıdındaki işaretlemeler dersin README'sinde,
  Veri Eşleştirme > Sınava Girmeyenler > Cevapları Gir ile denenir.
Kullanım: python samples/bilgisayar-muhendisligi/uret.py
"""
import json
import random
import re
from pathlib import Path

import openpyxl

HERE = Path(__file__).parent
CATALOG = HERE.parent.parent / "backend" / "Sds.Api" / "Data" / "bologna-bilgisayar.json"
YEAR = "2026-2027"
rng = random.Random(2029)

NO_EXAM = {"3301851", "3301852", "3301853"}  # işletmede mesleki eğitim, stajlar: sınav yok
FIRST = ("Elif Ali Ayşe Çağrı Büşra Merve Mehmet Zeynep Emre Selin Burak Esra Kerem Derya Onur Gizem Mert Nazlı Oğuz İrem "
         "Furkan Ece Yusuf Sude Hakan Şeyma Can Melike Umut Gül Barış Ceren Deniz Ebru Fatih Hande Kaan Leyla Murat Pınar").split()
LAST = ("Çetin Aslan Arslan Şahin Çelik Kaya Özdemir Yılmaz Demir Koç Kurt Öztürk Aydın Yıldız Polat Erdem Güneş Akın Tekin Uçar "
        "Bulut Kılıç Doğan Avcı Korkmaz Turan Ekinci Sarı Tuna Yavuz").split()


def tr_upper(s):
    return s.replace("i", "İ").replace("ı", "I").upper()


def slug(name):
    s = name.replace("İ", "i").replace("I", "ı").lower().translate(str.maketrans("çğıöşüâî", "cgiosuai"))
    return re.sub(r"[^a-z0-9]+", "-", s).strip("-")


used_names = set()


def people(n):
    out = []
    while len(out) < n:
        p = (rng.choice(FIRST), rng.choice(LAST))
        if p not in used_names:
            used_names.add(p)
            out.append(p)
    return out


# Sınıf (1-4) x şube. Numara: giriş yılı (2 hane) + 33 (fakülte) + 01 (bölüm) + sıra; İÖ sırası 501'den başlar.
groups = {}
for year in range(1, 5):
    entry = 27 - year  # 2026-2027'de 1. sınıf 2026 girişli
    for branch, start, size in [("NÖ", 1, rng.randint(36, 48)), ("İÖ", 501, rng.randint(26, 38))]:
        groups[(year, branch)] = [
            {"no": f"{entry}3301{start + i:03d}", "first": f, "last": l, "ability": rng.uniform(.3, .9)}
            for i, (f, l) in enumerate(people(size))
        ]


def blocks(n, outcomes):
    return [outcomes[i * len(outcomes) // n] for i in range(n)]


def key(n):
    return "".join(rng.choice("ABCDE") for _ in range(n))


def answers_for(st, k, qoc, diff):
    out = []
    for c, oc in zip(k, qoc):
        r, p = rng.random(), max(.03, min(.97, st["ability"] + diff[oc]))
        out.append(c if r < p else " " if r < p + .04 else rng.choice([x for x in "ABCDE" if x != c]))
    return "".join(out)


def line(st, exam_type, answers, booklet="A"):
    # Eski örnek düzen: ad 0-12, sınav türü 13, numara 14-22, kitapçık 23, cevaplar 24+
    return f"{tr_upper(st['first'] + st['last'])[:13]:<13}{exam_type}{st['no']:<9}{booklet}{answers}"


def save_optic(path, k, rows, booklet="A"):
    # Anahtar satırı da kitapçığını taşır (23. sütun). write_bytes: Windows'ta metin modu \r\n'i \r\r\n'e çevirir.
    path.write_bytes(("\r\n".join([f"{'CEVAP ANAHTARI':<23}{booklet}{k}"] + rows) + "\r\n").encode("utf-8"))


def class_list(path, code, name, branch, students):
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.append([f"{code} - {name} - {branch} - {YEAR} Sınıf Listesi"])
    ws.append([])
    ws.append(["Sıra", "Öğrenci No", "Adı", "Soyadı", "Vize", "Final", "Bütünleme"])
    for i, st in enumerate(students, 1):
        ws.append([i, st["no"], st["first"], st["last"]])
    wb.save(path)


def ranges(qoc):
    by = {}
    for q, oc in enumerate(qoc, 1):
        by.setdefault(oc, []).append(q)
    out = {}
    for oc, qs in by.items():
        parts, start = [], qs[0]
        for a, b in zip(qs, qs[1:] + [None]):
            if b != a + 1:
                parts.append(f"{start}" if start == a else f"{start}-{a}")
                start = b
        out[oc] = ", ".join(parts)
    return out


def table(title, qoc):
    r = ranges(qoc)
    return [f"**{title}**", "", "| ÖÇ | Sorular |", "|---|---|"] + [f"| ÖÇ{oc} | {r[oc]} |" for oc in sorted(r)] + [""]


catalog = sorted(json.loads(CATALOG.read_text(encoding="utf-8")), key=lambda c: (c["semester"], c["code"]))
index = []
for c in catalog:
    if c["code"] in NO_EXAM:
        continue
    year = (c["semester"] + 1) // 2
    sem_dir = HERE / f"{c['semester']}-yariyil"
    folder = sem_dir / f"{c['code']}-{slug(c['name'])}"
    folder.mkdir(parents=True, exist_ok=True)
    s = slug(c["name"])
    # Bologna'da ÖÇ'si girilmemiş ders (İSG-2): tek ÖÇ varsayılır, hoca 5. adımda kendisi ekler.
    ocs = list(range(1, len(c["outcomes"]) + 1)) or [1]

    # Şubeler: o sınıfın öğrencileri + (bazı derslerde) üst sınıflardan alttan alanlar, aynı şubeden.
    branches, repeaters = {}, []
    for branch in ("NÖ", "İÖ"):
        studs = list(groups[(year, branch)])
        older = [st for y in range(year + 1, 5) for st in groups[(y, branch)] if st["ability"] < .55]
        if older and rng.random() < .6:
            extra = rng.sample(older, min(len(older), rng.randint(2, 6)))
            studs += extra
            repeaters += [(branch, st) for st in extra]
        branches[branch] = studs
    everyone = branches["NÖ"] + branches["İÖ"]
    noise = {st["no"]: rng.uniform(-.08, .08) for st in everyone}  # derse özgü küçük sapma
    diff = {oc: rng.uniform(-.06, .12) for oc in ocs}
    weak = rng.sample(ocs, 2 if len(ocs) > 5 else 1)
    for oc in weak:
        diff[oc] = rng.uniform(-.32, -.2)

    def ab(st):
        return {**st, "ability": st["ability"] + noise[st["no"]]}

    for branch, studs in branches.items():
        class_list(folder / f"{s}_sinif-listesi_{'NO' if branch == 'NÖ' else 'IO'}.xlsx", c["code"], c["name"], branch, studs)

    # Vize: 20 soru, dönemin ilk yarısının ÖÇ'leri, A/B kitapçık (B'de aynı konular karışık sırada).
    first_half = ocs[: max(2, (len(ocs) + 1) // 2)]
    vize = {"A": blocks(20, first_half)}
    vize["B"] = vize["A"][:]
    rng.shuffle(vize["B"])
    absent = set(rng.sample([st["no"] for st in everyone], rng.randint(2, 4)))
    takers = [st for st in everyone if st["no"] not in absent]
    rng.shuffle(takers)
    unread = takers[0]  # sınava girdi ama optik okumadı
    keys = {b: key(20) for b in "AB"}
    unread_booklet, unread_answers = None, None
    for i, b in enumerate("AB"):
        rows = []
        for st in takers[i::2]:
            ans = answers_for(ab(st), keys[b], vize[b], diff)
            if st is unread:
                unread_booklet, unread_answers = b, ans
                continue
            rows.append(line(st, "V", ans, b))
        rows.sort(key=lambda r: r[14:23])
        save_optic(folder / f"{s}_vize_{b}.txt", keys[b], rows, b)

    final = blocks(25, ocs)
    fk = key(25)
    fin_takers = [st for st in everyone if rng.random() > .04]
    fin_rows = [line(st, "F", answers_for(ab(st), fk, final, diff)) for st in fin_takers]
    save_optic(folder / f"{s}_final_A.txt", fk, sorted(fin_rows, key=lambda r: r[14:23]))
    makeup = blocks(20, ocs)
    mk = key(20)
    weakest = sorted(everyone, key=lambda st: ab(st)["ability"])[: max(6, len(everyone) // 6)]
    save_optic(folder / f"{s}_butunleme_A.txt", mk, sorted((line(st, "B", answers_for(ab(st), mk, makeup, diff)) for st in weakest), key=lambda r: r[14:23]))
    quiz = blocks(10, first_half)
    qk = key(10)
    save_optic(folder / f"{s}_quiz.txt", qk, sorted((line(st, "V", answers_for(ab(st), qk, quiz, diff)) for st in takers), key=lambda r: r[14:23]))

    wb = openpyxl.Workbook()
    wb.active.append(["Öğrenci No", "Proje Notu"])
    for st in everyone:
        wb.active.append([st["no"], round(min(100, max(30, (ab(st)["ability"] + .15) * 100 + rng.gauss(0, 8))))])
    wb.save(folder / f"{s}_proje.xlsx")

    rep = ", ".join(f"{st['no']} {st['first']} {st['last']} ({b})" for b, st in repeaters) or "yok"
    shown = "".join(a if a != " " else "–" for a in unread_answers)
    lines = [
        f"# {c['code']} {c['name']} ({c['semester']}. yarıyıl, {year}. sınıf)", "",
        f"- Şubeler: NÖ {len(branches['NÖ'])}, İÖ {len(branches['İÖ'])} öğrenci (iki sınıf listesini birlikte yükleyin).",
        f"- Alttan alanlar: {rep}.",
        f"- Vizeye girmeyen: {', '.join(sorted(absent))}.",
        f"- **Optikte çıkmayan:** {unread['no']} {unread['first']} {unread['last']} — kitapçık {unread_booklet}, kağıttaki işaretlemeler: `{shown}` (– = boş).",
        f"- Bilerek zayıf ÖÇ: {', '.join(f'ÖÇ{o}' for o in sorted(weak))}.", "",
        "## Dosyalar", "",
        f"`{s}_vize_A.txt` + `{s}_vize_B.txt`, `{s}_final_A.txt`, `{s}_butunleme_A.txt`, "
        f"`{s}_sinif-listesi_NO.xlsx` + `{s}_sinif-listesi_IO.xlsx`, `{s}_proje.xlsx`, `{s}_quiz.txt` (Ek Not Türü: Quiz).", "",
        "## Öğrenme çıktıları", "",
    ] + ([f"{i}. {o}" for i, o in enumerate(c["outcomes"], 1)] or
         ["Bologna'da bu dersin ÖÇ'si yok: 5. adımda \"Yeni Öğrenme Çıktısı Ekle\" ile bir ÖÇ ekleyip bütün soruları ona bağlayın."]
         ) + ["", "## 5. adımda işaretlenecek soru → ÖÇ", ""]
    lines += table("Vize — Kitapçık A", vize["A"]) + table("Vize — Kitapçık B", vize["B"])
    lines += table("Final", final) + table("Bütünleme", makeup) + table("Quiz", quiz)
    (folder / "README.md").write_text("\n".join(lines), encoding="utf-8")
    # README'deki tabloların makine okunur hali.
    (folder / "_yukleme.json").write_text(json.dumps({
        "code": c["code"], "slug": s, "semester": c["semester"], "year": YEAR,
        "outcomes": {"Midterm": vize, "Final": {"A": final}, "Makeup": {"A": makeup}}, "quiz": quiz,
        "unread": {"no": unread["no"], "booklet": unread_booklet, "answers": unread_answers},
    }, ensure_ascii=False), encoding="utf-8")
    index.append((c["semester"], f"| {c['semester']} | {c['code']} | {c['name']} | `{sem_dir.name}/{folder.name}/` | "
                                 f"{len(branches['NÖ'])} + {len(branches['İÖ'])} | {len(repeaters)} |"))

# Geçmiş yıllar (yalnız YAPAY ZEKA, Geçmiş Yıllar ekranı için): vize + final, başarı yıldan yıla artıyor.
# 2025-2026'da dersi alanlar bugünkü 4. sınıf (2023 girişli); 2024-2025'tekiler mezun (2022 girişli).
# Sona eklendi ki yukarıdaki dosyalar aynı kalsın.
yz = next(c for c in catalog if c["code"] == "3301651")
yz_ocs = list(range(1, len(yz["outcomes"]) + 1))
for past_year, shift, cohort in [
    ("2024-2025", -.12, {b: [{"no": f"22{st['no'][2:]}", "first": f, "last": l, "ability": rng.uniform(.3, .9)}
                             for st, (f, l) in zip(groups[(4, b)], people(len(groups[(4, b)])))] for b in ("NÖ", "İÖ")}),
    ("2025-2026", -.05, {b: groups[(4, b)] for b in ("NÖ", "İÖ")}),
]:
    folder = HERE / "gecmis-yillar" / past_year / "3301651-yapay-zeka"
    folder.mkdir(parents=True, exist_ok=True)
    diff = {oc: rng.uniform(-.06, .12) for oc in yz_ocs}
    for oc in (4, 7):
        diff[oc] = rng.uniform(-.32, -.2)
    everyone = cohort["NÖ"] + cohort["İÖ"]
    for branch, studs in cohort.items():
        class_list(folder / f"yapay-zeka_sinif-listesi_{'NO' if branch == 'NÖ' else 'IO'}.xlsx", "3301651", yz["name"], branch, studs)
    shifted = {st["no"]: {**st, "ability": st["ability"] + shift} for st in everyone}
    vize_oc = blocks(20, yz_ocs[:5])
    vk = key(20)
    save_optic(folder / "yapay-zeka_vize_A.txt", vk, sorted((line(st, "V", answers_for(shifted[st["no"]], vk, vize_oc, diff))
                                                            for st in everyone if rng.random() > .05), key=lambda r: r[14:23]))
    final_oc = blocks(25, yz_ocs)
    fk = key(25)
    save_optic(folder / "yapay-zeka_final_A.txt", fk, sorted((line(st, "F", answers_for(shifted[st["no"]], fk, final_oc, diff))
                                                             for st in everyone if rng.random() > .04), key=lambda r: r[14:23]))
    (folder / "_yukleme.json").write_text(json.dumps({
        "code": "3301651", "slug": "yapay-zeka", "semester": 6, "year": past_year,
        "outcomes": {"Midterm": {"A": vize_oc}, "Final": {"A": final_oc}},
    }), encoding="utf-8")
    (folder / "README.md").write_text(
        f"# 3301651 YAPAY ZEKA — {past_year}\n\nGeçmiş yıl verisi (vize + final, tek kitapçık). "
        f"Ders sayfasındaki Geçmiş Yıllar tablosunda görünür.\n", encoding="utf-8")

(HERE / "README.md").write_text("\n".join([
    "# Bilgisayar Mühendisliği — örnek sınavlar (çoktan seçmeli)", "",
    f"Akademik yıl {YEAR}. Yalnız elle test içindir: istediğiniz dersin sınavını arayüzden yükleyip deneyin (hoca/ders bilgileri Bologna'dan gelir).",
    "Yeniden üretmek: `python samples/bilgisayar-muhendisligi/uret.py` (sabit tohum, çıktı hep aynı).", "",
    "## Bir dersi yükleme", "",
    "1. Ders → Vize → Yeni Sınav Girişi → Çoktan Seçmeli.",
    "2. Dosya Yükleme: `<ders>_vize_A.txt` (Kitapçık A) + **Kitapçık Dosyası Ekle** ile `<ders>_vize_B.txt` (Kitapçık B); sınıf listesi olarak `_NO.xlsx` ve `_IO.xlsx` ikisi birden → Yükle ve İlerle.",
    "3. Cevap Anahtarı otomatik gelir → Uygula → İleri.",
    "4. Veri Eşleştirme → **Sınava Girmeyenler**: README'de \"optikte çıkmayan\" yazan öğrenciye **Cevapları Gir** ile kağıttaki işaretlemeleri girin; isterseniz birini **Kaldı** işaretleyin.",
    "5. Not Düzenleme: `<ders>_proje.xlsx` (Ek Not Türü: Proje, pay ör. %20) ya da Quiz + `<ders>_quiz.txt`; bonus için öğrenci seçip Bonus Ekle; sütun başlıklarıyla sıralayın.",
    "6. Öğrenme Çıktıları: dersin README'sindeki tabloya göre işaretleyin → Kaydet ve Analizi Gör.",
    "7. Final (`_final_A.txt`) ve Bütünleme (`_butunleme_A.txt`) için aynısı; ikisi tamamlanınca Dönem Değerlendirme açılır.", "",
    "Numara: giriş yılı + 33 (fakülte) + 01 (bölüm) + sıra; İÖ sırası 501'den başlar (ör. 243301512).", "",
    "| Yarıyıl | Kod | Ders | Klasör | NÖ + İÖ | Alttan alan |", "|---|---|---|---|---|---|",
] + [row for _, row in index]), encoding="utf-8")
print(f"{len(index)} ders üretildi.")
