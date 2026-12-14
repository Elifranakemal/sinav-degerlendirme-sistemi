import { useAuth } from '../auth'
import { AuditTable } from '../components/AuditTable'
import { Layout } from '../components/Layout'

/** Kritik işlemler ve not değişiklikleri: admin hepsini, dekan fakültesini, bölüm başkanı bölümünü görür. */
export default function AuditPage() {
  const { user } = useAuth()
  const scope = user?.role === 'Admin' ? 'tüm sistem' : user?.role === 'Dean' ? `${user.facultyName} ve üniversite geneli` : user?.departmentName
  return (
    <Layout crumbs={[{ label: 'İşlem Kayıtları' }]}>
      <section className="rounded-2xl border border-gray-200 bg-white">
        <header className="border-b border-gray-100 px-5 py-4">
          <h1 className="font-semibold">İşlem Kayıtları</h1>
          <p className="mt-1 text-sm text-gray-500">
            Not değişiklikleri (eski/yeni değer ve gerekçe), yardımcı atamaları, onaylar ve diğer kritik işlemler · Kapsam: {scope}
          </p>
        </header>
        <AuditTable />
      </section>
    </Layout>
  )
}
