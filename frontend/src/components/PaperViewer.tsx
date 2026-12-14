import { Download, FileText, Minus, Plus, Search } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { api, download } from '../api'
import { Alert, Spinner } from './ui'

const LENS = 180
const ZOOMS = [1.5, 2, 2.5, 3]
const PAGE_ZOOMS = [50, 75, 100, 150, 200, 300]

/**
 * Sınavın soru kağıdını sayfada gösterir; sayfa yakınlaştırılıp uzaklaştırılabilir, indirilebilir; imlecin altındaki bölge yuvarlak bir mercekte büyütülür.
 * PDF sayfaları görsele çevrilir, .docx HTML'e dönüştürülür, görseller olduğu gibi gösterilir. Eski .doc gösterilemez.
 * Mercek, kağıdın bir kopyasını büyütüp kaydırarak çalışır; bu yüzden üç biçimde de aynıdır.
 */
export default function PaperViewer({ examId, booklet, fileName, question }: { examId: number; booklet: string; fileName: string; question?: number }) {
  const content = useRef<HTMLDivElement>(null)
  const [state, setState] = useState<'loading' | 'ready' | 'unsupported' | 'error'>('loading')
  const [cropped, setCropped] = useState(true)
  const [copy, setCopy] = useState('')
  const [width, setWidth] = useState(0)
  const [point, setPoint] = useState<{ x: number; y: number } | null>(null)
  const [zoom, setZoom] = useState(2)
  const [lensOn, setLensOn] = useState(false)
  const [pageZoom, setPageZoom] = useState(100)

  useEffect(() => {
    let cancelled = false
    const urls: string[] = []
    ;(async () => {
      const ext = fileName.split('.').pop()?.toLowerCase() ?? ''
      if (!['pdf', 'docx', 'png', 'jpg', 'jpeg'].includes(ext)) {
        setState('unsupported')
        return
      }
      const blob = await api.get<Blob>(`/exams/${examId}/document?booklet=${booklet}`)
      const out = document.createElement('div')
      let found = question === undefined
      if (ext === 'pdf') found = await renderPdf(blob, out, urls, () => cancelled, question)
      else if (ext === 'docx') {
        const { renderAsync } = await import('docx-preview')
        await renderAsync(blob, out, out, { inWrapper: false, ignoreWidth: true, ignoreHeight: true, breakPages: true })
        if (question !== undefined) found = cropDocx(out, question)
      } else {
        const url = URL.createObjectURL(blob)
        urls.push(url)
        out.appendChild(pageImage(url))
      }
      if (cancelled || !content.current) return
      content.current.replaceChildren(...Array.from(out.childNodes))
      await waitForImages(content.current)
      if (cancelled || !content.current) return
      setCropped(found)
      setCopy(content.current.innerHTML)
      setWidth(content.current.offsetWidth)
      setState('ready')
    })().catch(() => !cancelled && setState('error'))
    return () => {
      cancelled = true
      urls.forEach((u) => URL.revokeObjectURL(u))
    }
  }, [examId, booklet, fileName, question])

  // Kenar çubuğu açılıp kapanınca vb. genişlik değişirse merceğin kopyası da aynı genişlikte dizilsin.
  useEffect(() => {
    const el = content.current
    if (!el) return
    const ro = new ResizeObserver(() => setWidth(el.offsetWidth))
    ro.observe(el)
    return () => ro.disconnect()
  }, [])

  const move = (e: React.MouseEvent<HTMLDivElement>) => {
    const r = e.currentTarget.getBoundingClientRect()
    setPoint({ x: e.clientX - r.left, y: e.clientY - r.top })
  }

  return (
    <div className="flex h-full flex-col bg-white">
      <div className="flex flex-wrap items-center justify-between gap-2 border-b border-gray-200 px-3 py-2">
        <span className="flex min-w-0 items-center gap-2 text-sm font-semibold">
          <FileText className="size-4 shrink-0 text-gray-500" />
          <span className="truncate" title={fileName}>{fileName}</span>
        </span>
        <div className="flex flex-wrap items-center gap-1 text-sm">
          <button onClick={() => setPageZoom(PAGE_ZOOMS[Math.max(0, PAGE_ZOOMS.indexOf(pageZoom) - 1)])} disabled={pageZoom === PAGE_ZOOMS[0]} className="rounded-lg p-1.5 hover:bg-gray-100 disabled:opacity-30" aria-label="Uzaklaştır" title="Uzaklaştır">
            <Minus className="size-4" />
          </button>
          <span className="w-12 text-center tabular-nums text-gray-600">%{pageZoom}</span>
          <button onClick={() => setPageZoom(PAGE_ZOOMS[Math.min(PAGE_ZOOMS.length - 1, PAGE_ZOOMS.indexOf(pageZoom) + 1)])} disabled={pageZoom === PAGE_ZOOMS[PAGE_ZOOMS.length - 1]} className="rounded-lg p-1.5 hover:bg-gray-100 disabled:opacity-30" aria-label="Yakınlaştır" title="Yakınlaştır">
            <Plus className="size-4" />
          </button>
          <button onClick={() => download(`/exams/${examId}/document?booklet=${booklet}`, fileName)} className="flex items-center gap-1.5 rounded-lg px-2.5 py-1.5 font-semibold hover:bg-gray-100" title="Sınav kağıdını indir">
            <Download className="size-4" /> İndir
          </button>
          <button
            onClick={() => setLensOn(!lensOn)}
            className={`flex items-center gap-1.5 rounded-lg px-2.5 py-1.5 font-semibold ${lensOn ? 'bg-brand-soft text-gray-900' : 'text-gray-500 hover:bg-gray-100'}`}
            title="Büyüteci aç/kapat"
          >
            <Search className="size-4" /> Büyüteç
          </button>
          <button onClick={() => setZoom(ZOOMS[Math.max(0, ZOOMS.indexOf(zoom) - 1)])} disabled={!lensOn || zoom === ZOOMS[0]} className="rounded-lg p-1.5 hover:bg-gray-100 disabled:opacity-30" aria-label="Büyütmeyi azalt">
            <Minus className="size-4" />
          </button>
          <span className="w-10 text-center tabular-nums text-gray-600">{zoom}×</span>
          <button onClick={() => setZoom(ZOOMS[Math.min(ZOOMS.length - 1, ZOOMS.indexOf(zoom) + 1)])} disabled={!lensOn || zoom === ZOOMS[ZOOMS.length - 1]} className="rounded-lg p-1.5 hover:bg-gray-100 disabled:opacity-30" aria-label="Büyütmeyi artır">
            <Plus className="size-4" />
          </button>
        </div>
      </div>
      <div className="min-h-0 flex-1 overflow-auto bg-gray-100 p-2">
        {state === 'loading' && <Spinner label="Sınav kağıdı hazırlanıyor…" />}
        {state === 'unsupported' && <Alert kind="warn">Bu dosya biçimi sayfada gösterilemiyor (eski .doc). Kağıdı PDF, DOCX ya da görsel olarak yeniden yükleyin.</Alert>}
        {state === 'error' && <Alert kind="error">Sınav kağıdı açılamadı.</Alert>}
        {state === 'ready' && question !== undefined && !cropped && <Alert kind="warn">Soru {question} kâğıtta ayrıştırılamadı (görsel ya da numarasız dizgi); kâğıdın tamamı gösteriliyor.</Alert>}
        <div
          className={`relative ${state === 'ready' && lensOn ? 'cursor-none' : ''}`}
          onMouseMove={state === 'ready' && lensOn ? move : undefined}
          onMouseLeave={() => setPoint(null)}
        >
          <div ref={content} className="paper-content bg-white" style={{ width: `${pageZoom}%` }} />
          {state === 'ready' && lensOn && point && (
            <div
              className="pointer-events-none absolute z-10 overflow-hidden rounded-full border-2 border-gray-700 bg-white shadow-xl"
              style={{ width: LENS, height: LENS, left: point.x - LENS / 2, top: point.y - LENS / 2 }}
            >
              <div
                className="paper-content bg-white"
                style={{ width, transformOrigin: '0 0', transform: `translate(${LENS / 2 - point.x * zoom}px, ${LENS / 2 - point.y * zoom}px) scale(${zoom})` }}
                dangerouslySetInnerHTML={{ __html: copy }}
              />
            </div>
          )}
        </div>
      </div>
    </div>
  )
}

function pageImage(src: string) {
  const img = new Image()
  img.src = src
  img.alt = ''
  img.className = 'block w-full border-b border-gray-200 last:border-b-0'
  return img
}

const marker = (n: number) => new RegExp(`^\\s*${n}\\s*[.)]`)

/** Word: "N." ile başlayan paragraftan "N+1." paragrafına kadar olan kısmı bırakır; bulunamazsa kâğıt olduğu gibi kalır. */
function cropDocx(out: HTMLElement, n: number) {
  const ps = Array.from(out.querySelectorAll('p'))
  const from = ps.findIndex((p) => marker(n).test(p.textContent ?? ''))
  if (from < 0) return false
  const to = ps.findIndex((p, i) => i > from && marker(n + 1).test(p.textContent ?? ''))
  const range = document.createRange()
  range.setStartBefore(ps[from])
  if (to >= 0) range.setEndBefore(ps[to])
  else range.setEndAfter(ps[ps.length - 1])
  out.replaceChildren(range.extractContents())
  return true
}

/**
 * Sayfaları 2 kat çözünürlükte çizer ki mercekte büyütülünce de net okunsun.
 * question verilirse yalnız o sorunun bölgesi (sayfa metninde "N." satırından "N+1." satırına) kırpılıp çizilir; bulunamazsa tüm kâğıt çizilir.
 */
async function renderPdf(blob: Blob, out: HTMLElement, urls: string[], cancelled: () => boolean, question?: number) {
  const SCALE = 2
  const pdfjs = await import('pdfjs-dist')
  const { default: workerUrl } = await import('pdfjs-dist/build/pdf.worker.min.mjs?url')
  pdfjs.GlobalWorkerOptions.workerSrc = workerUrl
  const task = pdfjs.getDocument({ data: new Uint8Array(await blob.arrayBuffer()) })
  const pdf = await task.promise
  try {
    // Soru başlangıç/bitiş konumu: sayfa içinde üstten uzaklık (pdf birimi); yalnız sol kenara yakın "N." metinleri sayılır.
    let start: { page: number; top: number } | null = null
    let end: { page: number; top: number } | null = null
    if (question !== undefined) {
      for (let i = 1; i <= pdf.numPages && !end; i++) {
        const page = await pdf.getPage(i)
        const h = page.getViewport({ scale: 1 }).height
        const w = page.getViewport({ scale: 1 }).width
        const items = (await page.getTextContent()).items.filter((t): t is import('pdfjs-dist/types/src/display/api').TextItem => 'str' in t)
        for (const t of items) {
          if (t.transform[4] > w * 0.3) continue
          const at = { page: i, top: h - t.transform[5] - (t.height || 12) }
          if (!start && marker(question).test(t.str)) start = at
          else if (start && !end && marker(question + 1).test(t.str)) end = at
        }
      }
    }
    const from = start?.page ?? 1
    const to = start ? (end?.page ?? pdf.numPages) : pdf.numPages
    for (let i = from; i <= to && !cancelled(); i++) {
      const page = await pdf.getPage(i)
      const viewport = page.getViewport({ scale: SCALE })
      const full = document.createElement('canvas')
      full.width = Math.floor(viewport.width)
      full.height = Math.floor(viewport.height)
      await page.render({ canvas: full, viewport }).promise
      let canvas = full
      if (start) {
        const y0 = i === start.page ? Math.max(0, (start.top - 6) * SCALE) : 0
        const y1 = end && i === end.page ? Math.max(y0 + 1, (end.top - 6) * SCALE) : full.height
        canvas = document.createElement('canvas')
        canvas.width = full.width
        canvas.height = Math.max(1, Math.floor(y1 - y0))
        canvas.getContext('2d')?.drawImage(full, 0, y0, full.width, canvas.height, 0, 0, full.width, canvas.height)
      }
      const png = await new Promise<Blob | null>((ok) => canvas.toBlob(ok, 'image/png'))
      if (!png) continue
      const url = URL.createObjectURL(png)
      urls.push(url)
      out.appendChild(pageImage(url))
    }
    return question === undefined || !!start
  } finally {
    await task.destroy()
  }
}

/** Görseller yüklenmeden merceğin konum hesabı (yükseklikler) tutmaz. */
function waitForImages(el: HTMLElement) {
  const pending = Array.from(el.querySelectorAll('img')).filter((img) => !img.complete)
  return Promise.all(
    pending.map(
      (img) =>
        new Promise<void>((ok) => {
          img.addEventListener('load', () => ok(), { once: true })
          img.addEventListener('error', () => ok(), { once: true })
        }),
    ),
  )
}
