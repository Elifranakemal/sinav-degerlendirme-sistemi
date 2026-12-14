import { useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { api } from '../api'
import { useAuth } from '../auth'
import { Alert, Button, Input, errorMessage } from '../components/ui'

const RULE = 'En az 8 karakter; harf ve rakam içermeli.'

function Shell({ title, subtitle, children }: { title: string; subtitle: string; children: React.ReactNode }) {
  return (
    <div className="flex min-h-screen items-center justify-center px-4">
      <div className="w-full max-w-md rounded-3xl border border-gray-200 bg-white p-10 shadow-xl">
        <h1 className="text-2xl font-medium">{title}</h1>
        <p className="mt-2 mb-6 text-sm text-gray-600">{subtitle}</p>
        {children}
      </div>
    </div>
  )
}

/** Yeni şifre + tekrar alanları; eşleşme kontrolü burada, kural kontrolü sunucuda. */
function useNewPassword() {
  const [password, setPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const fields = (
    <>
      <Input label="Yeni Şifre" type="password" minLength={8} value={password} onChange={(e) => setPassword(e.target.value)} required />
      <Input label="Yeni Şifre (Tekrar)" type="password" minLength={8} value={confirm} onChange={(e) => setConfirm(e.target.value)} required />
      <p className="text-xs text-gray-500">{RULE}</p>
    </>
  )
  return { password, matches: password === confirm, fields }
}

/** E-postadaki sıfırlama bağlantısının açtığı sayfa (/sifre-sifirla?token=…). */
export function ResetPasswordPage() {
  const [params] = useSearchParams()
  const token = params.get('token') ?? ''
  const { password, matches, fields } = useNewPassword()
  const [done, setDone] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (!matches) return setError('Şifreler eşleşmiyor.')
    setError('')
    setBusy(true)
    try {
      setDone((await api.post<{ message: string }>('/auth/reset-password', { token, newPassword: password })).message)
    } catch (err) {
      setError(errorMessage(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <Shell title="Yeni Şifre Belirle" subtitle="Bağlantı 1 saat geçerlidir ve bir kez kullanılabilir.">
      {done ? (
        <div className="space-y-4">
          <Alert kind="success">{done}</Alert>
          <Link to="/giris" className="block text-center text-sm font-semibold text-gray-700 hover:text-gray-900">Giriş sayfasına dön</Link>
        </div>
      ) : !token ? (
        <Alert kind="error">Bağlantı eksik. E-postadaki bağlantıyı tam olarak açın.</Alert>
      ) : (
        <form onSubmit={submit} className="space-y-4">
          {fields}
          {error && <Alert kind="error">{error}</Alert>}
          <Button type="submit" loading={busy} className="w-full">Şifreyi Kaydet</Button>
        </form>
      )}
    </Shell>
  )
}

/** Geçici şifreyle açılan hesabın ilk girişi: şifre değişmeden sisteme geçilemez. */
export function ChangePasswordPage() {
  const { loginWithToken, logout } = useAuth()
  const [current, setCurrent] = useState('')
  const { password, matches, fields } = useNewPassword()
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (!matches) return setError('Şifreler eşleşmiyor.')
    setError('')
    setBusy(true)
    try {
      // Şifre değişince eski belirteç geçersizleşir; yanıttaki yeni belirteçle devam edilir.
      const res = await api.post<{ token: string }>('/auth/change-password', { currentPassword: current, newPassword: password })
      await loginWithToken(res.token)
    } catch (err) {
      setError(errorMessage(err))
      setBusy(false)
    }
  }

  return (
    <Shell title="Şifrenizi Belirleyin" subtitle="Hesabınız geçici şifreyle açıldı. Devam etmek için kendi şifrenizi belirleyin.">
      <form onSubmit={submit} className="space-y-4">
        <Input label="Geçici Şifre (e-postadaki)" type="password" value={current} onChange={(e) => setCurrent(e.target.value)} required autoFocus />
        {fields}
        {error && <Alert kind="error">{error}</Alert>}
        <Button type="submit" loading={busy} className="w-full">Şifreyi Kaydet ve Devam Et</Button>
        <button type="button" onClick={logout} className="w-full text-sm font-semibold text-gray-600 hover:text-gray-900">Çıkış</button>
      </form>
    </Shell>
  )
}
