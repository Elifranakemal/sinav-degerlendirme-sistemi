import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Navigate, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api, examTypeLabel, type ExamDetail } from '../../api'
import { Layout } from '../../components/Layout'
import PaperDrawer from '../../components/PaperDrawer'
import PaperViewer from '../../components/PaperViewer'
import { Alert, Button, Input, Spinner, Stepper, errorMessage } from '../../components/ui'
import AnswerKeyStep from './AnswerKeyStep'
import GradesStep from './GradesStep'
import MatchingStep from './MatchingStep'
import OutcomesStep from './OutcomesStep'
import QuestionsStep from './QuestionsStep'
import ScoreEntryStep from './ScoreEntryStep'
import UploadStep from './UploadStep'

export interface StepProps {
  exam: ExamDetail
  next: () => void
  back: () => void
  /** Sonuçlar kesinleşmiş sınavda not değişikliklerinin gerekçesi (sunucu zorunlu tutar). */
  reason: string
  /** Sunucu "gerekçe yazın" dediğinde: gerekçe uyarısını gösterir ve alanına odaklanır. true dönerse hata işlendi. */
  needReason: (e: unknown) => boolean
}

const mcSteps = ['Dosya Yükleme', 'Cevap Anahtarı', 'Veri Eşleştirme', 'Not Düzenleme', 'Öğrenme Çıktıları']
const oeSteps = ['Sınıf Listesi', 'Soru Yapısı', 'Puan Girişi', 'Not Düzenleme', 'Öğrenme Çıktıları']
const mixedSteps = ['Dosya Yükleme', 'Cevap Anahtarı ve Klasik Sorular', 'Eşleştirme ve Klasik Puanlar', 'Not Düzenleme', 'Öğrenme Çıktıları']

/** Soru yapısı, puan ve not adımlarında yan panelde sınav kağıdı: kitapçık seçilir, kağıda bakılarak puan girilir. */
function WizardPaper({ exam }: { exam: ExamDetail }) {
  const [booklet, setBooklet] = useState('')
  const paper = exam.documents.find((d) => d.booklet === booklet) ?? exam.documents[0]
  if (!paper) return null
  return (
    <PaperDrawer title="Sınav Kağıdı">
      <div className="flex h-full flex-col">
        {exam.documents.length > 1 && (
          <div className="flex flex-wrap gap-2 border-b border-gray-200 p-2">
            {exam.documents.map((d) => (
              <Button key={d.booklet} variant={d.booklet === paper.booklet ? 'primary' : 'secondary'} onClick={() => setBooklet(d.booklet)}>Kitapçık {d.booklet}</Button>
            ))}
          </div>
        )}
        <div className="min-h-0 flex-1"><PaperViewer key={paper.booklet} examId={exam.id} booklet={paper.booklet} fileName={paper.fileName} /></div>
      </div>
    </PaperDrawer>
  )
}

export default function ExamWizard() {
  const { examId } = useParams()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const exam = useQuery({ queryKey: ['exam', examId], queryFn: () => api.get<ExamDetail>(`/exams/${examId}`) })
  // ?adim=5: rapordan "Sınav Girişine Dön" ile gelindiğinde kalınan adım.
  const [params] = useSearchParams()
  const [step, setStep] = useState<number | null>(() => {
    const n = Number(params.get('adim'))
    return n >= 1 && n <= 5 ? n : null
  })
  const [reason, setReason] = useState('')
  const [reasonAlert, setReasonAlert] = useState(false)
  const [notices, setNotices] = useState<string[]>([])
  // Karma sınavın 3. adımı iki parçalı: önce optik-liste eşleştirmesi, sonra klasik soru puanları.
  const [mixedScores, setMixedScores] = useState(false)

  if (!exam.data) return <Layout><Spinner /></Layout>
  const e = exam.data
  // Sınav verisini yalnız dersin öğretim elemanı değiştirebilir; diğerleri rapora yönlenir.
  if (!e.canEdit) return <Navigate to={`/sinavlar/${e.id}/rapor`} replace />
  const current = step ?? (e.isCompleted ? 1 : e.currentStep)
  const hasOptic = e.format !== 'OpenEnded'
  const goTo = (n: number) => {
    setMixedScores(false)
    setStep(n)
  }

  const refresh = () => qc.invalidateQueries({ queryKey: ['exam', examId] })
  const props: StepProps = {
    exam: e,
    next: async () => {
      await refresh()
      if (current === 5) {
        qc.invalidateQueries({ queryKey: ['course', String(e.courseId)] })
        navigate(`/sinavlar/${e.id}/rapor`)
      } else goTo(current + 1)
    },
    back: () => goTo(Math.max(1, current - 1)),
    reason,
    needReason: (err) => {
      if (!e.finalizedAt || reason.trim() || !/gerekçe/i.test(errorMessage(err))) return false
      setReasonAlert(true)
      const input = document.getElementById('exam-reason')
      input?.scrollIntoView({ block: 'center', behavior: 'smooth' })
      input?.focus()
      return true
    },
  }

  const body = (() => {
    switch (current) {
      case 1:
        return <UploadStep {...props} onNotices={setNotices} />
      case 2:
        return hasOptic ? <AnswerKeyStep {...props} /> : <QuestionsStep {...props} />
      case 3:
        if (e.format === 'MultipleChoice') return <MatchingStep {...props} />
        if (e.format === 'OpenEnded') return <ScoreEntryStep {...props} />
        return mixedScores ? (
          <ScoreEntryStep {...props} back={() => setMixedScores(false)} />
        ) : (
          <MatchingStep
            {...props}
            next={async () => {
              await refresh()
              setMixedScores(true)
            }}
          />
        )
      case 4:
        return <GradesStep {...props} />
      default:
        return <OutcomesStep {...props} />
    }
  })()

  return (
    <Layout
      crumbs={[
        { label: e.courseName, to: `/dersler/${e.courseId}` },
        { label: examTypeLabel[e.type] },
        { label: e.isCompleted ? 'Sınavı Düzenle' : 'Yeni Sınav Girişi' },
      ]}
    >
      {current >= 2 && current <= 4 && <WizardPaper exam={e} />}
      <Stepper steps={e.format === 'Mixed' ? mixedSteps : hasOptic ? mcSteps : oeSteps} current={current} done={e.isCompleted ? 5 : e.currentStep - 1} />
      {e.finalizedAt && e.canEdit && (
        <div className="mx-auto mb-4 max-w-6xl space-y-2">
          <Alert kind="warn">
            Bu sınavın sonuçları {new Date(e.finalizedAt).toLocaleDateString('tr-TR')} tarihinde kesinleşti. Not değiştirecekseniz gerekçesini yazın;
            eski ve yeni değerle birlikte işlem kaydına geçer.
          </Alert>
          {reasonAlert && !reason.trim() && <Alert kind="error">Değişiklik gerekçesi zorunludur. Aşağıdaki alana gerekçeyi yazıp işlemi tekrarlayın.</Alert>}
          <Input id="exam-reason" label="Değişiklik gerekçesi" value={reason} onChange={(ev) => setReason(ev.target.value)} placeholder="ör. İtiraz üzerine 3. soru yeniden değerlendirildi" />
        </div>
      )}
      {current === 2 && notices.length > 0 && (
        <div className="mx-auto mb-4 max-w-6xl">
          <Alert kind="warn">
            <ul className="list-disc pl-4">
              {notices.map((n) => (
                <li key={n}>{n}</li>
              ))}
            </ul>
          </Alert>
        </div>
      )}
      <div className="mx-auto max-w-6xl">{body}</div>
    </Layout>
  )
}
