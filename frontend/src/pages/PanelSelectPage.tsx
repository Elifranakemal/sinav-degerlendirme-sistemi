import { BookOpen, Building2, Landmark } from 'lucide-react'
import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useQueryClient } from '@tanstack/react-query'
import { panelLabel, type UserRole } from '../api'
import { useAuth } from '../auth'
import { Alert, errorMessage } from '../components/ui'

const panelHint: Record<UserRole, string> = {
  Admin: 'Kullanıcılar, roller ve sistem ayarları',
  Dean: 'Fakültenin genel bakışı, notlandırma ve optik form ayarları, onaylar',
  DepartmentHead: 'Bölümün dersleri, atamalar, Bologna aktarımı, onaylar',
  Instructor: 'Kendi dersleriniz: sınav girişi, not düzenleme ve analiz',
}
const panelIcon: Record<UserRole, typeof BookOpen> = { Admin: Building2, Dean: Landmark, DepartmentHead: Building2, Instructor: BookOpen }

/** Birden çok görevi olan hesap (ör. ders veren bölüm başkanı) girişte hangi panele gireceğini seçer. */
export default function PanelSelectPage() {
  const { user, switchRole } = useAuth()
  const qc = useQueryClient()
  const navigate = useNavigate()
  const [error, setError] = useState('')
  const [busy, setBusy] = useState<UserRole | null>(null)

  const go = async (role: UserRole) => {
    setError('')
    setBusy(role)
    try {
      if (role !== user!.role) await switchRole(role)
      qc.clear() // önceki panelin verisi kalmasın
      navigate('/', { replace: true })
    } catch (e) {
      setError(errorMessage(e))
    } finally {
      setBusy(null)
    }
  }

  return (
    <div className="flex min-h-screen items-center justify-center bg-gray-50 p-6">
      <div className="w-full max-w-xl">
        <h1 className="text-2xl font-semibold">Hoş geldiniz, {user?.fullName}</h1>
        <p className="mt-1 text-sm text-gray-500">Hangi panele girmek istiyorsunuz? Daha sonra sağ üstteki menüden paneller arasında geçebilirsiniz.</p>
        <div className="mt-6 grid gap-4 sm:grid-cols-2">
          {user?.roles.map((r) => {
            const Icon = panelIcon[r]
            return (
              <button
                key={r}
                onClick={() => go(r)}
                disabled={busy !== null}
                className="flex flex-col items-start gap-2 rounded-2xl border border-gray-200 bg-white p-6 text-left shadow-sm transition hover:border-amber-400 hover:shadow disabled:opacity-60"
              >
                <Icon className="size-6 text-amber-600" />
                <span className="text-[17px] font-semibold">{panelLabel[r]}</span>
                <span className="text-sm text-gray-500">{panelHint[r]}</span>
                {busy === r && <span className="text-xs text-gray-400">Açılıyor…</span>}
              </button>
            )
          })}
        </div>
        {error && (
          <div className="mt-4">
            <Alert kind="error">{error}</Alert>
          </div>
        )}
      </div>
    </div>
  )
}
