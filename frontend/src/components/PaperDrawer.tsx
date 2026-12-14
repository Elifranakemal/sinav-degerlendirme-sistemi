import { ChevronLeft, ChevronRight, FileText, GripVertical } from 'lucide-react'
import { useEffect, useRef, useState, type ReactNode } from 'react'

const MIN = 300
const KEY = 'sds.paperDrawer'
const maxWidth = () => Math.max(MIN, Math.min(900, Math.round(window.innerWidth * 0.55)))

function load(): { open: boolean; width: number } {
  try {
    const v = JSON.parse(localStorage.getItem(KEY) ?? '')
    return { open: v.open !== false, width: Math.min(maxWidth(), Math.max(MIN, Number(v.width) || 380)) }
  } catch {
    return { open: true, width: 380 }
  }
}

/**
 * Ekranın sağ kenarına yapışık, açılıp kapanan ve sol kenarından sürüklenerek genişletilen panel.
 * Açıkken sayfa içeriği panel genişliği kadar sola itilir, böylece tablo panelin altında kalmaz.
 * Açık/kapalı durumu ve genişlik tarayıcıda hatırlanır.
 */
export default function PaperDrawer({ title, children, onClose }: { title: string; children: ReactNode; onClose?: () => void }) {
  const [{ open: savedOpen, width }, setState] = useState(load)
  // onClose verilmişse panel isteğe bağlıdır: sayfa açar, kapatınca tamamen kalkar (kenarda sekme kalmaz).
  const open = savedOpen || !!onClose
  const [dragging, setDragging] = useState(false)
  const startRef = useRef<{ x: number; w: number } | null>(null)

  useEffect(() => {
    try {
      localStorage.setItem(KEY, JSON.stringify({ open: savedOpen, width }))
    } catch {
      /* depolama kapalıysa hatırlanmaz */
    }
  }, [savedOpen, width])

  // Sayfayı panel kadar sola it; panel kapanınca ya da sayfadan çıkılınca geri al.
  useEffect(() => {
    const body = document.body.style
    body.transition = dragging ? '' : 'padding-right 200ms ease'
    body.paddingRight = open ? `${width}px` : '28px'
    return () => {
      body.paddingRight = ''
      body.transition = ''
    }
  }, [open, width, dragging])

  const onPointerDown = (e: React.PointerEvent) => {
    e.preventDefault()
    ;(e.target as HTMLElement).setPointerCapture(e.pointerId)
    startRef.current = { x: e.clientX, w: width }
    setDragging(true)
  }
  const onPointerMove = (e: React.PointerEvent) => {
    if (!startRef.current) return
    const w = startRef.current.w + (startRef.current.x - e.clientX)
    setState((s) => ({ ...s, width: Math.min(maxWidth(), Math.max(MIN, w)) }))
  }
  const onPointerUp = () => {
    startRef.current = null
    setDragging(false)
  }

  if (!open)
    return (
      <button
        onClick={() => setState((s) => ({ ...s, open: true }))}
        className="no-print fixed top-1/2 right-0 z-30 flex -translate-y-1/2 flex-col items-center gap-2 rounded-l-xl border border-r-0 border-gray-300 bg-white px-1.5 py-4 text-xs font-semibold text-gray-700 shadow-md hover:bg-brand-soft"
        title="Sınav kağıdını aç"
      >
        <ChevronLeft className="size-4" />
        <FileText className="size-4" />
        <span className="[writing-mode:vertical-rl]">{title}</span>
      </button>
    )

  return (
    <aside
      className={`no-print fixed top-0 right-0 bottom-0 z-30 flex flex-col border-l border-gray-200 bg-white shadow-xl ${dragging ? 'select-none' : ''}`}
      style={{ width }}
    >
      {/* Sürükleme tutamacı: sol kenar. */}
      <div
        onPointerDown={onPointerDown}
        onPointerMove={onPointerMove}
        onPointerUp={onPointerUp}
        onPointerCancel={onPointerUp}
        className="group absolute top-0 bottom-0 -left-1.5 z-10 flex w-3 cursor-col-resize items-center justify-center"
        title="Genişliği ayarlamak için sürükleyin"
        role="separator"
        aria-orientation="vertical"
      >
        <span className={`flex h-12 w-3 items-center justify-center rounded-full border border-gray-300 bg-white shadow-sm ${dragging ? 'bg-brand-soft' : 'group-hover:bg-brand-soft'}`}>
          <GripVertical className="size-3 text-gray-500" />
        </span>
      </div>
      <div className="flex items-center justify-between gap-2 border-b border-gray-200 px-3 py-2">
        <span className="text-sm font-semibold">{title}</span>
        <button onClick={onClose ?? (() => setState((s) => ({ ...s, open: false })))} className="rounded-lg p-1.5 text-gray-500 hover:bg-gray-100" title="Paneli kapat" aria-label="Paneli kapat">
          <ChevronRight className="size-4" />
        </button>
      </div>
      <div className="min-h-0 flex-1">{children}</div>
    </aside>
  )
}
