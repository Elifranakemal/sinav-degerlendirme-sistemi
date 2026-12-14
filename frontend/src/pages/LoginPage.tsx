import { useQuery } from '@tanstack/react-query'
import { Building2, Eye, EyeOff } from 'lucide-react'
import { useEffect, useState, type FormEvent } from 'react'
import { Link, Navigate, useNavigate } from 'react-router-dom'
import { afterLogin, api } from '../api'
import { useAuth } from '../auth'
import { Alert, Button, Input, Modal, Spinner, errorMessage } from '../components/ui'

export default function LoginPage() {
  const { user, login, loginWithToken } = useAuth()
  const navigate = useNavigate()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [show, setShow] = useState(false)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [forgot, setForgot] = useState(false)
  const sso = useQuery({ queryKey: ['sso-config'], queryFn: () => api.get<{ enabled: boolean; displayName: string; mail?: boolean }>('/auth/sso/config'), staleTime: Infinity })
  // Kurumsal girişten dönüş: #sso=<jwt> ya da #sso-hata=<mesaj>. Parça sunucuya gitmez; okununca adresten silinir.
  const [ssoBusy, setSsoBusy] = useState(() => window.location.hash.startsWith('#sso='))
  useEffect(() => {
    const hash = new URLSearchParams(window.location.hash.slice(1))
    const token = hash.get('sso')
    const failure = hash.get('sso-hata')
    if (!token && !failure) return
    window.history.replaceState(null, '', window.location.pathname)
    if (failure) setError(failure)
    if (token)
      loginWithToken(token)
        .then((u) => navigate(afterLogin(u), { replace: true }))
        .catch((e) => setError(errorMessage(e)))
        .finally(() => setSsoBusy(false))
  }, [loginWithToken, navigate])

  if (user) return <Navigate to={afterLogin(user)} replace />

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setError('')
    setBusy(true)
    try {
      navigate(afterLogin(await login(email, password)))
    } catch (err) {
      setError(errorMessage(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="flex min-h-screen flex-col items-center justify-center px-4">
      <div className="grid w-full max-w-4xl overflow-hidden rounded-3xl border border-gray-200 bg-white shadow-xl md:grid-cols-2">
        <div className="flex flex-col items-center justify-center gap-8 bg-[linear-gradient(135deg,#374151_0%,#c9b13a_35%,#ffd600_50%,#8a7400_75%,#000_100%)] px-8 py-14">
          <span className="rounded-full bg-white p-2">
            <img src="/logo.png" alt="Selçuk Üniversitesi" className="size-28" />
          </span>
          <h1 className="text-xl font-semibold text-white">Sınav Değerlendirme Sistemi</h1>
        </div>
        <form onSubmit={submit} className="flex flex-col gap-5 px-10 py-12">
          <div>
            <h2 className="text-2xl font-medium">Giriş Yap</h2>
            <p className="mt-2 text-gray-600">Sisteme erişim için bilgilerinizi girin</p>
          </div>
          {ssoBusy && <Spinner label="Kurumsal hesapla giriş yapılıyor…" />}
          {sso.data?.enabled && (
            <>
              <a
                href="/api/auth/sso"
                className="inline-flex items-center justify-center gap-2 rounded-lg border border-gray-900 bg-gray-900 px-4 py-2.5 text-sm font-semibold text-white hover:bg-gray-800"
              >
                <Building2 className="size-4" /> {sso.data.displayName}
              </a>
              <div className="flex items-center gap-3 text-xs text-gray-400">
                <span className="h-px flex-1 bg-gray-200" /> ya da e-posta ve şifreyle <span className="h-px flex-1 bg-gray-200" />
              </div>
            </>
          )}
          <Input label="E-posta" type="email" placeholder="ornek@selcuk.edu.tr" value={email} onChange={(e) => setEmail(e.target.value)} required autoFocus />
          <label className="block">
            <span className="mb-1.5 block text-sm font-semibold text-gray-800">Şifre</span>
            <div className="relative">
              <Input type={show ? 'text' : 'password'} value={password} onChange={(e) => setPassword(e.target.value)} required className="pr-10" />
              <button type="button" onClick={() => setShow((s) => !s)} className="absolute top-2 right-3 text-gray-500" aria-label="Şifreyi göster">
                {show ? <Eye className="size-4" /> : <EyeOff className="size-4" />}
              </button>
            </div>
          </label>
          {error && <Alert kind="error">{error}</Alert>}
          <Button type="submit" loading={busy}>
            Giriş Yap
          </Button>
          <button type="button" onClick={() => setForgot(true)} className="text-sm font-semibold text-gray-600 hover:text-gray-900">
            Şifremi Unuttum
          </button>
        </form>
      </div>
      <p className="mt-10 text-sm text-gray-600">
        © {new Date().getFullYear()} Selçuk Üniversitesi. Tüm hakları saklıdır. ·{' '}
        <Link to="/aydinlatma-metni" className="font-semibold hover:text-gray-900">
          KVKK Aydınlatma Metni
        </Link>
      </p>
      {forgot && <ForgotModal initialEmail={email} mailEnabled={sso.data?.mail !== false} onClose={() => setForgot(false)} />}
    </div>
  )
}

function ForgotModal({ initialEmail, mailEnabled, onClose }: { initialEmail: string; mailEnabled: boolean; onClose: () => void }) {
  // E-posta sunucusu yoksa bağlantı gönderilemez; doğrudan onaylı yol açılır.
  const [mode, setMode] = useState<'link' | 'approval'>(mailEnabled ? 'link' : 'approval')
  const [email, setEmail] = useState(initialEmail)
  const [password, setPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const [done, setDone] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setError('')
    if (mode === 'approval' && password !== confirm) {
      setError('Şifreler eşleşmiyor.')
      return
    }
    setBusy(true)
    try {
      const r = mode === 'link'
        ? await api.post<{ message: string }>('/auth/reset-link', { email })
        : await api.post<{ message: string }>('/auth/forgot-password', { email, newPassword: password })
      setDone(r.message)
    } catch (err) {
      setError(errorMessage(err))
    } finally {
      setBusy(false)
    }
  }

  const tab = (m: typeof mode, label: string) => (
    <button
      type="button"
      onClick={() => { setMode(m); setError('') }}
      className={`flex-1 rounded-lg px-3 py-2 text-sm font-semibold ${mode === m ? 'bg-gray-900 text-white' : 'bg-gray-100 text-gray-700'}`}
    >
      {label}
    </button>
  )

  return (
    <Modal
      title="Şifremi Unuttum"
      subtitle={mode === 'link'
        ? 'Kurumsal e-postanıza tek kullanımlık bir sıfırlama bağlantısı gönderilir (1 saat geçerli).'
        : 'Yeni şifrenizi belirleyin. Talebiniz onaylandığında bu şifreyle giriş yapabilirsiniz (öğretim elemanıysanız bölüm başkanınız, bölüm başkanıysanız sistem yöneticisi onaylar).'}
      onClose={onClose}
    >
      {done ? (
        <Alert kind="success">{done}</Alert>
      ) : (
        <form onSubmit={submit} className="space-y-4">
          {mailEnabled && (
            <div className="flex gap-2">
              {tab('link', 'E-postama bağlantı gönder')}
              {tab('approval', 'E-postama erişemiyorum')}
            </div>
          )}
          <Input label="E-posta" type="email" value={email} onChange={(e) => setEmail(e.target.value)} required />
          {mode === 'approval' && (
            <>
              <Input label="Yeni Şifre" type="password" minLength={8} value={password} onChange={(e) => setPassword(e.target.value)} required />
              <Input label="Yeni Şifre (Tekrar)" type="password" minLength={8} value={confirm} onChange={(e) => setConfirm(e.target.value)} required />
              <p className="text-xs text-gray-500">En az 8 karakter; harf ve rakam içermeli.</p>
            </>
          )}
          {error && <Alert kind="error">{error}</Alert>}
          <Button type="submit" loading={busy} className="w-full">
            {mode === 'link' ? 'Bağlantı Gönder' : 'Onaya Gönder'}
          </Button>
        </form>
      )}
    </Modal>
  )
}
