import { useAuth } from '../auth'
import { Layout } from '../components/Layout'
import { OpticRequests } from './ApprovalsPage'
import { OpticPanel } from './admin/SettingsPanels'

/** Dekan: optik form şablonlarını düzenler (kaydı hemen uygulanır); admin önerilerini aynı sayfada onaylar. */
export default function OpticTemplatesPage() {
  const isDean = useAuth().user?.role === 'Dean'
  return (
    <Layout crumbs={[{ label: 'Optik Formlar' }]}>
      <div className="mx-auto max-w-7xl space-y-6">
        {isDean && <OpticRequests />}
        <OpticPanel />
      </div>
    </Layout>
  )
}
