import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ChevronLeft, GitCompare, ListPlus, Sparkles, Trash2, X } from 'lucide-react'
import { useMemo, useState } from 'react'
import { api, type BookletMatch, type CourseDetail, type Outcome, type OutcomeSuggestion } from '../../api'
import OutcomePicker, { type OutcomeOption } from '../../components/OutcomePicker'
import PaperDrawer from '../../components/PaperDrawer'
import PaperViewer from '../../components/PaperViewer'
import { Alert, Button, Card, Spinner, errorMessage } from '../../components/ui'
import type { StepProps } from './ExamWizard'

const linkKey = (booklet: string, q: number, o: number) => `${booklet}:${q}:${o}`
const outcomeOf = (k: string) => Number(k.split(':')[2])
const bookletOf = (k: string) => k.split(':')[0]
const sameText = (a: string, b: string) => a.trim().replace(/\s+/g, ' ').toLocaleLowerCase('tr-TR') === b.trim().replace(/\s+/g, ' ').toLocaleLowerCase('tr-TR')

/**
 * Soru–öğrenme çıktısı matrisi. Satırlar bu sınavda kullanılan çıktılardır; dersin Bologna listesinden aranıp eklenir.
 * Sınav kağıdı yüklüyse sağdaki açılır panelde büyüteçle okunur ve yapay zeka kağıda göre kutucukları önceden işaretler.
 * Yapay zekanın iki değerlendirmesinin uyuşmadığı kutular işaretlenmez, turuncu çerçeveyle hocanın kararına bırakılır.
 * Kitapçıkların soruları farklı olduğundan her kitapçık ayrı işaretlenir.
 */
export default function OutcomesStep({ exam, next, back }: StepProps) {
  const qc = useQueryClient()
  const courseKey = ['course', String(exam.courseId)]
  const course = useQuery({ queryKey: courseKey, queryFn: () => api.get<CourseDetail>(`/courses/${exam.courseId}`) })
  const booklets = [...new Set(exam.questions.map((q) => q.booklet))].sort()
  const [booklet, setBooklet] = useState(booklets[0] ?? 'A')
  const [links, setLinks] = useState<Set<string>>(() => new Set(exam.questionOutcomes.map((l) => linkKey(l.booklet, l.questionNo, l.learningOutcomeId))))
  const [rows, setRows] = useState<number[]>(() => [...new Set(exam.questionOutcomes.map((l) => l.learningOutcomeId))])
  // Yapay zeka sonuçları kitapçık bazında: emin olunmayan kutular, soru özetleri ve uyarılar.
  const [uncertain, setUncertain] = useState<Set<string>>(new Set())
  const [notes, setNotes] = useState<Record<string, Record<number, { summary: string; reason: string }>>>({})
  const [aiWarnings, setAiWarnings] = useState<Record<string, string[]>>({})
  const [error, setError] = useState('')
  // Kitapçığın kendi kağıdı; tek kitapçıklı sınavda eldeki kağıt.
  const paperOf = (b: string) => exam.documents.find((d) => d.booklet === b) ?? (booklets.length === 1 ? exam.documents[0] : undefined)
  const aiBooklets = booklets.filter((b) => paperOf(b))
  const paper = paperOf(booklet)
  const hasPaper = aiBooklets.length > 0
  // Derse çıktı eklemek (Bologna'dan ya da elle) sorumlunun işi; yardımcı yalnız dersteki çıktılarla eşleştirir.
  const catalog = useMemo(() => (exam.isResponsible ? (course.data?.catalogOutcomes ?? []) : []), [exam.isResponsible, course.data])

  const addRows = (ids: number[]) => setRows((r) => [...r, ...ids.filter((id) => !r.includes(id))])

  // Bologna'dan seçilen çıktı derse eklenir (aynısı varsa sunucu mevcut olanı döner).
  const adopt = useMutation({
    mutationFn: (description: string) => api.post<Outcome>(`/courses/${exam.courseId}/outcomes`, { description }),
    onSuccess: (o) => {
      qc.setQueryData<CourseDetail>(courseKey, (c) =>
        c && {
          ...c,
          outcomes: c.outcomes.some((x) => x.id === o.id) ? c.outcomes : [...c.outcomes, o],
          catalogOutcomes: c.catalogOutcomes.filter((d) => !sameText(d, o.description)),
        },
      )
      addRows([o.id])
    },
    onError: (e) => setError(errorMessage(e)),
  })

  // Tek tıkla kağıdı olan bütün kitapçıklar sırayla eşleştirilir.
  const suggest = useMutation({
    mutationFn: async () => {
      for (const b of aiBooklets) apply(await api.post<OutcomeSuggestion>(`/exams/${exam.id}/outcome-suggestions`, { booklet: b }))
    },
    onError: (e) => setError(errorMessage(e)),
  })
  const apply = (r: OutcomeSuggestion) => {
      qc.setQueryData<CourseDetail>(courseKey, (c) =>
        c && { ...c, outcomes: r.outcomes, catalogOutcomes: c.catalogOutcomes.filter((d) => !r.outcomes.some((o) => sameText(o.description, d))) },
      )
      const keys = (ls: typeof r.links) => ls.map((l) => linkKey(l.booklet, l.questionNo, l.learningOutcomeId))
      setLinks((old) => new Set([...[...old].filter((k) => bookletOf(k) !== r.booklet), ...keys(r.links)]))
      setUncertain((old) => new Set([...[...old].filter((k) => bookletOf(k) !== r.booklet), ...keys(r.uncertain)]))
      addRows([...r.links, ...r.uncertain].map((l) => l.learningOutcomeId))
      setNotes((n) => ({ ...n, [r.booklet]: Object.fromEntries(r.notes.map((x) => [x.questionNo, { summary: x.summary, reason: x.reason }])) }))
      setAiWarnings((w) => ({ ...w, [r.booklet]: r.warnings }))
  }

  // Kitapçık karşılaştırma: aynı sorular soru bankasında tek soru olur ve temeldeki eşiyle aynı ÖÇ'leri ölçer (temelde işaret yoksa dokunulmaz).
  const [match, setMatch] = useState<BookletMatch | null>(null)
  const compare = useMutation({
    mutationFn: () => api.post<BookletMatch>(`/exams/${exam.id}/booklet-match`),
    onSuccess: (m) => {
      setMatch(m)
      const sync = (set: Set<string>) => {
        const next = new Set(set)
        for (const p of m.pairs.filter((p) => p.baseNo > 0)) {
          const base = [...set].filter((k) => k.startsWith(`${m.baseBooklet}:${p.baseNo}:`))
          if (base.length === 0) continue
          for (const k of [...next].filter((k) => k.startsWith(`${p.booklet}:${p.no}:`))) next.delete(k)
          for (const k of base) next.add(linkKey(p.booklet, p.no, outcomeOf(k)))
        }
        return next
      }
      setLinks(sync)
      setUncertain(sync)
    },
    onError: (e) => setError(errorMessage(e)),
  })
  const twinOf = (b: string, no: number) => match?.pairs.find((p) => p.booklet === b && p.no === no)

  // Sorumlu öğretim elemanı çıktıyı dersten tamamen siler (tüm sınavlardaki eşleşmeleriyle); X yalnız bu sınavdan çıkarır.
  const deleteOutcome = useMutation({
    mutationFn: (o: Outcome) => api.del(`/courses/${exam.courseId}/outcomes/${o.id}`),
    onSuccess: (_, o) => {
      qc.setQueryData<CourseDetail>(courseKey, (c) => c && { ...c, outcomes: c.outcomes.filter((x) => x.id !== o.id) })
      setRows((r) => r.filter((id) => id !== o.id))
      setLinks((l) => new Set([...l].filter((k) => outcomeOf(k) !== o.id)))
      setUncertain((u) => new Set([...u].filter((k) => outcomeOf(k) !== o.id)))
    },
    onError: (e) => setError(errorMessage(e)),
  })

  const save = useMutation({
    mutationFn: () =>
      api.put(`/exams/${exam.id}/question-outcomes`, {
        links: [...links]
          .filter((k) => rows.includes(outcomeOf(k)))
          .map((k) => {
            const [b, q, o] = k.split(':')
            return { booklet: b, questionNo: Number(q), learningOutcomeId: Number(o) }
          }),
      }),
    onSuccess: next,
    onError: (e) => setError(errorMessage(e)),
  })

  const outcomes = useMemo(() => course.data?.outcomes ?? [], [course.data])
  const pickerOptions = useMemo<OutcomeOption[]>(
    () => [
      ...outcomes.filter((o) => !rows.includes(o.id)).map((o) => ({ key: `o${o.id}`, tag: `ÖÇ${o.orderNo}`, description: o.description })),
      ...catalog.map((d, i) => ({ key: `c${i}`, description: d })),
    ],
    [outcomes, rows, catalog],
  )

  if (!course.data) return <Spinner />
  const shown = outcomes.filter((o) => rows.includes(o.id)).sort((a, b) => a.orderNo - b.orderNo)
  const questions = exam.questions.filter((q) => q.booklet === booklet).sort((a, b) => a.no - b.no)
  const unmappedIn = (b: string) =>
    exam.questions.filter((q) => q.booklet === b && !shown.some((o) => links.has(linkKey(b, q.no, o.id)))).map((q) => q.no)
  const bookletNotes = notes[booklet] ?? {}
  // Ders Bologna'da yoksa ve hiç çıktısı yoksa elle ekleme tek yoldur.
  const allowCustom = exam.isResponsible && outcomes.length === 0 && catalog.length === 0

  const toggle = (q: number, o: number) => {
    const n = new Set(links)
    const k = linkKey(booklet, q, o)
    if (n.has(k)) n.delete(k)
    else n.add(k)
    setLinks(n)
    // Hoca emin olunmayan kutuya dokunduysa kararını vermiştir.
    if (uncertain.has(k)) setUncertain(new Set([...uncertain].filter((x) => x !== k)))
  }

  const removeRow = (o: Outcome) => {
    const used = [...links].filter((k) => outcomeOf(k) === o.id).length
    if (used > 0 && !confirm(`ÖÇ${o.orderNo} bu sınavdan çıkarılsın mı? ${used} işaretleme silinir.`)) return
    setRows(rows.filter((id) => id !== o.id))
    setLinks(new Set([...links].filter((k) => outcomeOf(k) !== o.id)))
    setUncertain(new Set([...uncertain].filter((k) => outcomeOf(k) !== o.id)))
  }

  const runSuggest = () => {
    setError('')
    const hasMarks = [...links].some((k) => aiBooklets.includes(bookletOf(k)) && rows.includes(outcomeOf(k)))
    if (hasMarks && !confirm('Mevcut işaretlemeler yapay zekanın önerisiyle değiştirilsin mi?')) return
    suggest.mutate()
  }

  // Kitapçıklar aynı sınavın farklı sıralanışıdır: bir çıktıyı ölçen soru sayısı her kitapçıkta aynı olmalı.
  const saveChecked = () => {
    const differ = shown
      .map((o) => ({ o, counts: booklets.map((b) => ({ b, n: exam.questions.filter((q) => q.booklet === b && links.has(linkKey(b, q.no, o.id))).length })) }))
      .filter((x) => new Set(x.counts.map((c) => c.n)).size > 1)
      .map((x) => `ÖÇ${x.o.orderNo}: ${x.counts.map((c) => `${c.b} ${c.n} soru`).join(', ')}`)
    if (differ.length > 0 && !confirm(`Kitapçıklar farklı işaretlenmiş:\n${differ.join('\n')}\n\nYine de kaydedilsin mi?`)) return
    save.mutate()
  }

  // Sırayla eklenir: sunucu her yeni çıktıya bir sonraki ÖÇ numarasını verir.
  const addAll = async () => {
    setError('')
    addRows(outcomes.map((o) => o.id))
    for (const d of catalog) {
      try {
        await adopt.mutateAsync(d)
      } catch {
        return
      }
    }
  }

  const matrix = (
    <Card>
      <div className="space-y-4 pt-5">
        {!exam.isResponsible && (
          <Alert kind="info">Bir soru birden fazla çıktıya bağlanırsa her çıktının başarısında tam puanıyla görünür; sınav notunda ve genel başarıda puan yine yalnız bir kez sayılır. Derse yeni öğrenme çıktısını dersin sorumlu öğretim elemanı ekler; siz soruları dersteki çıktılarla ilişkilendirebilirsiniz.</Alert>
        )}
        <div>
          <h3 className="text-[15px]">Sınavda Ölçülen Öğrenme Çıktıları</h3>
        </div>
        <div className="flex flex-wrap items-start gap-2">
          <div className="min-w-64 flex-1">
            <OutcomePicker
              options={pickerOptions}
              disabled={adopt.isPending}
              customLabel={allowCustom ? 'Yeni çıktı olarak ekle' : undefined}
              placeholder={allowCustom ? 'Bu ders Bologna listesinde yok; çıktı açıklamasını yazın…' : 'Öğrenme çıktısı ara ve seç…'}
              onPick={(o) => {
                setError('')
                if ('custom' in o) adopt.mutate(o.custom)
                else if (o.tag) addRows([Number(o.key.slice(1))])
                else adopt.mutate(o.description)
              }}
            />
          </div>
          <Button variant="secondary" onClick={addAll} disabled={pickerOptions.length === 0} loading={adopt.isPending} title="Dersin tüm öğrenme çıktılarını tabloya ekle">
            <ListPlus className="size-4" /> Tümünü Ekle
          </Button>
        </div>

        <div className="flex flex-wrap items-center justify-between gap-3">
          <h3 className="text-[15px]">Öğrenme Çıktıları - Soru İlişkilendirmesi</h3>
          <div className="flex flex-wrap gap-2">
            {/* Devre dışı butonda ipucu görünmediği için açıklama kapsayıcıda. */}
            <span title={hasPaper ? `Kitapçık ${aiBooklets.join(', ')} kağıdı Google Gemini'ye gönderilir (öğrenci bilgisi gönderilmez).` : 'Önce 1. adımda soru kağıdını yükleyin.'}>
              <Button onClick={runSuggest} disabled={!hasPaper} loading={suggest.isPending} className="bg-violet-600 text-white hover:bg-violet-700">
                <Sparkles className="size-4" /> {suggest.isPending ? 'Kağıt inceleniyor…' : 'Yapay Zeka ile Eşleştir'}
              </Button>
            </span>
            {exam.documents.length > 1 && (
              <span title="Kitapçık kağıtları Google Gemini'ye gönderilir; aynı sorular soru bankasında tek soru olarak kaydedilir.">
                <Button variant="secondary" onClick={() => compare.mutate()} loading={compare.isPending}>
                  <GitCompare className="size-4" /> {compare.isPending ? 'Kitapçıklar karşılaştırılıyor…' : 'Kitapçıkları Karşılaştır'}
                </Button>
              </span>
            )}
            {booklets.length > 1 &&
              booklets.map((b) => {
                const missing = unmappedIn(b).length
                return (
                  <Button key={b} variant={b === booklet ? 'primary' : 'secondary'} onClick={() => setBooklet(b)}>
                    Kitapçık {b}
                    {missing > 0 && <span className="rounded-full bg-amber-200 px-1.5 text-xs">{missing}</span>}
                  </Button>
                )
              })}
          </div>
        </div>

        {match && (
          <Alert kind="info">
            {match.summary.map((t) => (
              <div key={t}>{t}</div>
            ))}
            <div className="mt-1 text-xs text-gray-500">Aynı sorular soru bankasında tek soru olarak, geçtiği kitapçıklarla kaydedildi · {match.model}</div>
          </Alert>
        )}

        {shown.length === 0 ? (
          <p className="rounded-xl border border-dashed border-gray-300 py-8 text-center text-sm text-gray-500">
            Çıktı ekleyin{hasPaper ? ' ya da yapay zekayla eşleştirin' : ''}.
          </p>
        ) : (
          <div className="overflow-x-auto rounded-xl border border-gray-200">
            <table className="text-sm">
              <thead>
                <tr className="border-b border-gray-200">
                  <th className="sticky left-0 z-10 min-w-72 bg-white px-3 py-2 text-left">Öğrenme Çıktısı</th>
                  {questions.map((q) => (
                    <th key={q.no} className="w-10 px-1 py-2 text-center font-semibold" title={bookletNotes[q.no] ? `Soru ${q.no}: ${bookletNotes[q.no].summary}\n${bookletNotes[q.no].reason}` : `Soru ${q.no}`}>
                      {q.no}
                      {twinOf(booklet, q.no) && (
                        <span className={`block text-[10px] font-normal ${twinOf(booklet, q.no)!.baseNo ? 'text-violet-600' : 'text-amber-600'}`}>
                          {twinOf(booklet, q.no)!.baseNo ? `=${match!.baseBooklet}${twinOf(booklet, q.no)!.baseNo}` : 'yeni'}
                        </span>
                      )}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {shown.map((o) => (
                  <tr key={o.id} className="bg-brand-soft/60 even:bg-white">
                    <td className="sticky left-0 z-10 bg-inherit px-3 py-3">
                      <div className="flex items-start justify-between gap-2">
                        <span>
                          <b className="mr-1">ÖÇ{o.orderNo}.</b>
                          {o.description}
                        </span>
                        <span className="flex shrink-0 gap-1">
                          <button onClick={() => removeRow(o)} className="text-gray-400 hover:text-red-600" aria-label="Bu sınavdan çıkar" title="Bu sınavdan çıkar">
                            <X className="size-4" />
                          </button>
                          {exam.isResponsible && (
                            <button
                              onClick={() => confirm(`ÖÇ${o.orderNo} dersten tamamen silinsin mi? Bu dersin tüm sınavlarındaki eşleşmeleri de silinir.`) && deleteOutcome.mutate(o)}
                              className="text-gray-400 hover:text-red-600"
                              aria-label="Dersten sil"
                              title="Dersten sil (tüm sınavlarda)"
                            >
                              <Trash2 className="size-4" />
                            </button>
                          )}
                        </span>
                      </div>
                    </td>
                    {questions.map((q) => (
                      <td key={q.no} className="px-1 py-3 text-center">
                        {uncertain.has(linkKey(booklet, q.no, o.id)) ? (
                          <span className="inline-flex rounded-md p-0.5 ring-2 ring-orange-400" title="Yapay zeka emin değil: kağıda bakıp karar verin">
                            <input type="checkbox" checked={links.has(linkKey(booklet, q.no, o.id))} onChange={() => toggle(q.no, o.id)} className="size-5 accent-amber-500" aria-label={`Soru ${q.no} – ÖÇ${o.orderNo} (yapay zeka emin değil)`} />
                          </span>
                        ) : (
                          <input type="checkbox" checked={links.has(linkKey(booklet, q.no, o.id))} onChange={() => toggle(q.no, o.id)} className="size-5 accent-amber-500" aria-label={`Soru ${q.no} – ÖÇ${o.orderNo}`} />
                        )}
                      </td>
                    ))}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {shown.length > 0 && unmappedIn(booklet).length > 0 && (
          <Alert kind="warn">Kitapçık {booklet} işaretsiz sorular: {unmappedIn(booklet).join(', ')}</Alert>
        )}
        {(aiWarnings[booklet]?.length ?? 0) > 0 && (
          <Alert kind="warn">
            <ul className="list-disc space-y-1 pl-4">
              {aiWarnings[booklet].map((w) => (
                <li key={w}>{w}</li>
              ))}
            </ul>
          </Alert>
        )}
        {error && <Alert kind="error">{error}</Alert>}
      </div>
    </Card>
  )

  return (
    <>
      {matrix}
      {hasPaper && (
        <PaperDrawer title="Sınav Kağıdı">
          {paper ? (
            <PaperViewer key={paper.booklet} examId={exam.id} booklet={paper.booklet} fileName={paper.fileName} />
          ) : (
            <div className="p-3">
              <Alert kind="info">Kitapçık {booklet} kağıdı yüklenmedi.</Alert>
            </div>
          )}
        </PaperDrawer>
      )}
      <div className="mt-6 flex justify-between">
        <Button variant="secondary" onClick={back}>
          <ChevronLeft className="size-4" /> Geri
        </Button>
        <Button onClick={saveChecked} loading={save.isPending}>
          Kaydet ve Analizi Gör
        </Button>
      </div>
    </>
  )
}
