import { GradingVersions } from '../components/GradingVersions'
import { Layout } from '../components/Layout'
import { GradingPanel } from './admin/SettingsPanels'

/** Dekan: notlandırma yönetmeliği (ağırlıklar, geçme eşiği, harf notu aralıkları); kaydı hemen uygulanır ve işlem kaydına yazılır. */
export default function GradingPage() {
  return (
    <Layout crumbs={[{ label: 'Notlandırma Yönetmeliği' }]}>
      <div className="mx-auto max-w-4xl">
        <GradingPanel />
        <GradingVersions />
      </div>
    </Layout>
  )
}
