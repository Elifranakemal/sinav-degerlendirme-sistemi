import type { OpticSettings } from '../../api'

type NumKey = 'studentNoStart' | 'studentNoEnd' | 'nameStart' | 'nameEnd' | 'examTypeStart' | 'examTypeEnd' | 'bookletStart' | 'bookletEnd' | 'answersStart' | 'answersEnd' | 'extraStart' | 'extraEnd'
export type OpticFieldName = 'studentNo' | 'name' | 'examType' | 'booklet' | 'answers' | 'extra'
/** Dosyada olmayabilen alanlar: başlangıç -1 ise okunmaz. Eski kayıtta ek alan hiç yoktur (undefined = -1). */
const OPTIONAL: OpticFieldName[] = ['booklet', 'extra']
const absent = (s: OpticSettings, k: OpticFieldName) => OPTIONAL.includes(k) && (s[SPANS[k].start] ?? -1) < 0
/** Boyut kilidi: kilitli alanın genişliği başka bir alan düzenlenirken değişmez (yeri değişebilir). */
export type SizeLocks = Record<OpticFieldName, boolean>
export const DEFAULT_LOCKS: SizeLocks = { studentNo: true, examType: true, booklet: true, name: false, answers: false, extra: false }

const SPANS: Record<OpticFieldName, { start: NumKey; end: NumKey }> = {
  studentNo: { start: 'studentNoStart', end: 'studentNoEnd' },
  name: { start: 'nameStart', end: 'nameEnd' },
  examType: { start: 'examTypeStart', end: 'examTypeEnd' },
  booklet: { start: 'bookletStart', end: 'bookletEnd' },
  answers: { start: 'answersStart', end: 'answersEnd' },
  extra: { start: 'extraStart', end: 'extraEnd' },
}

/** end = Infinity: bitişi verilmemiş cevaplar (satır sonuna kadar). */
export type Span = { key: OpticFieldName; start: number; end: number }

/** Satırdaki alanlar soldan sağa; kitapçık -1 ise yok. */
export function spans(s: OpticSettings): Span[] {
  return (Object.keys(SPANS) as OpticFieldName[])
    .filter((k) => !absent(s, k))
    .map((k) => ({ key: k, start: s[SPANS[k].start], end: k === 'answers' && s.answersEnd < 0 ? Infinity : s[SPANS[k].end] }))
    .sort((a, b) => a.start - b.start)
}

/**
 * Dosyada olmayan (isteğe bağlı) bir alanı açar.
 * - append (varsayılan): alan satırın SONUNA, en sağdaki alanın arkasına eklenir (yazılan sütun daha sağdaysa orası); hiçbir alana binmez.
 *   Cevaplar satır sonuna kadar okunuyorsa ve boyutu kilitli değilse, cevaplara 100 soruluk (formun varsayılanı) sabit bir bitiş verilir
 *   ve yeni alan onun sağına eklenir. Kilitliyse yer açılamaz: alan son sabit alandan sonraya konur, çakışma uyarısı çıkar.
 * - append=false: alan olduğu yerde kalır; yalnız genişliği komşuya binecekse ilk boş aralığa kayar (tür değişince).
 */
export function placeOptional(base: OpticSettings, field: OpticFieldName, width: number, from = 0, locks: SizeLocks = DEFAULT_LOCKS, append = true): OpticSettings {
  let b = base
  const open = spans(b).find((x) => x.key !== field && x.end === Infinity)
  if (append && open && !locks[open.key]) b = { ...b, [SPANS[open.key].end]: open.start + 99 }
  const taken = spans(b).filter((x) => x.key !== field)
  let s: number
  if (append) {
    s = Math.max(Math.max(-1, ...taken.filter((x) => x.end !== Infinity).map((x) => x.end)) + 1, from)
  } else {
    const free = (c: number) => taken.every((x) => c + width - 1 < x.start || c > x.end)
    s = Math.max(0, from)
    while (!free(s) && s < 100000) s++
    if (!free(s)) s = Math.max(-1, ...taken.filter((x) => x.end !== Infinity).map((x) => x.end)) + 1
  }
  return { ...b, [SPANS[field].start]: s, [SPANS[field].end]: s + width - 1 }
}

function write(base: OpticSettings, list: Span[]): OpticSettings {
  const s: OpticSettings = { ...base }
  for (const x of list) {
    s[SPANS[x.key].start] = x.start
    s[SPANS[x.key].end] = x.end === Infinity ? -1 : x.end
  }
  return s
}

/**
 * Bir alanın başlangıcı ya da bitişi değişince yeni optik düzeni. Her zaman düzenlemeye başlamadan önceki düzenden (base)
 * hesaplanır; yazarken ara değerler ("15" yazılırken "1") birikmez.
 * - Başlangıç değişirse alan genişliğini koruyarak taşınır; bitiş değişirse genişler/daralır (başlangıçtan geri gidemez).
 * - cascade: sağdaki alanlar aynı miktarda kayar (boşluklar ve genişlikler korunur). Soldaki alana taşarsa: kilitsiz alanın
 *   bitişi daralır, boyutu kilitli alan ise genişliğini koruyarak sola itilir (onun solundakiler de aynı kurala uyar).
 * - Kitapçık -1 (yok) ise hiçbir kaydırmaya katılmaz; -1'den bir değere geçerse tek sütunluk alan olur.
 */
export function moveField(
  base: OpticSettings,
  field: OpticFieldName,
  edge: 'start' | 'end',
  value: number,
  cascade: boolean,
  locks: SizeLocks = DEFAULT_LOCKS,
  /** Dosyada olmayan alan açılırken kaç sütun yer ayrılacağı (ek alan türünün sütun sayısı); varsayılan 1. */
  width = 1,
): OpticSettings {
  if (OPTIONAL.includes(field) && (value < 0 || absent(base, field))) {
    if (value < 0) return { ...base, [SPANS[field].start]: -1, [SPANS[field].end]: -1 }
    return placeOptional(base, field, width, value, locks)
  }

  const list = spans(base)
  const f = list.find((x) => x.key === field)!
  const os = f.start
  const oe = f.end
  const ns = edge === 'start' ? value : os
  const ne = edge === 'start' ? oe + (value - os) : Math.max(value, os)
  const delta = edge === 'start' ? value - os : ne - oe
  const out = list.map((x) => (x.key === field ? { ...x, start: ns, end: ne } : { ...x }))
  if (!cascade) return write(base, out)

  for (const x of out) if (x.key !== field && x.start > oe) {
    x.start += delta
    x.end += delta
  }
  let limit = ns - 1
  for (const x of out.filter((x) => x.key !== field && x.start < os).sort((a, b) => b.start - a.start)) {
    if (x.end > limit) {
      if (!locks[x.key] && x.start <= limit) x.end = limit
      else {
        const w = x.end - x.start
        x.end = limit
        x.start = limit - w
      }
    }
    limit = x.start - 1
  }
  return write(base, out)
}

/**
 * Kutular sürüklenip yeniden sıralanınca yeni düzen: alanlar yeni sırayla, ilk alanın başladığı sütundan itibaren dizilir.
 * Her alan genişliğini, sıradaki her "yuva" arkasındaki boşluğu korur (ör. Selçuk'taki 9-17 boşluğu yerinde kalır).
 * Bitişsiz cevaplar en sona gelirse yine satır sonuna kadar okunur; araya girerse örnek dosyadaki genişlikle bir bitiş alır.
 */
export function reorder(base: OpticSettings, order: OpticFieldName[], lineLength: number): OpticSettings {
  const list = spans(base)
  const gaps = list.slice(0, -1).map((x, i) => Math.max(0, list[i + 1].start - x.end - 1))
  const width = (x: Span) => (x.end === Infinity ? Math.max(0, lineLength - 1 - x.start) : x.end - x.start)
  let pos = list.length ? list[0].start : 0
  const out = order.map((k, i): Span => {
    const x = list.find((y) => y.key === k)!
    const start = pos
    const end = x.end === Infinity && i === order.length - 1 ? Infinity : start + width(x)
    pos = end + 1 + (gaps[i] ?? 0)
    return { key: k, start, end }
  })
  return write(base, out)
}

/** Sürüklenen kutuyu hedef kutunun soluna/sağına koyunca yeni sıra. */
export function dropOrder(order: OpticFieldName[], dragged: OpticFieldName, target: OpticFieldName, side: 'before' | 'after'): OpticFieldName[] {
  if (dragged === target) return order
  const rest = order.filter((k) => k !== dragged)
  const i = rest.indexOf(target) + (side === 'after' ? 1 : 0)
  return [...rest.slice(0, i), dragged, ...rest.slice(i)]
}
