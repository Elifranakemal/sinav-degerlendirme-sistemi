"""uret_formatlar.py ve uret_gecmis.py'nin ortak yardımcıları: .docx yazımı, sentetik soru üretimi."""
import re
import zipfile
from xml.sax.saxutils import escape

CORRECT = [
    "Temel kavramları tanımlanıp örneklerle açıklanabilir.",
    "İlgili yöntemler adım adım uygulanarak çözüme ulaşılır.",
    "Sonuçlar yorumlanırken varsayımlar ve sınırlılıklar dikkate alınır.",
    "Doğru çözüm için ilgili kural ve tanımlar birlikte kullanılır.",
    "Problemin gereksinimlerine uygun yöntem seçilip gerekçelendirilir.",
    "Elde edilen sonuç, yapılan işlemlerle tutarlı olarak doğrulanabilir.",
]
WRONG = [
    "Yalnızca ezberlenerek uygulanabilir, mantığı açıklanamaz.",
    "Hiçbir koşulda uygulamada kullanılmaz.",
    "Diğer konularla hiçbir ilişkisi kurulamaz.",
    "Sonuçların doğrulanmasına gerek yoktur.",
    "Tanımlar bilinmeden de aynı sonuca ulaşılır.",
    "Yalnızca tek bir özel durum için geçerlidir.",
    "Gerekçe göstermeden herhangi bir yöntem seçilebilir.",
    "Varsayımların hiçbir etkisi yoktur.",
]
OPEN_STEMS = [
    "“{t}” ile ilgili temel kavramları açıklayınız ve bir örnek veriniz.",
    "“{t}” konusunda bir problem seçerek çözüm adımlarını gerekçeleriyle yazınız.",
    "“{t}” için kullanılan yöntemleri karşılaştırınız; hangisini hangi durumda tercih edersiniz?",
    "“{t}” kapsamında yapılan işlemlerin doğruluğunu nasıl kontrol edersiniz? Örnekle gösteriniz.",
]


def topic(text):
    """ÖÇ cümlesinden konu: sondaki yeterlik fiili ("…edebilir", "…bilme") atılır."""
    words = text.strip().rstrip(".").split()
    if len(words) > 3 and re.search(r"(abil|ebil)", words[-1]):
        words = words[:-1]
    return " ".join(words)


def tr_upper(s):
    return s.replace("i", "İ").replace("ı", "I").upper()


def fmt_pts(p):
    return str(int(p)) if float(p).is_integer() else str(p)


# ---------- .docx (bağımlılıksız): başlık, paragraf, tablo ----------

def _p(text, bold=False, size=22):
    rpr = f'<w:rPr>{"<w:b/>" if bold else ""}<w:sz w:val="{size}"/></w:rPr>'
    return f'<w:p><w:r>{rpr}<w:t xml:space="preserve">{escape(text)}</w:t></w:r></w:p>'


def _table(rows):
    b = "".join(f'<w:{s} w:val="single" w:sz="4"/>' for s in ("top", "left", "bottom", "right", "insideH", "insideV"))
    out = [f"<w:tbl><w:tblPr><w:tblBorders>{b}</w:tblBorders></w:tblPr>"]
    for r in rows:
        out.append("<w:tr>" + "".join(f'<w:tc><w:p><w:r><w:t xml:space="preserve">{escape(str(c))}</w:t></w:r></w:p></w:tc>' for c in r) + "</w:tr>")
    out.append("</w:tbl>")
    return "".join(out)


def write_docx(path, blocks):
    body = []
    for kind, val in blocks:
        body.append(_p(val, bold=True, size=30) if kind == "h1" else _p(val, bold=True, size=24) if kind == "h2" else _table(val) if kind == "table" else _p(val))
    doc = ('<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
           '<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>' + "".join(body) + "</w:body></w:document>")
    ct = ('<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
          '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/>'
          '<Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>')
    rels = ('<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
            '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>')
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr("[Content_Types].xml", ct)
        z.writestr("_rels/.rels", rels)
        z.writestr("word/document.xml", doc)


# ---------- soru üretimi ----------

def mc_question(rng, t, correct_letter):
    """Çoktan seçmeli: 'doğrudur' sorusunda doğru şık anahtardaki harfte; 'yanlıştır' sorusunda yanlış ifade o harfte."""
    ask_true = rng.random() < .75
    pool_ok, pool_bad = rng.sample(CORRECT, 5), rng.sample(WRONG, 5)
    opts = {}
    if ask_true:
        stem = f"“{t}” konusuyla ilgili aşağıdaki ifadelerden hangisi doğrudur?"
        right, others = pool_ok[0], pool_bad[:4]
    else:
        stem = f"“{t}” konusuyla ilgili aşağıdaki ifadelerden hangisi yanlıştır?"
        right, others = pool_bad[0], pool_ok[:4]
    rest = iter(others)
    for L in "ABCDE":
        opts[L] = right if L == correct_letter else next(rest)
    return stem, opts


def paper_blocks(c, tname, fmt_name, mc, open_q, key_note, duration, year):
    """mc: [(no, ÖÇ, stem, opts, harf, puan)], open_q: [(no, ÖÇ, metin, puan)]."""
    b = [("h1", f"{c['code']} {c['name']}"), ("h2", f"{year} — {tname} Sınavı — {fmt_name}"),
         ("p", f"Süre: {duration} dakika. Her sorunun puanı yanında yazılıdır. Başarılar dilerim."), ("p", "")]
    if mc:
        b.append(("h2", "Çoktan seçmeli sorular"))
        for no, oc, stem, opts, _, pts in mc:
            b.append(("p", f"{no}. ({fmt_pts(pts)} puan) {stem}"))
            for L in "ABCDE":
                b.append(("p", f"{L}) {opts[L]}"))
    if open_q:
        b.append(("h2", "Klasik (açık uçlu) sorular"))
        for no, oc, text, pts in open_q:
            b.append(("p", f"{no}. ({fmt_pts(pts)} puan) {text}"))
            b.append(("p", ""))
    if mc:
        b.append(("h2", "CEVAP ANAHTARI"))
        b.append(("table", [["Soru", "Cevap"]] + [[no, L] for no, _, _, _, L, _ in mc]))
    b.append(("p", key_note))
    return b


