import { useMutation, useQueryClient } from '@tanstack/react-query'
import { CloudDownload } from 'lucide-react'
import { useState } from 'react'
import { api, type BolognaImportResult } from '../api'
import { Alert, Button, errorMessage } from './ui'

/** Sunucudaki CourseService.CurrentAcademicYear ile aynı: eylülden itibaren yeni yıl. */
function currentYear() {
  const d = new Date()
  const y = d.getMonth() >= 8 ? d.getFullYear() : d.getFullYear() - 1
  return `${y}-${y + 1}`
}

/**
 * Dekan: fakültenin Bologna'daki bütün lisans programlarının derslerini (kod, ad, AKTS, ÖÇ) ve bölümlerin akademik personelini
 * (ad + e-posta) çeker. Eksik bölüm açılır, hocalar derslere atanır; mevcut sınav ve notlar silinmez.
 */
export function FacultyBolognaImport() {
  const qc = useQueryClient()
  const [year, setYear] = useState(currentYear())
  const [reason, setReason] = useState('')
  const run = useMutation({
    mutationFn: () => api.post<BolognaImportResult>('/bologna/faculty-import', { academicYear: year.trim(), reason: reason.trim() }),
    onSuccess: () => {
      setReason('')
      qc.invalidateQueries()
    },
  })
  const r = run.data
  return (
    <section className="rounded-2xl border border-gray-200 bg-white p-6">
      <h2 className="text-[17px] font-semibold">Fakülteyi Bologna'dan Getir</h2>
      <p className="mt-1 text-sm text-gray-600">
        Fakültenin bütün bölümlerinin derslerini, öğrenme çıktılarını ve akademik personelini (ad ve kurumsal e-posta) Bologna ve üniversite sitesinden çeker.
        Olmayan bölüm açılır, öğretim elemanlarına hesap açılır (e-posta gönderilmez) ve dersler aktif olarak atanır. Mevcut sınavlar, optikler ve notlar silinmez.
        Bölümlerin çok olması durumunda birkaç dakika sürebilir.
      </p>
      <div className="mt-4 flex flex-wrap items-center gap-3">
        <input value={year} onChange={(e) => setYear(e.target.value)} aria-label="Akademik yıl" className="w-32 rounded-lg border border-gray-200 bg-white px-2 py-1.5 text-sm" />
        <input value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} placeholder="Gerekçe (zorunlu)" aria-label="Aktarım gerekçesi"
          className="w-72 rounded-lg border border-gray-200 bg-white px-2 py-1.5 text-sm" />
        <Button disabled={!reason.trim()} loading={run.isPending} onClick={() => run.mutate()}>
          <CloudDownload className="size-4" /> Fakülteyi Bologna'dan Getir
        </Button>
      </div>
      {run.isError && <div className="mt-4"><Alert kind="error">{errorMessage(run.error)}</Alert></div>}
      {r && (
        <div className="mt-4 space-y-2">
          <Alert kind={r.notes.length ? 'warn' : 'success'}>{r.created} yeni ders açıldı, {r.updated} ders güncellendi, {r.unchanged} ders zaten günceldi.</Alert>
          {r.notes.length > 0 && (
            <ul className="max-h-72 list-disc space-y-0.5 overflow-auto pl-5 text-xs text-gray-700">
              {r.notes.map((n, i) => <li key={i}>{n}</li>)}
            </ul>
          )}
        </div>
      )}
    </section>
  )
}
