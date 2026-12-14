import { ChevronDown, Search } from 'lucide-react'
import { useId, useMemo, useRef, useState } from 'react'

export interface OutcomeOption {
  key: string
  /** Derse eklenmiş çıktılarda "ÖÇ3" gibi etiket; Bologna'dan henüz eklenmemişlerde yok. */
  tag?: string
  description: string
}

const fold = (s: string) => s.toLocaleLowerCase('tr-TR').normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/ı/g, 'i')

/**
 * Dersin öğrenme çıktıları için aranabilir açılır liste. Yazılan her kelime açıklamada (Türkçe harf ve
 * büyük/küçük harf farkı gözetmeden) geçmelidir; liste yazdıkça daralır. Klavyeyle ↑ ↓ Enter Esc.
 */
export default function OutcomePicker({
  options,
  onPick,
  disabled,
  placeholder = 'Öğrenme çıktısı ara ve seç…',
  customLabel,
}: {
  options: OutcomeOption[]
  onPick: (o: OutcomeOption | { custom: string }) => void
  disabled?: boolean
  placeholder?: string
  /** Verilirse listede bulunmayan bir metni yeni çıktı olarak eklemeye izin verir. */
  customLabel?: string
}) {
  const [text, setText] = useState('')
  const [open, setOpen] = useState(false)
  const [active, setActive] = useState(0)
  const listId = useId()
  const listRef = useRef<HTMLUListElement>(null)

  const filtered = useMemo(() => {
    const words = fold(text).split(/\s+/).filter(Boolean)
    return options.filter((o) => {
      const hay = fold(`${o.tag ?? ''} ${o.description}`)
      return words.every((w) => hay.includes(w))
    })
  }, [options, text])
  const canCustom = !!customLabel && text.trim().length > 0 && filtered.length === 0

  const pick = (i: number) => {
    if (canCustom) onPick({ custom: text.trim() })
    else if (filtered[i]) onPick(filtered[i])
    else return
    setText('')
    setActive(0)
  }

  const onKey = (e: React.KeyboardEvent) => {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault()
      setOpen(true)
      const n = Math.max(1, filtered.length)
      const next = (active + (e.key === 'ArrowDown' ? 1 : n - 1)) % n
      setActive(next)
      listRef.current?.children[next]?.scrollIntoView({ block: 'nearest' })
    } else if (e.key === 'Enter') {
      e.preventDefault()
      pick(active)
    } else if (e.key === 'Escape') setOpen(false)
  }

  return (
    <div className="relative" onBlur={(e) => !e.currentTarget.contains(e.relatedTarget) && setOpen(false)}>
      <div className={`flex items-center gap-2 rounded-xl border bg-white px-3 ${open ? 'border-brand ring-2 ring-brand/30' : 'border-gray-200'}`}>
        <Search className="size-4 shrink-0 text-gray-400" />
        <input
          value={text}
          disabled={disabled}
          onChange={(e) => {
            setText(e.target.value)
            setActive(0)
            setOpen(true)
          }}
          onFocus={() => setOpen(true)}
          onKeyDown={onKey}
          placeholder={placeholder}
          role="combobox"
          aria-expanded={open}
          aria-controls={listId}
          className="w-full bg-transparent py-2.5 text-sm outline-none disabled:opacity-50"
        />
        <button type="button" tabIndex={-1} onMouseDown={(e) => e.preventDefault()} onClick={() => setOpen(!open)} className="text-gray-400" aria-label="Listeyi aç">
          <ChevronDown className={`size-4 transition ${open ? 'rotate-180' : ''}`} />
        </button>
      </div>
      {open && !disabled && (
        <ul id={listId} ref={listRef} role="listbox" className="absolute z-20 mt-1 max-h-80 w-full overflow-auto rounded-xl border border-gray-200 bg-white py-1 shadow-lg">
          {filtered.map((o, i) => (
            <li
              key={o.key}
              role="option"
              aria-selected={i === active}
              onMouseDown={(e) => e.preventDefault()}
              onMouseEnter={() => setActive(i)}
              onClick={() => pick(i)}
              className={`flex cursor-pointer gap-2 px-3 py-2 text-sm ${i === active ? 'bg-brand-soft' : ''}`}
            >
              {o.tag ? <b className="shrink-0">{o.tag}.</b> : <span className="h-fit shrink-0 rounded bg-blue-50 px-1.5 py-0.5 text-[11px] font-semibold text-blue-700">Bologna</span>}
              <span>{o.description}</span>
            </li>
          ))}
          {canCustom && (
            <li onMouseDown={(e) => e.preventDefault()} onClick={() => pick(0)} className="cursor-pointer bg-brand-soft px-3 py-2 text-sm">
              {customLabel}: <b>{text.trim()}</b>
            </li>
          )}
          {filtered.length === 0 && !canCustom && (
            <li className="px-3 py-3 text-center text-sm text-gray-500">{options.length === 0 ? 'Eklenecek başka öğrenme çıktısı yok.' : 'Aramayla eşleşen öğrenme çıktısı yok.'}</li>
          )}
        </ul>
      )}
    </div>
  )
}
