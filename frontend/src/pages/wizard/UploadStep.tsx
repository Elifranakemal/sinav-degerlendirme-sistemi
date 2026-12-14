import { ChevronDown, ChevronRight, FileSpreadsheet, FileText, HelpCircle, Plus, Upload, X } from 'lucide-react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useRef, useState } from 'react'
import { api, download, type ExamDetail, type ExamStudent, type UploadResult } from '../../api'
import { Alert, Button, Card, errorMessage } from '../../components/ui'
import type { StepProps } from './ExamWizard'

const MAX_LISTS = 2
export const BOOKLET_LETTERS = ['A', 'B', 'C', 'D', 'E', 'F']

interface OpticFile {
  file: File
  booklet: string
}

export default function UploadStep({ exam, next, reason, onNotices }: StepProps & { onNotices: (n: string[]) => void }) {
  const isMc = exam.format !== 'OpenEnded' // karma sınavın çoktan seçmeli kısmı da optikten gelir
  const [optics, setOptics] = useState<OpticFile[]>([])
  const [lists, setLists] = useState<File[]>([])
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [help, setHelp] = useState(false)
  const opticInput = useRef<HTMLInputElement>(null)
  const listInput = useRef<HTMLInputElement>(null)
  const alreadyUploaded = exam.currentStep > 1

  const duplicateBooklet = new Set(optics.map((o) => o.booklet)).size !== optics.length
  // Kayıtlı sınavda yalnız optik seçilirse kayıtlı sınıf listesi korunur; yalnız liste seçilirse optik de gerekir.
  const ready = (lists.length > 0 || (alreadyUploaded && isMc && optics.length > 0)) && (!isMc || (optics.length > 0 && !duplicateBooklet))
  const students = useQuery({ queryKey: ['students', exam.id], queryFn: () => api.get<ExamStudent[]>(`/exams/${exam.id}/students`), enabled: alreadyUploaded })
  const freeLetter = () => BOOKLET_LETTERS.find((l) => !optics.some((o) => o.booklet === l)) ?? 'A'

  const submit = async () => {
    setError('')
    setBusy(true)
    try {
      const form = new FormData()
      optics.forEach((o) => {
        form.append('optics', o.file)
        form.append('opticBooklets', o.booklet)
      })
      lists.forEach((f) => form.append('classLists', f))
      if (reason) form.append('reason', reason)
      const r = await api.post<UploadResult>(`/exams/${exam.id}/upload`, form)
      // Listede olmayan numaralar eşleştirme adımında tek tıkla çözülür; burada akış durdurulmaz.
      onNotices(r.warnings.filter((w) => !w.includes('listede yok')))
      next()
    } catch (e) {
      setError(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  return (
    <>
      <Card title={isMc ? 'Dosya Yükleme' : 'Sınıf Listesi Yükleme'}>
        <div className={`grid gap-6 ${isMc ? 'md:grid-cols-2' : ''}`}>
          {isMc && (
            <div className="space-y-4">
              <DropZone ok={(optics.length > 0 || alreadyUploaded) && !duplicateBooklet} title="Optik Okuyucu Dosyaları (.txt)" count={`${optics.length} dosya`}>
                {optics.map((o, i) => (
                  <div key={i} className="flex items-center gap-2">
                    {/* Tek dosya bütün kitapçıkları içerebilir (kitapçık satırdan okunur); harf yalnız ayrı dosyalarda sorulur. */}
                    {optics.length > 1 && (
                      <select
                        value={o.booklet}
                        onChange={(e) => setOptics(optics.map((x, j) => (j === i ? { ...x, booklet: e.target.value } : x)))}
                        className="rounded-lg border border-gray-200 bg-white px-2 py-3 text-sm font-semibold"
                        aria-label="Kitapçık"
                      >
                        {BOOKLET_LETTERS.map((l) => (
                          <option key={l} value={l}>Kitapçık {l}</option>
                        ))}
                      </select>
                    )}
                    <div className="flex-1">
                      <FileChip file={o.file} icon={<FileText className="size-4" />} onRemove={() => setOptics(optics.filter((_, j) => j !== i))} />
                    </div>
                  </div>
                ))}
                {optics.length < BOOKLET_LETTERS.length && (
                  <Button variant="cta" className="w-full py-3 text-base" onClick={() => opticInput.current?.click()}>
                    <Plus className="size-4" /> {optics.length ? 'Kitapçık Dosyası Ekle' : 'Dosya Seç'}
                  </Button>
                )}
                <input
                  ref={opticInput}
                  type="file"
                  accept=".txt"
                  multiple
                  hidden
                  onChange={(e) => {
                    const added: OpticFile[] = []
                    for (const f of Array.from(e.target.files ?? [])) {
                      const used = [...optics, ...added].map((o) => o.booklet)
                      added.push({ file: f, booklet: BOOKLET_LETTERS.find((l) => !used.includes(l)) ?? freeLetter() })
                    }
                    setOptics([...optics, ...added].slice(0, BOOKLET_LETTERS.length))
                    e.target.value = ''
                  }}
                />
              </DropZone>
              {duplicateBooklet && <Alert kind="error">Aynı kitapçık harfi birden fazla dosyaya atanmış.</Alert>}
            </div>
          )}
          <div className="space-y-4">
            <DropZone ok={lists.length > 0 || alreadyUploaded} title="Sınıf Listesi (.xlsx)" count={`${lists.length}/${MAX_LISTS}`}>
              {lists.map((f, i) => (
                <FileChip key={i} file={f} icon={<FileSpreadsheet className="size-4" />} onRemove={() => setLists(lists.filter((_, j) => j !== i))} />
              ))}
              {lists.length < MAX_LISTS && (
                <Button variant="cta" className="w-full py-3 text-base" onClick={() => listInput.current?.click()}>
                  <Plus className="size-4" /> {lists.length ? 'Dosya Ekle' : 'Dosya Seç'}
                </Button>
              )}
              <input
                ref={listInput}
                type="file"
                accept=".xlsx"
                multiple
                hidden
                onChange={(e) => {
                  setLists([...lists, ...Array.from(e.target.files ?? [])].slice(0, MAX_LISTS))
                  e.target.value = ''
                }}
              />
            </DropZone>
            <div className="rounded-xl border border-gray-200">
              <button onClick={() => setHelp(!help)} className="flex w-full items-center justify-between px-4 py-3 text-sm font-semibold">
                <span className="flex items-center gap-2">
                  <HelpCircle className="size-4 text-green-600" /> Sınıf Listesi Formatı Nasıl Olmalı?
                </span>
                <ChevronDown className={`size-4 transition ${help ? 'rotate-180' : ''}`} />
              </button>
              {help && (
                <div className="border-t border-gray-200 px-4 py-3 text-sm text-gray-600">
                  OBİS'ten alınan liste doğrudan yüklenebilir. Başlık satırında <b>Öğrenci No / Numara</b> sütunu ile <b>Ad Soyad</b> ya da <b>Adı</b> + <b>Soyadı</b>{' '}
                  sütunları aranır. Başlık yoksa ilk sütun numara, ikinci sütun ad soyad kabul edilir. Şube listelerini ayrı dosyalar olarak ekleyebilirsiniz.
                </div>
              )}
            </div>
          </div>
        </div>
        <ExamDocumentBox exam={exam} />
        {alreadyUploaded && (
          <div className="mt-6 space-y-3">
            <Alert kind="info">
              <b>Kayıtlı durum:</b>{' '}
              {students.data ? `${students.data.length} öğrenci (${students.data.filter((s) => s.inOptic).length} optikte)` : 'öğrenci sayısı yükleniyor…'}
              {isMc && exam.answerKeys.length > 0 && ` · Kitapçıklar: ${exam.answerKeys.map((k) => k.booklet).join(', ')}`}
              {exam.documents.length > 0 && ` · Soru kağıdı: ${exam.documents.map((d) => d.booklet).join(', ')}`}
              . Dosya seçmezseniz mevcut veriler aynen kalır; yalnız optik dosyası seçerseniz kayıtlı sınıf listesi korunur.
            </Alert>
            <Alert kind="warn">Yeni dosya yüklerseniz puanlar dosyadan baştan hesaplanır ve sonraki adımlar yeniden onaylanır.</Alert>
          </div>
        )}
        {error && (
          <div className="mt-6">
            <Alert kind="error">{error}</Alert>
          </div>
        )}
      </Card>
      <div className="mt-6 flex justify-end gap-3">
        {alreadyUploaded && optics.length === 0 && lists.length === 0 && (
          <Button variant="secondary" onClick={next}>
            Değiştirmeden Devam Et <ChevronRight className="size-4" />
          </Button>
        )}
        <Button onClick={submit} disabled={!ready} loading={busy}>
          <Upload className="size-4" /> Yükle ve İlerle
        </Button>
      </div>
    </>
  )
}

/** Soru kağıtları: kitapçık başına bir PDF/Word. İsteğe bağlı; seçilince hemen kaydedilir. */
function ExamDocumentBox({ exam }: { exam: ExamDetail }) {
  const qc = useQueryClient()
  const input = useRef<HTMLInputElement>(null)
  const target = useRef('A')
  const [busy, setBusy] = useState('')
  const [error, setError] = useState('')
  // Yalnız A; diğer kitapçıklar sınavda o kitapçık varsa (anahtarı ya da kağıdı) ya da hoca "Kitapçık Ekle" derse görünür.
  const used = new Set([...exam.documents.map((d) => d.booklet), ...exam.answerKeys.map((k) => k.booklet)])
  const [extra, setExtra] = useState(1) // hoca "Kitapçık Ekle" ile F'ye kadar istediği kadar açar
  const slots = BOOKLET_LETTERS.filter((l, i) => i < extra || used.has(l))
  // Tek kağıt yüklendiyse otomatik A sayılır: ilk boş kitapçık yuvası A'dır.

  const run = async (booklet: string, action: () => Promise<unknown>) => {
    setError('')
    setBusy(booklet)
    try {
      await action()
      await qc.invalidateQueries({ queryKey: ['exam'] })
    } catch (e) {
      setError(errorMessage(e))
    } finally {
      setBusy('')
    }
  }
  const upload = (f: File) => {
    const booklet = target.current
    const form = new FormData()
    form.append('file', f)
    return run(booklet, () => api.put(`/exams/${exam.id}/document?booklet=${booklet}`, form))
  }

  return (
    <div className="mt-6 space-y-3">
      <DropZone ok={exam.documents.length > 0} title="Soru Kağıdı (PDF, Word veya resim)" count="isteğe bağlı">
        <div className="grid gap-3 sm:grid-cols-2">
          {slots.map((b) => {
            const doc = exam.documents.find((d) => d.booklet === b)
            const label = `Kitapçık ${b}`
            return doc ? (
              <div key={b} className="flex items-center justify-between gap-2 rounded-xl border border-green-200 bg-white px-4 py-3">
                <button
                  onClick={() => download(`/exams/${exam.id}/document?booklet=${b}`, doc.fileName)}
                  className="flex min-w-0 items-center gap-2 text-sm font-semibold text-green-700 hover:underline"
                >
                  <FileText className="size-4 shrink-0" />
                  <span className="truncate">{label}: {doc.fileName}</span>
                </button>
                <button onClick={() => run(b, () => api.del(`/exams/${exam.id}/document?booklet=${b}`))} className="text-red-500" aria-label={`${label} kağıdını kaldır`}>
                  <X className="size-4" />
                </button>
              </div>
            ) : (
              <Button
                key={b}
                variant="secondary"
                className="w-full py-3"
                loading={busy === b}
                onClick={() => {
                  target.current = b
                  input.current?.click()
                }}
              >
                <Plus className="size-4" /> {label}
              </Button>
            )
          })}
        </div>
        {slots.length < BOOKLET_LETTERS.length && (
          <Button variant="secondary" onClick={() => setExtra(slots.length + 1)}>
            <Plus className="size-4" /> Kitapçık Ekle
          </Button>
        )}
        <input
          ref={input}
          type="file"
          accept=".pdf,.doc,.docx,.png,.jpg,.jpeg"
          hidden
          onChange={(e) => {
            const f = e.target.files?.[0]
            if (f) upload(f)
            e.target.value = ''
          }}
        />
      </DropZone>
      {exam.documents.some((d) => d.fileName.toLowerCase().endsWith('.doc')) && <Alert kind="warn">Eski .doc ekranda açılmaz; .docx ya da PDF yükleyin.</Alert>}
      {error && <Alert kind="error">{error}</Alert>}
    </div>
  )
}

function DropZone({ ok, title, count, children }: { ok: boolean; title: string; count?: string; children: React.ReactNode }) {
  return (
    <div className={`space-y-4 rounded-2xl border border-dashed p-6 ${ok ? 'border-green-400 bg-green-50/60' : 'border-amber-300 bg-amber-50/30'}`}>
      <div className="flex items-center justify-between">
        <span className="flex items-center gap-2 text-[15px]">
          <Upload className="size-4" /> {title}
        </span>
        {count && <span className="text-sm text-gray-500">{count}</span>}
      </div>
      {children}
    </div>
  )
}

function FileChip({ file, icon, onRemove }: { file: File; icon: React.ReactNode; onRemove?: () => void }) {
  return (
    <div className="flex items-center justify-between rounded-xl border border-green-200 bg-white px-4 py-3">
      <div className="flex items-start gap-2 text-green-700">
        {icon}
        <div>
          <div className="text-sm font-semibold">{file.name}</div>
          <div className="text-xs text-gray-500">{(file.size / 1024).toFixed(1)} KB</div>
        </div>
      </div>
      {onRemove && (
        <button onClick={onRemove} className="text-red-500" aria-label="Kaldır">
          <X className="size-4" />
        </button>
      )}
    </div>
  )
}
