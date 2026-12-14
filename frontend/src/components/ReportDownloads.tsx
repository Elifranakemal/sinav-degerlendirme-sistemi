import { ChevronDown, Download } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { download } from '../api'
import { Button } from './ui'

const formats = [
  { ext: 'pdf', label: 'PDF' },
  { ext: 'xlsx', label: 'Excel' },
  { ext: 'docx', label: 'Word' },
] as const

/**
 * Aynı rapor için tek "İndir" düğmesi; tıklayınca PDF / Excel / Word seçenekleri açılır (`/reports/...` uçları; sunucu üç biçimi aynı içerikten üretir).
 * urls: bir biçimin adresini başka bir uca yönlendirir (ör. öğrenci düzeyli sınav raporu `/exams/{id}/report.xlsx`).
 */
export function ReportDownloads({ path, name, query = '', only, label, urls = {} }: { path: string; name: string; query?: string; only?: string[]; label?: string; urls?: Partial<Record<'pdf' | 'xlsx' | 'docx', string>> }) {
  const [open, setOpen] = useState(false)
  const box = useRef<HTMLSpanElement>(null)

  useEffect(() => {
    if (!open) return
    const close = (e: MouseEvent) => !box.current?.contains(e.target as Node) && setOpen(false)
    document.addEventListener('mousedown', close)
    return () => document.removeEventListener('mousedown', close)
  }, [open])

  return (
    <span ref={box} className="no-print relative inline-block">
      <Button onClick={() => setOpen(!open)} aria-haspopup="menu" aria-expanded={open}>
        <Download className="size-4" /> {label ?? 'İndir'} <ChevronDown className="size-4" />
      </Button>
      {open && (
        <div role="menu" className="absolute right-0 z-20 mt-1 min-w-36 overflow-hidden rounded-lg border border-gray-200 bg-white py-1 shadow-lg">
          {formats.filter((f) => !only || only.includes(f.ext)).map((f) => (
            <button
              key={f.ext}
              role="menuitem"
              className="block w-full px-4 py-2 text-left text-sm hover:bg-gray-100"
              onClick={() => {
                setOpen(false)
                download(urls[f.ext] ?? `/reports/${path}.${f.ext}${query ? `?${query}` : ''}`, `${name}.${f.ext}`)
              }}
            >
              {f.label}
            </button>
          ))}
        </div>
      )}
    </span>
  )
}
