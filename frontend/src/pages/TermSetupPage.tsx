import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { seasonLabel, type TermSeason } from '../api'
import { useAuth } from '../auth'
import { Layout } from '../components/Layout'
import { Alert, Button } from '../components/ui'
import { GradingPanel, OpticPanel } from './admin/SettingsPanels'

const steps = ['Optik Form', 'Harf Notu Aralığı', 'Tamam'] as const

/** Yeni dönem açıldıktan sonra sırayla: optik form → harf notu aralığı. Her adımda geçmiş format seçilebilir ya da aynen geçilebilir. */
export default function TermSetupPage() {
  const { year = '', season = 'Fall' } = useParams()
  const term = { year, season: season as TermSeason }
  const [step, setStep] = useState(0)
  const [saved, setSaved] = useState(false)
  const back = useAuth().user?.role === 'Admin' ? '/yonetim' : '/fakulte-yonetimi'
  const label = `${year} ${seasonLabel[term.season]}`
  return (
    <Layout crumbs={[{ label: 'Dönemler', to: back }, { label: `${label} kurulumu` }]}>
      <div className="mx-auto max-w-7xl space-y-6">
        <ol className="flex flex-wrap gap-2 text-sm">
          {steps.map((s, i) => (
            <li key={s} className={`rounded-full border px-3 py-1 ${i === step ? 'border-brand bg-brand-soft font-semibold' : i < step ? 'border-green-200 bg-green-50 text-green-700' : 'border-gray-200 text-gray-500'}`}>
              {i + 1}. {s}
            </li>
          ))}
        </ol>
        {step === 0 && (
          <>
            <Alert kind="info">
              {label} dönemi açıldı. Bu dönemde kullanılacak optik formu seçin: geçmiş dönemlerde kullanılan bir şablonu aktif yapabilir, düzenleyebilir ya da yeni şablon
              ekleyebilirsiniz. Daha önce okunan sınavlar kendi şablonlarını sakladığı için etkilenmez.
            </Alert>
            <OpticPanel />
          </>
        )}
        {step === 1 && (
          <div className="mx-auto max-w-4xl">
            <GradingPanel term={term} onSaved={() => { setSaved(true); setStep(2) }} />
          </div>
        )}
        {step === 2 && (
          <Alert kind="success">
            {label} dönemi hazır.{' '}
            {saved ? 'Kaydedilen kural bu dönemden itibaren geçerli; önceki ve arşivlenmiş dönemler etkilenmez.' : 'Notlandırma kuralı değiştirilmedi; mevcut kural geçerli.'}
          </Alert>
        )}
        <div className="flex justify-between">
          <Button variant="secondary" disabled={step === 0} onClick={() => setStep(step - 1)}>Geri</Button>
          {step < 2 ? (
            <Button onClick={() => setStep(step + 1)}>{step === 1 ? 'Kaydetmeden geç (mevcut kural kalsın)' : 'Sonraki adım'}</Button>
          ) : (
            <Link to={back}><Button>Dönemlere dön</Button></Link>
          )}
        </div>
      </div>
    </Layout>
  )
}
