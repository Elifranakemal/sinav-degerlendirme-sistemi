"""Geçmiş dönemler: sınav kağıtları (.docx), soru bankası kodları ve dönem dönem adlandırılmış optik form düzenleri (sabit tohum).

Beş ders (YAPAY ZEKA, VERİ BİLİMİ, PROGRAMLAMA DİLİ-3, VERİ HABERLEŞMESİ VE AĞLAR, BİLGİSAYAR MİMARİSİ) için 2021-2022 … 2025-2026 yılları
ve bu yılın (2026-2027) sınav kağıtları. gecmis-yillar/<yıl>/<ders>/ altına yazar:
- Yeni yıllarda (2021-2022 … 2023-2024; diğer derslerde 2025-2026'ya kadar) sınıf listeleri + vize/final optikleri, o dönemin optik düzeninde;
  YAPAY ZEKA'nın var olan 2024-2025 ve 2025-2026 dosyalarına dokunulmaz.
- Her yıl/ders için vize ve final soru kağıdı (.docx) ve `_kagitlar.json` (soru kodları). Soru kodu "<DERS>-OC<ÖÇ>-<n>":
  aynı kodlu sorular yıllar arasında aynı soru sayılır (aynı metin, aynı şıklar) — soru bankasında yan yana görünür.
- `_optik-sablonlari.json`: dönemlere göre adlandırılmış optik düzenler.
Kullanım: python samples/bilgisayar-muhendisligi/uret_gecmis.py
"""
import json
import random
import re
from pathlib import Path

import openpyxl

from ortak import CORRECT, WRONG, fmt_pts, paper_blocks, topic, tr_upper, write_docx

HERE = Path(__file__).parent
CATALOG = HERE.parent.parent / "backend" / "Sds.Api" / "Data" / "bologna-bilgisayar.json"
PAST = HERE / "gecmis-yillar"
CODES = ["3301651", "3301753", "3301552", "3301553", "3301752"]
ABBR = {"3301651": "YZ", "3301753": "VB", "3301552": "PD3", "3301553": "VHA", "3301752": "BMO"}
YEARS = ["2021-2022", "2022-2023", "2023-2024", "2024-2025", "2025-2026"]
NOW = "2026-2027"
SHIFT = {"2021-2022": -.2, "2022-2023": -.15, "2023-2024": -.1, "2024-2025": -.12, "2025-2026": -.05, NOW: 0}  # başarı yıldan yıla artar

FIRST = ("Ali Ayşe Çağrı Büşra Merve Mehmet Zeynep Emre Selin Burak Esra Kerem Derya Onur Gizem Mert Nazlı Oğuz İrem Furkan Ece Yusuf "
         "Sude Hakan Şeyma Can Melike Umut Gül Barış Ceren Deniz Ebru Fatih Hande Kaan Leyla Murat Pınar").split()
LAST = ("Çetin Aslan Arslan Şahin Çelik Kaya Özdemir Yılmaz Demir Koç Kurt Öztürk Aydın Yıldız Polat Erdem Güneş Akın Tekin Uçar "
        "Bulut Kılıç Doğan Avcı Korkmaz Turan Ekinci Sarı Tuna Yavuz").split()

# Optik düzenleri (sütunlar 0'dan, uç dahil). Düzen yıla göre değişir; 2024-2025 ve sonrası "Eski örnek düzen"dir (seed'deki şablon).
LAYOUTS = {
    "2021-2022": dict(name="2021-2022 Dönemi · Geniş ad alanlı okuyucu", name_=(0, 20), type_=21, no=(22, 30), booklet=31, ans=(32, 131), key="first"),
    "2022-2023": dict(name="2022-2023 Dönemi · Numara başta, anahtar 000000000 satırı", name_=(10, 29), type_=9, no=(0, 8), booklet=30, ans=(31, 130), key="no"),
    "2023-2024": dict(name="2023-2024 Dönemi · Salon alanlı okuyucu", name_=(0, 14), type_=15, no=(16, 24), booklet=25, ans=(26, 125), key="first", extra=(126, 129)),
}
LEGACY = dict(name="Eski örnek düzen (örnek.txt)", name_=(0, 12), type_=13, no=(14, 22), booklet=23, ans=(24, 123), key="first")


def layout(year):
    return LAYOUTS.get(year, LEGACY)


def template_body(year, lo):
    s = dict(name=lo["name"], studentNoStart=lo["no"][0], studentNoEnd=lo["no"][1], examTypeStart=lo["type_"], examTypeEnd=lo["type_"],
             nameStart=lo["name_"][0], nameEnd=lo["name_"][1], bookletStart=lo["booklet"], bookletEnd=lo["booklet"],
             answersStart=lo["ans"][0], answersEnd=lo["ans"][1], firstLineIsAnswerKey=lo["key"] == "first",
             answerKeyStudentNo="000000000" if lo["key"] == "no" else None, isActive=False,
             reason=f"{year} dönemi optik okuyucu çıktı düzeni (geçmiş dönem örnek verisi)")
    if "extra" in lo:
        s.update(extraStart=lo["extra"][0], extraEnd=lo["extra"][1], extraLabel="Salon", extraKind="salon")
    return s


def place(buf, start, end, text):
    t = text[: end - start + 1].ljust(end - start + 1)
    buf[start:end + 1] = list(t)


def optic_line(lo, st, code, answers, booklet="A", key=False):
    buf = [" "] * (max(lo["ans"][1], lo.get("extra", (0, 0))[1]) + 1)
    if key:
        if lo["key"] == "no":
            place(buf, *lo["no"], "000000000")
            place(buf, *lo["name_"], "CEVAP ANAHTARI")
        else:
            place(buf, 0, 13, "CEVAP ANAHTARI")
    else:
        place(buf, *lo["no"], st["no"])
        place(buf, *lo["name_"], tr_upper(st["first"] + st["last"]))
        place(buf, lo["type_"], lo["type_"], code)
        if "extra" in lo:
            place(buf, *lo["extra"], "A101" if st["branch"] == "NÖ" else "B203")
    place(buf, lo["booklet"], lo["booklet"], booklet)
    place(buf, lo["ans"][0], lo["ans"][1], answers)
    return "".join(buf).rstrip() if "extra" not in lo else "".join(buf)


def save_optic(path, lo, key, rows):
    path.write_bytes(("\r\n".join([optic_line(lo, None, "", key, key=True)] + rows) + "\r\n").encode("utf-8"))


def class_list(path, code, name, branch, year, studs):
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.append([f"{code} - {name} - {branch} - {year} Sınıf Listesi"])
    ws.append([])
    ws.append(["Sıra", "Öğrenci No", "Adı", "Soyadı", "Vize", "Final", "Bütünleme"])
    for i, st in enumerate(studs, 1):
        ws.append([i, st["no"], st["first"], st["last"]])
    wb.save(path)


def slug_of(name):
    s = name.replace("İ", "i").replace("I", "ı").lower().translate(str.maketrans("çğıöşüâî", "cgiosuai"))
    return re.sub(r"[^a-z0-9]+", "-", s).strip("-")


def spread(n, items):
    return [items[i * len(items) // n] for i in range(n)]


# Soru gövdesi kalıpları (doğru sorulursa, yanlış sorulursa). Kalıp koddan seçilir: aynı ÖÇ'nin farklı kodlu soruları farklı gövdeli olur,
# böylece yapay zekânın soru–ÖÇ eşleştirmesi tek bir kalıba değil içeriğe bakılarak sınanır.
STEMS = [
    ("“{t}” konusuyla ilgili aşağıdaki ifadelerden hangisi doğrudur?", "“{t}” konusuyla ilgili aşağıdaki ifadelerden hangisi yanlıştır?"),
    ("Bir öğrenci “{t}” konusunu çalışırken aşağıdaki çıkarımlardan birini yapıyor. Hangisi doğru bir çıkarımdır?",
     "Bir öğrenci “{t}” konusunu çalışırken aşağıdaki çıkarımlardan birini yapıyor. Hangisi yanlış bir çıkarımdır?"),
    ("Bir mühendislik projesinde “{t}” konusu uygulanacaktır. Bu uygulamayla ilgili aşağıdakilerden hangisi söylenebilir?",
     "Bir mühendislik projesinde “{t}” konusu uygulanacaktır. Bu uygulamayla ilgili aşağıdakilerden hangisi söylenemez?"),
    ("Dersin “{t}” bölümünde vurgulanan ilkelerle uyumlu olan ifade aşağıdakilerden hangisidir?",
     "Dersin “{t}” bölümünde vurgulanan ilkelerle çelişen ifade aşağıdakilerden hangisidir?"),
    ("Laboratuvar çalışmasında “{t}” ele alınmıştır. Elde edilen bulguların yorumu için aşağıdakilerden hangisi geçerlidir?",
     "Laboratuvar çalışmasında “{t}” ele alınmıştır. Elde edilen bulguların yorumu için aşağıdakilerden hangisi geçersizdir?"),
    ("“{t}” ile ilgili bir tartışmada aşağıdaki görüşlerden hangisi savunulabilir?",
     "“{t}” ile ilgili bir tartışmada aşağıdaki görüşlerden hangisi savunulamaz?"),
    ("Aşağıdakilerden hangisi “{t}” konusunun temel özelliklerinden biridir?", "Aşağıdakilerden hangisi “{t}” konusunun temel özelliklerinden biri değildir?"),
    ("Bir sınavda “{t}” konusundan soru sorulacaktır. Çalışırken aşağıdaki bilgilerden hangisine güvenilebilir?",
     "Bir sınavda “{t}” konusundan soru sorulacaktır. Çalışırken aşağıdaki bilgilerden hangisine güvenilmemelidir?"),
    ("“{t}” konusunda bir problem çözülürken izlenen yolla ilgili hangi ifade yerindedir?",
     "“{t}” konusunda bir problem çözülürken izlenen yolla ilgili hangi ifade yersizdir?"),
    ("Bir ekip arkadaşınız “{t}” konusunu size açıklıyor. Açıklamasındaki hangi cümle doğrudur?",
     "Bir ekip arkadaşınız “{t}” konusunu size açıklıyor. Açıklamasındaki hangi cümle hatalıdır?"),
    ("“{t}” konusuna dair aşağıdaki durum tespitlerinden hangisi isabetlidir?", "“{t}” konusuna dair aşağıdaki durum tespitlerinden hangisi isabetsizdir?"),
    ("Bir teknik raporda “{t}” konusu özetleniyor. Raporda yer alması uygun olan ifade hangisidir?",
     "Bir teknik raporda “{t}” konusu özetleniyor. Raporda yer almaması gereken ifade hangisidir?"),
]


# Gövdeye eklenen giriş cümleleri: kalıp × giriş × konu birleşimi, aynı dersin her koduna ayrı bir gövde verecek kadar çeşit sağlar.
LEADS = ["", "Dönem içinde işlenen konulardan hareketle yanıtlayınız. ", "Soruyu yalnızca verilen bilgilerle sınırlı kalarak yanıtlayınız. ",
         "Teknik terimleri ders boyunca kullanıldığı anlamlarıyla düşününüz. ", "Günlük mühendislik pratiğinden bir durum düşününüz. ",
         "Önceki laboratuvar uygulamalarınızı hatırlayınız. ", "Bu soruda yalnızca tek bir şık doğrudur. ", "Konuyu ders notlarındaki sırasıyla ele alınız. ",
         "Bir ara sınav hazırlığı yaptığınızı varsayınız. ", "Çözümde gereksiz ayrıntıdan kaçınınız. "]
_STEM_OF, _STEM_USED = {}, {}  # kod -> gövde; ders -> kullanılmış gövdeler (kod "<DERS>-OC.." ile başlar)


def stem_for(code, t, ask_true):
    """Aynı kod = aynı gövde (yıllar boyunca), farklı kod = farklı gövde. Kod başına sabit sırada denenir, o dersin kullandığı gövde atlanır."""
    if code in _STEM_OF:
        return _STEM_OF[code]
    used = _STEM_USED.setdefault(code.split("-")[0], set())
    combos = [(ti, li) for ti in range(len(STEMS)) for li in range(len(LEADS))]
    random.Random(f"{code}|gövde").shuffle(combos)
    for ti, li in combos:
        stem = LEADS[li] + STEMS[ti][0 if ask_true else 1].format(t=t)
        if stem not in used:
            used.add(stem)
            _STEM_OF[code] = stem
            return stem
    raise RuntimeError(f"{code}: ders için özgün gövde kalmadı; STEMS/LEADS genişletilmeli")


def pool_question(code, oc, otext, letter):
    """Aynı kod = aynı soru: metin ve şıklar koddan türer; doğru şık, o yılın anahtarındaki harfe yerleşir."""
    r = random.Random(f"{code}|soru")
    ask_true = r.random() < .75
    ok, bad = r.sample(CORRECT, 5), r.sample(WRONG, 5)
    stem = stem_for(code, otext[oc], ask_true)
    right, others = (ok[0], bad[:4]) if ask_true else (bad[0], ok[:4])
    rest = iter(others)
    return stem, {L: right if L == letter else next(rest) for L in "ABCDE"}


def read_key(path, start=24):
    """Anahtar satırının cevap sütunundan sonrası; düzenin cevap başlangıcı yıla göre değişir."""
    return path.read_text(encoding="utf-8").splitlines()[0][start:].strip()


catalog = {c["code"]: c for c in json.loads(CATALOG.read_text(encoding="utf-8"))}
templates, index = [], []
for yr, lo in LAYOUTS.items():
    templates.append(template_body(yr, lo))
(PAST / "_optik-sablonlari.json").write_text(json.dumps(templates, ensure_ascii=False, indent=1), encoding="utf-8")

n_files = 0
for code in CODES:
    c = catalog[code]
    slug, abbr = slug_of(c["name"]), ABBR[code]
    ocs = list(range(1, len(c["outcomes"]) + 1))
    otext = {i: topic(t) for i, t in enumerate(c["outcomes"], 1)}
    crng = random.Random(f"{code}|geçmiş")
    diff = {oc: crng.uniform(-.06, .12) for oc in ocs}
    for oc in crng.sample(ocs, 2):
        diff[oc] = crng.uniform(-.32, -.2)
    for year in YEARS + [NOW]:
        rng = random.Random(f"{code}|{year}")
        folder = PAST / year / f"{code}-{slug}"
        folder.mkdir(parents=True, exist_ok=True)
        lo = layout(year)
        shape = {"Midterm": (20, ocs[: max(2, (len(ocs) + 1) // 2)]), "Final": (25, ocs)}
        if year == NOW:
            # Bu yıl: optik/sınıf listesi zaten bir üst klasörlerde; yalnız kağıt ve kodlar. Anahtar ve ÖÇ eşleşmesi oradakinden alınır.
            src = next(HERE.glob(f"*-yariyil/{code}-*"))
            meta = json.loads((src / "_yukleme.json").read_text(encoding="utf-8"))
            keys = {"Midterm": read_key(src / f"{slug}_vize_A.txt"), "Final": read_key(src / f"{slug}_final_A.txt")}
            qoc = {"Midterm": meta["outcomes"]["Midterm"]["A"], "Final": meta["outcomes"]["Final"]["A"]}
        elif (folder / "_yukleme.json").exists():  # var olan yıl (YAPAY ZEKA 2024-2025 / 2025-2026): dosyalarına dokunma
            meta = json.loads((folder / "_yukleme.json").read_text(encoding="utf-8"))
            keys = {"Midterm": read_key(folder / f"{slug}_vize_A.txt", lo["ans"][0]), "Final": read_key(folder / f"{slug}_final_A.txt", lo["ans"][0])}
            qoc = {"Midterm": meta["outcomes"]["Midterm"]["A"], "Final": meta["outcomes"]["Final"]["A"]}
        else:
            entry = int(year[:4]) - 2  # derse girenler 3. sınıf: giriş yılı = başlangıç yılı - 2
            cohort = {}
            for branch, start, size in (("NÖ", 1, rng.randint(32, 44)), ("İÖ", 501, rng.randint(22, 32))):
                cohort[branch] = [{"no": f"{entry % 100:02d}3301{start + i:03d}", "first": rng.choice(FIRST), "last": rng.choice(LAST), "branch": branch,
                                   "ability": rng.uniform(.3, .9) + SHIFT[year]} for i in range(size)]
                class_list(folder / f"{slug}_sinif-listesi_{'NO' if branch == 'NÖ' else 'IO'}.xlsx", code, c["name"], branch, year, cohort[branch])
            everyone = cohort["NÖ"] + cohort["İÖ"]
            keys, qoc = {}, {}
            for typ, (n, pool) in shape.items():
                qoc[typ] = spread(n, pool)
                keys[typ] = "".join(rng.choice("ABCDE") for _ in range(n))
                rows = []
                for st in everyone:
                    if rng.random() < (.05 if typ == "Midterm" else .04):
                        continue
                    ans = "".join(k if (r := rng.random()) < (p := max(.03, min(.97, st["ability"] + diff[oc]))) else " " if r < p + .04
                                  else rng.choice([x for x in "ABCDE" if x != k]) for k, oc in zip(keys[typ], qoc[typ]))
                    rows.append(optic_line(lo, st, "V" if typ == "Midterm" else "F", ans))
                rows.sort(key=lambda r: r[lo["no"][0]:lo["no"][1] + 1])
                save_optic(folder / f"{slug}_{'vize' if typ == 'Midterm' else 'final'}_A.txt", lo, keys[typ], rows)
                n_files += 1
            (folder / "_yukleme.json").write_text(json.dumps({"code": code, "slug": slug, "semester": c["semester"], "year": year,
                                                              "outcomes": {"Midterm": {"A": qoc["Midterm"]}, "Final": {"A": qoc["Final"]}}}), encoding="utf-8")
            (folder / "README.md").write_text(
                f"# {code} {c['name']} — {year}\n\nGeçmiş yıl verisi (vize + final, tek kitapçık). Optik düzeni: **{lo['name']}**"
                f" (sütunlar: ad {lo['name_'][0]}-{lo['name_'][1]}, tür {lo['type_']}, no {lo['no'][0]}-{lo['no'][1]}, kitapçık {lo['booklet']}, cevap {lo['ans'][0]}+).\n",
                encoding="utf-8")

        # Sınav kağıtları + soru kodları. Havuz: her ÖÇ'nin 3 sabit sorusu (yıllar arası tekrar eder); geri kalanı o yıla özel.
        used, codes_by_type, md = set(), {}, [f"# {code} {c['name']} — {year} sınav kağıtları", "",
                                                "| Sınav | Soru | ÖÇ | Kod | Anahtar |", "|---|---|---|---|---|"]
        for typ, tname, fname in (("Midterm", "Vize", "vize"), ("Final", "Final", "final")):
            qrng = random.Random(f"{code}|{year}|{typ}|kod")
            mc, codes, seen = [], [], set()
            for i, (letter, oc) in enumerate(zip(keys[typ], qoc[typ]), 1):
                pick = f"{abbr}-OC{oc}-{qrng.randint(1, 3)}"
                if qrng.random() > .6 or pick in seen:
                    pick = f"{abbr}-OC{oc}-{year[2:4]}{fname[0].upper()}{i}"
                seen.add(pick)
                stem, opts = pool_question(pick, oc, otext, letter)
                mc.append((i, oc, stem, opts, letter, 100 / len(keys[typ])))
                codes.append(pick)
                md.append(f"| {tname} | {i} | ÖÇ{oc} | {pick} | {letter} |")
            name = f"{slug}_{fname}_A_soru-kagidi.docx"
            write_docx(folder / name, paper_blocks(c, tname, "Çoktan Seçmeli (Kitapçık A)", mc, [], "Optik dosyadaki anahtarla aynıdır.", 90 if typ == "Final" else 60, year))
            codes_by_type[typ] = {"file": name, "codes": codes}
            n_files += 1
        (folder / "_kagitlar.json").write_text(json.dumps({"code": code, "year": year, "exams": codes_by_type}, ensure_ascii=False, indent=1), encoding="utf-8")
        (folder / "SORU-KODLARI.md").write_text("\n".join(md), encoding="utf-8")
        index.append(f"| {year} | {code} | {c['name']} | {lo['name'] if year != NOW else '(bu yıl: Eski örnek düzen)'} |")

(PAST / "README.md").write_text("\n".join([
    "# Geçmiş dönemler (sınav kağıtları, soru kodları, optik düzenleri)", "",
    "`uret_gecmis.py` üretir; elle test içindir (optik şablonu admin/dekan panelinden eklenir). Aynı kodlu sorular yıllar boyunca aynı metindedir; ders sayfasındaki **Soru Bankası**, "
    "bir kodu seçince başarısını yıllara göre yan yana gösterir.", "",
    "## Optik düzenleri", "", "| Dönem | Şablon adı | Ad | Tür | No | Kitapçık | Cevap | Anahtar |", "|---|---|---|---|---|---|---|---|"]
    + [f"| {y} | {l['name']} | {l['name_'][0]}-{l['name_'][1]} | {l['type_']} | {l['no'][0]}-{l['no'][1]} | {l['booklet']} | {l['ans'][0]}-{l['ans'][1]}"
       f"{' + ek alan Salon ' + str(l['extra'][0]) + '-' + str(l['extra'][1]) if 'extra' in l else ''} | "
       f"{'000000000 numaralı satır' if l['key'] == 'no' else 'ilk satır'} |" for y, l in LAYOUTS.items()]
    + ["| 2024-2025 ve sonrası | Eski örnek düzen (örnek.txt) | 0-12 | 13 | 14-22 | 23 | 24-123 | ilk satır |", "",
       "## Ders × yıl", "", "| Yıl | Kod | Ders | Optik düzeni |", "|---|---|---|---|"] + index), encoding="utf-8")
print(f"{len(CODES)} ders, {len(YEARS) + 1} yıl; {n_files} dosya (optik + kağıt).")
