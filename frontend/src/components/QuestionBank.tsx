import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { api, examTypeLabel, type BankQuestion, type ExamDetail } from '../api'
import PaperViewer from './PaperViewer'
import { Alert, Modal, Spinner, errorMessage, fmt } from './ui'

/** Sorunun geçtiği sınavın soru kâğıdında yalnız o soru (soru metni ayrı saklanmaz; kâğıttaki "N." başlangıcından kırpılır). */
function QuestionPaper({ q, onClose }: { q: BankQuestion; onClose: () => void }) {
  const exam = useQuery({ queryKey: ['exam', q.examId], queryFn: () => api.get<ExamDetail>(`/exams/${q.examId}`) })
  const doc = exam.data?.documents.find((d) => d.booklet === q.booklet) ?? exam.data?.documents[0]
  return (
    <Modal
      wide
      onClose={onClose}
      title={`Soru ${q.no} · ${q.academicYear} ${examTypeLabel[q.type]}${q.booklet ? ` · Kitapçık ${q.booklet}` : ''}`}
      subtitle={`${q.code ? `${q.code} · ` : ''}%${fmt(q.successRate)} başarı · ${fmt(q.points)} puan${q.outcomes ? ` · ${q.outcomes}` : ''}`}
    >
      {exam.isLoading ? (
        <Spinner />
      ) : !doc ? (
        <Alert kind="warn">Bu sınav için soru kâğıdı yüklenmemiş; soru görüntülenemiyor.</Alert>
      ) : (
        <div className="h-[70vh] overflow-hidden rounded-lg border border-gray-200">
          <PaperViewer examId={q.examId} booklet={doc.booklet} fileName={doc.fileName} question={q.no} />
        </div>
      )}
    </Modal>
  )
}

/** Soru kodu kutusu: yazıp Enter'a ya da kutudan çıkmaya basınca kaydedilir. */
function CodeCell({ q, onSave }: { q: BankQuestion; onSave: (code: string) => void }) {
  const [v, setV] = useState(q.code ?? '')
  if (!q.canEdit) return <span className="font-mono">{q.code ?? '-'}</span>
  const commit = () => {
    if (v.trim().toUpperCase() !== (q.code ?? '')) onSave(v)
  }
  return (
    <input
      value={v}
      maxLength={40}
      onChange={(e) => setV(e.target.value)}
      onBlur={commit}
      onKeyDown={(e) => e.key === 'Enter' && e.currentTarget.blur()}
      placeholder="kod ver…"
      aria-label={`Soru ${q.no} kodu`}
      className="w-36 rounded-lg border border-gray-200 bg-gray-50 px-2 py-1 font-mono text-xs uppercase"
    />
  )
}

/**
 * Soru bankası: aynı ders kodunun görebildiğiniz yıllardaki sorularının başarısı (yönerge 5). Soruya bir kod (kimlik) verirseniz
 * farklı sınav ve yıllardaki aynı kodlu sorular aynı soru sayılır; kodu seçince başarıları yıllara göre yan yana görürsünüz.
 */
export function QuestionBank({ courseId }: { courseId: number }) {
  const qc = useQueryClient()
  const [open, setOpen] = useState(false)
  const [type, setType] = useState('')
  const [code, setCode] = useState('')
  const [viewing, setViewing] = useState<BankQuestion | null>(null)
  const key = ['question-bank', courseId]
  const bank = useQuery({ queryKey: key, queryFn: () => api.get<BankQuestion[]>(`/courses/${courseId}/question-bank`), enabled: open })
  const save = useMutation({
    mutationFn: (v: { q: BankQuestion; code: string }) => api.put(`/exams/${v.q.examId}/questions/${v.q.booklet}/${v.q.no}/code`, { code: v.code }),
    onSuccess: () => qc.invalidateQueries({ queryKey: key }),
  })
  const codes = [...new Set((bank.data ?? []).map((q) => q.code).filter((c): c is string => !!c))].sort()
  const rows = (bank.data ?? []).filter((q) => (!type || q.type === type) && (!code || q.code === code))
  const trend = code ? rows.slice().sort((a, b) => a.academicYear.localeCompare(b.academicYear)) : []
  return (
    <section className="mt-8 rounded-2xl border border-gray-200 bg-white">
      <header className="flex items-center justify-between border-b border-gray-100 px-5 py-4">
        <h2 className="font-semibold">Soru Bankası</h2>
        <button
          onClick={() => setOpen(!open)}
          className="inline-flex items-center gap-2 rounded-lg bg-brand px-4 py-2 text-sm font-semibold shadow-sm hover:bg-brand-dark hover:text-white"
        >
          {open ? 'Soru Bankasını Gizle' : 'Soru Bankasını Göster'}
        </button>
      </header>
      {open && (
        <div className="p-5">
          {!bank.data ? (
            <Spinner />
          ) : bank.data.length === 0 ? (
            <p className="text-sm text-gray-500">Bu dersin tamamlanmış sınavı yok.</p>
          ) : (
            <>
              <p className="mb-3 text-xs text-gray-500">
                Bir soruyu yıllar arası izlemek için ona bir kod verin (ör. LIMIT-03); farklı sınavlarda aynı koda sahip sorular aynı soru sayılır. Kod büyük harfe çevrilir.
              </p>
              <div className="mb-3 flex flex-wrap items-center gap-3 text-sm">
                <select value={type} onChange={(e) => setType(e.target.value)} className="rounded-lg border border-gray-200 bg-white px-2 py-1.5">
                  <option value="">Tüm sınavlar</option>
                  {Object.entries(examTypeLabel).map(([k, v]) => (
                    <option key={k} value={k}>
                      {v}
                    </option>
                  ))}
                </select>
                <select value={code} onChange={(e) => setCode(e.target.value)} className="rounded-lg border border-gray-200 bg-white px-2 py-1.5">
                  <option value="">Tüm sorular</option>
                  {codes.map((c) => (
                    <option key={c} value={c}>
                      {c}
                    </option>
                  ))}
                </select>
                <span className="text-gray-500">{rows.length} soru · yalnız görebildiğiniz yıllar</span>
              </div>
              {trend.length > 1 && (
                <div className="mb-3 rounded-xl border border-violet-100 bg-violet-50/40 px-4 py-2 text-sm">
                  <b>{code}</b> başarısı: {trend.map((q) => `${q.academicYear} ${examTypeLabel[q.type]} %${fmt(q.successRate)}`).join(' → ')}
                </div>
              )}
              {save.isError && <p className="mb-2 text-sm text-red-600">{errorMessage(save.error)}</p>}
              <div className="max-h-[420px] overflow-auto rounded-xl border border-gray-100">
                <table className="w-full text-sm">
                  <thead className="sticky top-0 bg-gray-50 text-left">
                    <tr>
                      {['Kod', 'Yıl', 'Sınav', 'Kitapçık', 'Soru', 'Puan', 'Başarı (%)', 'Ayırt edicilik', 'Öğrenme çıktısı'].map((h) => (
                        <th key={h} className="px-3 py-2">
                          {h}
                        </th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((q) => (
                      <tr
                        key={`${q.examId}-${q.booklet}-${q.no}`}
                        onClick={(e) => !(e.target as HTMLElement).closest('input') && setViewing(q)}
                        className="cursor-pointer border-t border-gray-100 hover:bg-amber-50"
                        title="Soruyu (sınav kâğıdını) görüntüle"
                      >
                        <td className="px-3 py-2">
                          <CodeCell key={q.code ?? ''} q={q} onSave={(c) => save.mutate({ q, code: c })} />
                        </td>
                        <td className="px-3 py-2">{q.academicYear}</td>
                        <td className="px-3 py-2">{examTypeLabel[q.type]}</td>
                        <td className="px-3 py-2">{q.booklet}</td>
                        <td className="px-3 py-2">{q.no}</td>
                        <td className="px-3 py-2">{fmt(q.points)}</td>
                        <td className="px-3 py-2 font-semibold">%{fmt(q.successRate)}</td>
                        <td className="px-3 py-2">{q.discrimination === null ? '-' : fmt(q.discrimination, 2)}</td>
                        <td className="px-3 py-2">{q.outcomes || '-'}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </>
          )}
        </div>
      )}
      {viewing && <QuestionPaper q={viewing} onClose={() => setViewing(null)} />}
    </section>
  )
}
