"""Hocanın örnek.txt düzeninde test optik dosyaları üretir (sabit tohum: her çalıştırmada aynı çıktı).

Satır düzeni (0 tabanlı sütun): ad 0-12 | sınav türü 13 (V/F/B) | numara 14-22 | boşluk 23 | cevaplar 24+
İlk satır "CEVAP ANAHTARI" + o kitapçığın anahtarı. Öğrenciler ../demo-sinif-listesi.xlsx'ten alınır.
Kullanım: python samples/optik/uret.py
"""
import random
from pathlib import Path

import openpyxl

HERE = Path(__file__).parent
rng = random.Random(2026)


def tr_upper(s):
    return s.replace("i", "İ").replace("ı", "I").upper()


ws = openpyxl.load_workbook(HERE.parent / "demo-sinif-listesi.xlsx").active
students = [(str(r[1]), tr_upper(f"{r[2]}{r[3]}")) for r in ws.iter_rows(min_row=4, values_only=True) if r[1]]
# Öğrenci başarısı sabit kalsın ki vize, final ve bütünleme birbiriyle tutarlı görünsün.
ability = {no: rng.uniform(0.25, 0.95) for no, _ in students}


def line(name, exam_type, no, answers, booklet="A"):
    # Eski örnek düzen: ad 0-12, sınav türü 13, numara 14-22, kitapçık 23, cevaplar 24+
    return f"{name[:13]:<13}{exam_type}{no:<9}{booklet}{answers}"


def answers_for(no, key):
    out = []
    for k in key:
        r = rng.random()
        if r < ability[no]:
            out.append(k if k in "ABCDE" else rng.choice("ABCDE"))
        elif r < ability[no] + 0.05:
            out.append(" ")  # boş
        else:
            out.append(rng.choice([c for c in "ABCDE" if c != k]))
    return "".join(out)


def save(name, rows, encoding="utf-8"):
    # write_bytes: Windows'ta metin modu \r\n'i \r\r\n'e çevirir.
    (HERE / name).write_bytes(("\r\n".join(rows) + "\r\n").encode(encoding))


def write(name, exam_type, key, who):
    rows = [f"{'CEVAP ANAHTARI':<23}A{key}"] + [line(n, exam_type, no, answers_for(no, key)) for no, n in who]
    save(name, rows)
    return rows


def key(n):
    return "".join(rng.choice("ABCDE") for _ in range(n))


half = len(students) // 2
absent = {students[7][0], students[22][0]}  # sınava girmeyenler: listede var, optikte yok
present = [s for s in students if s[0] not in absent]

# Vize: 20 soru, iki kitapçık (öğrencilerin yarısı A, yarısı B; anahtarlar farklı).
vize_a = write("vize-A.txt", "V", key(20), present[:half])
write("vize-B.txt", "V", key(20), present[half:])
# Aynı vize A dosyası Windows-1254 (ANSI) kodlamasıyla: Türkçe harfler doğru okunmalı.
save("vize-A-ansi.txt", vize_a, encoding="cp1254")

# Final: 25 soru, tek kitapçık, herkes.
write("final-A.txt", "F", key(25), students)

# Bütünleme: 20 soru; finalde zayıf kalan öğrenciler.
weak = sorted(students, key=lambda s: ability[s[0]])[:12]
write("butunleme-A.txt", "B", key(20), weak)

# Hatalı durumlar: her satır bir uç durumu dener (açıklamalar README.md'de).
k = "ABCDE ABCDEABCDEABCD"  # 6. soru anahtarda boş -> iptal sayılır
s = students
edge = [
    f"{'CEVAP ANAHTARI':<23}A{k}",
    line(s[0][1], "V", s[0][0], "ABCDEAABCDEABCDEABCD"),  # tam doğru
    line(s[1][1], "V", s[1][0], "          ABCDEABCDE"),  # ilk 10 soru boş
    line(s[2][1], "V", s[2][0], "A*CDEA*CDEABCDEABCDE"),  # '*' çift işaret
    line(s[3][1], "V", s[3][0], "AFCDEAFCDEABCDEABCDE"),  # 'F' geçersiz işaret
    line(s[4][1], "V", s[4][0], "ABCDE"),  # kısa satır: kalan sorular boş
    line(s[5][1], "V", s[5][0][1:], "ABCDEAABCDEABCDEABCD"),  # numaranın ilk hanesi eksik -> benzer numara eşleşmesi
    line("LİSTEDEYOK", "V", "239999999", "ABCDEAABCDEABCDEABCD"),  # listede olmayan numara
    line(s[6][1], "F", s[6][0], "ABCDEAABCDEABCDEABCD"),  # vize dosyasında final (F) satırı
    line(s[0][1], "V", s[0][0], "EEEEEEEEEEEEEEEEEEEE"),  # aynı numara iki kez
    "",  # boş satır: atlanır
    line(s[8][1], "V", s[8][0], "abcdeaabcdeabcdeabcd"),  # küçük harf: büyük harf gibi okunur
]
save("hatali-durumlar.txt", edge)
print("Üretildi:", ", ".join(sorted(p.name for p in HERE.glob("*.txt"))))
