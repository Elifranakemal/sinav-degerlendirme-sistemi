"""Bilgisayar Mühendisliği: her ders ve her sınav türü (vize / final / bütünleme) için ÜÇ sınav biçiminde örnek veri (sabit tohum).

uret.py'nin ürettiği çoktan seçmeli dosyalara (optik .txt, sınıf listeleri) dokunmaz; üstüne, her dersin klasöründe `formatlar/` açar:

- Çoktan seçmeli: mevcut optik dosyanın anahtarına ve ÖÇ eşleşmesine uygun SORU KAĞIDI (.docx) — yapay zekâ anahtarı ve ÖÇ'yi buradan okur.
- Açık uçlu: soru kağıdı (.docx) + soru soru puan Excel'i (Öğrenci No, Ad Soyad, S1 (/puan)…).
- Karma: optik .txt (yalnız çoktan seçmeli kısım, anahtar satırlı) + klasik soruların puan Excel'i (S{n+1}…) + soru kağıdı (.docx).
Her klasörde README.md "beklenen soru → ÖÇ" tablosunu verir: yapay zekâ önerisinin isabeti buna göre sınanır.

Sorular Bologna ÖÇ metinlerinden SENTETİK üretilir (gerçek ders içeriği değil): konu ÖÇ'den gelir, şıklar kalıp cümlelerdir.
Kullanım: python samples/bilgisayar-muhendisligi/uret_formatlar.py
"""
import json
import random
import re
from pathlib import Path

import openpyxl
from ortak import CORRECT, WRONG, OPEN_STEMS, fmt_pts, mc_question, paper_blocks, topic, tr_upper, write_docx

HERE = Path(__file__).parent
YEAR = "2026-2027"
TYPES = {"vize": ("V", "Vize"), "final": ("F", "Final"), "butunleme": ("B", "Bütünleme")}
MC_KEY = {"vize": "Midterm", "final": "Final", "butunleme": "Makeup"}
# Açık uçlu: soru puanları (toplam 100). Karma: çoktan seçmeli sayısı ve soru başına puan + klasik soru puanları (toplam 100).
OPEN = {"vize": [25, 25, 25, 25], "final": [20, 20, 20, 20, 20], "butunleme": [25, 25, 25, 25]}
MIXED = {
    "vize": (12, 5, [15, 15, 10]),
    "final": (16, 4, [12, 12, 12]),
    "butunleme": (12, 5, [15, 15, 10]),
}

def students_of(folder, s):
    out = []
    for branch in ("NO", "IO"):
        ws = openpyxl.load_workbook(folder / f"{s}_sinif-listesi_{branch}.xlsx").active
        for row in list(ws.iter_rows(values_only=True))[3:]:
            if row[1]:
                out.append({"no": str(row[1]), "first": row[2], "last": row[3]})
    return out


def read_key(optic_path):
    first = optic_path.read_text(encoding="utf-8").splitlines()[0]
    return first[24:].strip()


def optic_line(st, code, answers, booklet="A"):
    # Eski örnek düzen: ad 0-12, sınav türü 13, numara 14-22, kitapçık 23, cevaplar 24+
    return f"{tr_upper(st['first'] + st['last'])[:13]:<13}{code}{st['no']:<9}{booklet}{answers}"


def save_optic(path, key, rows, booklet="A"):
    path.write_bytes(("\r\n".join([f"{'CEVAP ANAHTARI':<23}{booklet}{key}"] + rows) + "\r\n").encode("utf-8"))


def mc_answers(rng, ability, key, qoc, diff):
    out = []
    for c, oc in zip(key, qoc):
        r, p = rng.random(), max(.03, min(.97, ability + diff[oc]))
        out.append(c if r < p else " " if r < p + .04 else rng.choice([x for x in "ABCDE" if x != c]))
    return "".join(out)


def open_score(rng, ability, d, points):
    frac = max(0.0, min(1.0, ability + d + rng.gauss(0, .12)))
    if rng.random() < .03:  # soruyu boş bırakan
        return 0
    return round(points * frac * 2) / 2  # yarım puan adımı


def spread(n, outcomes):
    return [outcomes[i * len(outcomes) // n] for i in range(n)]


def table_md(title, rows):
    return [f"**{title}**", "", "| Soru | ÖÇ | Puan | Anahtar |", "|---|---|---|---|"] + [f"| {a} | ÖÇ{b} | {c} | {d} |" for a, b, c, d in rows] + [""]


catalog = sorted(json.loads((HERE.parent.parent / "backend" / "Sds.Api" / "Data" / "bologna-bilgisayar.json").read_text(encoding="utf-8")),
                 key=lambda c: (c["semester"], c["code"]))
total_files, courses = 0, 0
index = []
for c in catalog:
    folder = next(iter(HERE.glob(f"{c['semester']}-yariyil/{c['code']}-*")), None)
    if folder is None or not (folder / "_yukleme.json").exists():
        continue
    s = json.loads((folder / "_yukleme.json").read_text(encoding="utf-8"))["slug"]
    meta = json.loads((folder / "_yukleme.json").read_text(encoding="utf-8"))
    out = folder / "formatlar"
    out.mkdir(exist_ok=True)
    ocs = list(range(1, len(c["outcomes"]) + 1)) or [1]
    otext = {i: topic(t) for i, t in enumerate(c["outcomes"], 1)} or {1: f"{c['name']} dersinin temel konuları"}
    everyone = students_of(folder, s)
    crng = random.Random(f"{c['code']}|öğrenci")
    for st in everyone:
        st["ability"] = crng.uniform(.3, .9)
    diff = {oc: crng.uniform(-.06, .12) for oc in ocs}
    for oc in crng.sample(ocs, 2 if len(ocs) > 5 else 1):
        diff[oc] = crng.uniform(-.3, -.18)
    files, md = [], [f"# {c['code']} {c['name']} — üç sınav biçimi ({YEAR})", "",
                     "Sorular Bologna ÖÇ metinlerinden **sentetik** üretilmiştir (gerçek ders içeriği değil). Sınıf listeleri bir üst klasördedir "
                     "(`_NO.xlsx` + `_IO.xlsx`, ikisi birlikte yüklenir). Aşağıdaki tablolar **beklenen** soru → ÖÇ eşleşmesidir: yapay zekâ önerisini buna göre karşılaştırın.", ""]
    expected = {}

    for tkey, (tcode, tname) in TYPES.items():
        rng = random.Random(f"{c['code']}|{tkey}")
        if tkey == "butunleme":
            weakest = sorted(everyone, key=lambda st: st["ability"])[: max(6, len(everyone) // 6)]
            takers = weakest
        else:
            takers = [st for st in everyone if rng.random() > .04]

        # ---- 1) Çoktan seçmeli: mevcut optiğin anahtarı ve ÖÇ eşleşmesine uygun soru kağıdı(ları)
        booklets = meta["outcomes"][MC_KEY[tkey]]
        for b, qoc in booklets.items():
            optic = folder / f"{s}_{tkey}_{b}.txt"
            key = read_key(optic)
            n = len(qoc)
            mc = []
            for i, (L, oc) in enumerate(zip(key, qoc), 1):
                stem, opts = mc_question(rng, otext[oc], L)
                mc.append((i, oc, stem, opts, L, 100 / n))
            name = f"{s}_{tkey}_{b}_coktan-secmeli_soru-kagidi.docx"
            write_docx(out / name, paper_blocks(c, tname, f"Çoktan Seçmeli (Kitapçık {b})", mc, [], "Optik dosyadaki anahtarla aynıdır.", 60 if tkey != "final" else 90, YEAR))
            files.append(name)
            md += table_md(f"{tname} — çoktan seçmeli, Kitapçık {b} (optik: `../{optic.name}`)", [(no, oc, f"{p:.2f}".rstrip("0").rstrip("."), L) for no, oc, _, _, L, p in mc])
            expected[f"{tkey}-coktan-secmeli-{b}"] = {str(no): oc for no, oc, *_ in mc}

        # ---- 2) Açık uçlu
        pts = OPEN[tkey]
        q_oc = spread(len(pts), ocs)
        open_q = []
        for i, (p, oc) in enumerate(zip(pts, q_oc), 1):
            open_q.append((i, oc, OPEN_STEMS[(i + oc) % len(OPEN_STEMS)].format(t=otext[oc]), p))
        name = f"{s}_{tkey}_acik-uclu_soru-kagidi.docx"
        write_docx(out / name, paper_blocks(c, tname, "Açık Uçlu (Klasik)", [], open_q, "Puanlama: her soru ilgili öğrenme çıktısına göre değerlendirilir.", 75, YEAR))
        files.append(name)
        wb = openpyxl.Workbook()
        ws = wb.active
        ws.append(["Öğrenci No", "Ad Soyad"] + [f"S{no} (/{fmt_pts(p)})" for no, _, _, p in open_q])
        for st in takers:
            ws.append([st["no"], f"{st['first']} {st['last']}"] + [open_score(rng, st["ability"], diff[oc], p) for _, oc, _, p in open_q])
        name = f"{s}_{tkey}_acik-uclu_puanlar.xlsx"
        wb.save(out / name)
        files.append(name)
        md += table_md(f"{tname} — açık uçlu (puanlar: `{name}`, {len(takers)} öğrenci)", [(no, oc, fmt_pts(p), "—") for no, oc, _, p in open_q])
        expected[f"{tkey}-acik-uclu"] = {str(no): oc for no, oc, *_ in open_q}

        # ---- 3) Karma: çoktan seçmeli kısım optikte, klasik sorular Excel'de (numaralar kaldığı yerden)
        n_mc, mc_pts, open_pts = MIXED[tkey]
        half = ocs[: max(2, (len(ocs) + 1) // 2)] if tkey == "vize" else ocs
        mc_oc = spread(n_mc, half)
        key = "".join(rng.choice("ABCDE") for _ in range(n_mc))
        mc = []
        for i, (L, oc) in enumerate(zip(key, mc_oc), 1):
            stem, opts = mc_question(rng, otext[oc], L)
            mc.append((i, oc, stem, opts, L, mc_pts))
        open_oc = [ocs[(len(ocs) - 1 - i) % len(ocs)] for i in range(len(open_pts))]  # klasikler farklı ÖÇ'lerden
        open_q = [(n_mc + i, oc, OPEN_STEMS[(i + oc) % len(OPEN_STEMS)].format(t=otext[oc]), p) for i, (oc, p) in enumerate(zip(open_oc, open_pts), 1)]
        name = f"{s}_{tkey}_karma_soru-kagidi.docx"
        write_docx(out / name, paper_blocks(c, tname, "Karma (Çoktan Seçmeli + Klasik)", mc, open_q,
                                            f"Çoktan seçmeli {n_mc} soru × {fmt_pts(mc_pts)} = {n_mc * mc_pts} puan; klasik sorular {sum(open_pts)} puan.", 75, YEAR))
        files.append(name)
        rows = [optic_line(st, tcode, mc_answers(rng, st["ability"], key, mc_oc, diff)) for st in takers]
        save_optic(out / f"{s}_{tkey}_karma_optik_A.txt", key, sorted(rows, key=lambda r: r[14:23]))
        files.append(f"{s}_{tkey}_karma_optik_A.txt")
        wb = openpyxl.Workbook()
        ws = wb.active
        ws.append(["Öğrenci No", "Ad Soyad"] + [f"S{no} (/{fmt_pts(p)})" for no, _, _, p in open_q])
        for st in takers:
            ws.append([st["no"], f"{st['first']} {st['last']}"] + [open_score(rng, st["ability"], diff[oc], p) for _, oc, _, p in open_q])
        wb.save(out / f"{s}_{tkey}_karma_puanlar.xlsx")
        files.append(f"{s}_{tkey}_karma_puanlar.xlsx")
        md += table_md(f"{tname} — karma (optik: `{s}_{tkey}_karma_optik_A.txt`, klasik puanlar: `{s}_{tkey}_karma_puanlar.xlsx`)",
                       [(no, oc, fmt_pts(p), L) for no, oc, _, L, p in [(m[0], m[1], m[2], m[4], m[5]) for m in mc]] + [(no, oc, fmt_pts(p), "klasik") for no, oc, _, p in open_q])
        expected[f"{tkey}-karma"] = {str(m[0]): m[1] for m in mc} | {str(no): oc for no, oc, *_ in open_q}

    md += ["## Yükleme", "",
           "- **Çoktan seçmeli:** mevcut optik dosyaları (`../<ders>_<tür>_A.txt`) + bu klasörün soru kağıdı (Sınav Dokümanı olarak yükleyin) → yapay zekâ anahtarı okur / ÖÇ önerir.",
           "- **Açık uçlu:** Yeni Sınav Girişi → Açık Uçlu; yalnız sınıf listelerini yükleyin; Soru Yapısı'nda soru sayısı ve puanları tablodaki gibi girin "
           "(soru kağıdı yüklenebilir); Puan Girişi'nde `_acik-uclu_puanlar.xlsx`'i Excel'den yükleyin.",
           "- **Karma:** Yeni Sınav Girişi → Karma; `_karma_optik_A.txt` + sınıf listeleri; Cevap Anahtarı adımında çoktan seçmeli puanını (tablodaki) ve klasik soru puanlarını girin; "
           "Puan Girişi'nde `_karma_puanlar.xlsx`'i yükleyin (klasik soru numaraları çoktan seçmelinin devamıdır).", ""]
    (out / "README.md").write_text("\n".join(md), encoding="utf-8")
    (out / "_formatlar.json").write_text(json.dumps({"code": c["code"], "expectedQuestionOutcomes": expected}, ensure_ascii=False, indent=1), encoding="utf-8")
    total_files += len(files) + 2
    courses += 1
    index.append(f"| {c['semester']} | {c['code']} | {c['name']} | `{folder.parent.name}/{folder.name}/formatlar/` | {len(files)} |")

(HERE / "FORMATLAR.md").write_text("\n".join([
    "# Bilgisayar Mühendisliği — üç sınav biçimi (çoktan seçmeli, açık uçlu, karma)", "",
    "`uret_formatlar.py` her dersin klasörüne `formatlar/` ekler (sabit tohum; `uret.py`'nin dosyalarına dokunmaz). Her ders × her sınav türü "
    "(vize, final, bütünleme) için soru kağıtları (.docx), açık uçlu ve karma sınavın puan Excel'leri ve karma optik dosyası vardır; "
    "sınıf listeleri ve çoktan seçmeli optikler üst klasörde.", "",
    "Yapay zekâ denemesi: soru kağıdını sınava yükleyin → **cevap anahtarı oku** ve **ÖÇ eşleştir**; klasördeki README'nin 'beklenen soru → ÖÇ' tablosuyla karşılaştırın. "
    "Sorular sentetiktir (konu ÖÇ'den, şıklar kalıp cümle).", "",
    "| Yarıyıl | Kod | Ders | Klasör | Dosya |", "|---|---|---|---|---|"] + index), encoding="utf-8")
print(f"{courses} ders, {total_files} dosya.")
