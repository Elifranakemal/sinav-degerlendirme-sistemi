import { FacultyBolognaImport } from '../components/FacultyBolognaImport'
import { Layout } from '../components/Layout'
import { StructurePanel, UsersPanel } from './admin/AdminPage'
import { TermsPanel } from './admin/TermsPanel'

/** Dekanlık (yönerge): fakültenin Bologna aktarımı (dersler + akademik personel), güz/bahar dönemleri, bölümleri ve bölüm başkanı/öğretim elemanı atamaları. */
export default function FacultyAdminPage() {
  return (
    <Layout crumbs={[{ label: 'Fakülte Yönetimi' }]}>
      <div className="mx-auto max-w-5xl space-y-6">
        <FacultyBolognaImport />
        <TermsPanel />
        <StructurePanel />
        <UsersPanel />
      </div>
    </Layout>
  )
}
