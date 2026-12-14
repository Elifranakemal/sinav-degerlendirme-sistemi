import { useQueries } from '@tanstack/react-query'
import { ExternalLink, X } from 'lucide-react'
import { useEffect } from 'react'
import { Link } from 'react-router-dom'
import { api, examTypeLabel, examTypes, type ExamReport, type ExamSummary, type ExamType, type TermRow } from '../api'
import { Spinner, fmt } from './ui'

const TYPES = examTypes

/** Her sınav türünün en son tamamlanan sınavı (dönem değerlendirmesinin kullandığı). */
// eslint-disable-next-line react-refresh/only-export-components
export function latestCompleted(exams: ExamSummary[]) {
  return TYPES.map((t) => exams.filter((e) => e.type === t && e.isCompleted).sort((a, b) => a.createdAt.localeCompare(b.createdAt)).at(-1)).filter(
    (e): e is ExamSummary => !!e,
  )
}

/** Dersin vize/final/bütünleme raporları (en son tamamlananlar); tür → rapor. */
// eslint-disable-next-line react-refresh/only-export-components
export function useLatestReports(exams: ExamSummary[] | undefined) {
  const latest = latestCompleted(exams ?? [])
  const results = useQueries({
    queries: latest.map((e) => ({ queryKey: ['report', String(e.id)], queryFn: () => api.get<ExamReport>(`/exams/${e.id}/report`) })),
  })
  const reports: Partial<Record<ExamType, ExamReport>> = {}
  latest.forEach((e, i) => {
    if (results[i]?.data) reports[e.type] = results[i].data
  })
  return { reports, loading: results.some((r) => r.isLoading), latest }
}

/**
 * Öğrenciye tıklanınca sağdan açılan küçük panel: her sınavdaki puanı sınıf ortalamasıyla, öğrenme çıktısı başarıları sınıf başarısıyla
 * karşılaştırmalı; dönem satırı verilirse ortalama, harf ve durum.
 */
export function StudentResultsPanel({
  studentNo,
  fullName,
  exams,
  termRow,
  onClose,
}: {
  studentNo: string
  fullName: string
  exams: ExamSummary[]
  termRow?: TermRow
  onClose: () => void
}) {
  const { reports, loading } = useLatestReports(exams)
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && onClose()
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])
  const types = TYPES.filter((t) => reports[t])
  const outcomes = new Map<number, { orderNo: number; description: string }>()
  types.forEach((t) => reports[t]!.outcomes.forEach((o) => outcomes.set(o.orderNo, { orderNo: o.orderNo, description: o.description })))
  const pct = (v: number | null | undefined) => (v === null || v === undefined ? '—' : `%${fmt(v)}`)

  return (
    <div className="fixed inset-0 z-50 flex justify-end bg-black/20" onClick={onClose}>
      <aside
        className="h-full w-full max-w-md overflow-y-auto bg-white p-5 shadow-xl"
        onClick={(e) => e.stopPropagation()}
        role="dialog"
        aria-label={`${fullName} değerlendirme sonuçları`}
      >
        <div className="mb-4 flex items-start justify-between gap-3">
          <div>
            <h2 className="text-lg font-semibold">{fullName}</h2>
            <p className="font-mono text-sm text-gray-500">{studentNo}</p>
          </div>
          <button onClick={onClose} className="text-gray-400 hover:text-gray-900" aria-label="Kapat">
            <X className="size-5" />
          </button>
        </div>

        {termRow && (
          <div className="mb-4 grid grid-cols-3 gap-2 text-center">
            <div className="rounded-lg bg-gray-50 p-2">
              <div className="text-xs text-gray-500">Dönem ort.</div>
              <div className="font-semibold">{fmt(termRow.average, 2)}</div>
            </div>
            <div className="rounded-lg bg-gray-50 p-2">
              <div className="text-xs text-gray-500">Harf</div>
              <div className="font-semibold">{termRow.letter || '—'}</div>
            </div>
            <div className="rounded-lg bg-gray-50 p-2">
              <div className="text-xs text-gray-500">Durum</div>
              <div className={`font-semibold ${termRow.passed ? 'text-emerald-600' : termRow.conditional ? 'text-amber-600' : 'text-rose-600'}`}>
                {termRow.passed ? 'Geçti' : termRow.conditional ? 'Şartlı' : termRow.average === null ? 'Girmedi' : 'Kaldı'}
              </div>
            </div>
          </div>
        )}

        {loading ? (
          <Spinner />
        ) : types.length === 0 ? (
          <p className="text-sm text-gray-500">Tamamlanmış sınav yok.</p>
        ) : (
          <>
            <h3 className="mb-2 text-sm font-semibold">Sınavlar</h3>
            <table className="mb-5 w-full text-sm">
              <thead className="text-left text-xs text-gray-500">
                <tr>
                  <th className="py-1">Sınav</th>
                  <th>Puan</th>
                  <th>Sınıf ort.</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {types.map((t) => {
                  const r = reports[t]!
                  const s = r.students.find((x) => x.studentNo === studentNo)
                  return (
                    <tr key={t} className="border-t border-gray-100">
                      <td className="py-1.5">{examTypeLabel[t]}</td>
                      <td className="font-semibold">
                        {s ? (
                          s.markedFailed ? 'Kaldı' : `${fmt(s.score, 2)} / ${fmt(r.maxScore)}`
                        ) : (
                          <span className="text-xs font-normal text-gray-400">Girmedi</span>
                        )}
                      </td>
                      <td className="text-gray-500">{fmt(r.stats.mean, 2)}</td>
                      <td className="text-right">
                        <Link to={`/sinavlar/${r.examId}/rapor`} className="text-gray-400 hover:text-gray-900" title="Sınav raporu">
                          <ExternalLink className="size-4" />
                        </Link>
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>

            {outcomes.size > 0 && (
              <>
                <h3 className="mb-1 text-sm font-semibold">Öğrenme çıktıları</h3>
                <p className="mb-2 text-xs text-gray-500">Öğrencinin ÖÇ'yü ölçen sorulardaki başarısı · altında sınıf başarısı</p>
                <table className="w-full text-sm">
                  <thead className="text-left text-xs text-gray-500">
                    <tr>
                      <th className="py-1">ÖÇ</th>
                      {types.map((t) => (
                        <th key={t}>{examTypeLabel[t]}</th>
                      ))}
                      {termRow?.outcomeRates && <th title="Vize ve final/bütünleme birleşik">Dönem</th>}
                    </tr>
                  </thead>
                  <tbody>
                    {[...outcomes.values()]
                      .sort((a, b) => a.orderNo - b.orderNo)
                      .map((o) => (
                        <tr key={o.orderNo} className="border-t border-gray-100 align-top">
                          <td className="py-1.5" title={o.description}>
                            ÖÇ{o.orderNo}
                          </td>
                          {types.map((t) => {
                            const r = reports[t]!
                            const stat = r.outcomes.find((x) => x.orderNo === o.orderNo)
                            const mine = stat ? r.students.find((x) => x.studentNo === studentNo)?.outcomeRates[String(stat.id)] : undefined
                            const low = mine !== undefined && stat?.successRate != null && mine < stat.successRate
                            return (
                              <td key={t} className="py-1.5">
                                <span className={`font-semibold ${mine === undefined ? 'text-gray-300' : low ? 'text-rose-600' : 'text-emerald-700'}`}>{pct(mine)}</span>
                                <span className="block text-xs text-gray-400">{pct(stat?.successRate)}</span>
                              </td>
                            )
                          })}
                          {termRow?.outcomeRates && (
                            <td className="py-1.5 font-semibold">
                              {pct(termRow.outcomeRates[String(types.map((t) => reports[t]!.outcomes.find((x) => x.orderNo === o.orderNo)?.id).find((id) => id !== undefined))])}
                            </td>
                          )}
                        </tr>
                      ))}
                  </tbody>
                </table>
              </>
            )}
          </>
        )}
      </aside>
    </div>
  )
}
