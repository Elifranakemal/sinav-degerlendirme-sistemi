import { createContext, useContext, useEffect, useState, type ReactNode } from 'react'
import { api, tokenStore, type User, type UserRole } from './api'

interface AuthState {
  user: User | null
  loading: boolean
  login: (email: string, password: string) => Promise<User>
  /** Kurumsal girişten dönen sistem JWT'siyle oturum açar. */
  loginWithToken: (token: string) => Promise<User>
  /** Paneller arası geçiş (ör. bölüm başkanı → öğretim elemanı): yeni belirteç alır. */
  switchRole: (role: UserRole) => Promise<void>
  logout: () => void
  reload: () => Promise<void>
  /** Admin, gerekçe yazarak kullanıcının hesabına geçer; kendi belirteci dönüş için saklanır. */
  impersonate: (userId: number, reason: string) => Promise<void>
  /** Yönetici hesabına geri döner. */
  stopImpersonating: () => Promise<void>
}

const ADMIN_TOKEN_KEY = 'sds.adminToken'
const adminToken = {
  get: () => {
    try {
      return sessionStorage.getItem(ADMIN_TOKEN_KEY)
    } catch {
      return null
    }
  },
  set: (t: string | null) => {
    try {
      if (t) sessionStorage.setItem(ADMIN_TOKEN_KEY, t)
      else sessionStorage.removeItem(ADMIN_TOKEN_KEY)
    } catch {
      // depolama kapalıysa dönüş çıkış-giriş ile olur
    }
  },
}

const AuthContext = createContext<AuthState | null>(null)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<User | null>(null)
  const [loading, setLoading] = useState(() => tokenStore.get() !== null)

  useEffect(() => {
    if (!tokenStore.get()) return
    api
      .get<User>('/auth/me')
      .then(setUser)
      .catch(() => tokenStore.set(null))
      .finally(() => setLoading(false))
  }, [])

  const login = async (email: string, password: string) => {
    const res = await api.post<{ token: string; user: User }>('/auth/login', { email, password })
    tokenStore.set(res.token)
    setUser(res.user)
    return res.user
  }

  const switchRole = async (role: UserRole) => {
    const res = await api.post<{ token: string; user: User }>('/auth/switch-role', { role })
    tokenStore.set(res.token)
    setUser(res.user)
  }

  const loginWithToken = async (token: string) => {
    tokenStore.set(token)
    try {
      const u = await api.get<User>('/auth/me')
      setUser(u)
      return u
    } catch (e) {
      tokenStore.set(null)
      throw e
    }
  }

  const reload = async () => setUser(await api.get<User>('/auth/me'))

  const logout = () => {
    tokenStore.set(null)
    adminToken.set(null)
    try {
      sessionStorage.clear() // tur adımı vb. kalıntılar bir sonraki girişe taşınmasın
    } catch {
      // depolama kapalıysa yapacak bir şey yok
    }
    setUser(null)
    // Tam yenileme: bellekteki durum, sorgu önbelleği ve bfcache'teki sayfalar atılır; girişten sonra hep ana sayfa açılır.
    window.location.replace('/giris')
  }

  const impersonate = async (userId: number, reason: string) => {
    const res = await api.post<{ token: string; user: User }>('/auth/impersonate', { userId, reason })
    adminToken.set(tokenStore.get())
    tokenStore.set(res.token)
    setUser(res.user)
  }

  const stopImpersonating = async () => {
    const t = adminToken.get()
    adminToken.set(null)
    if (!t) return logout()
    tokenStore.set(t)
    try {
      setUser(await api.get<User>('/auth/me'))
    } catch {
      logout()
    }
  }

  return (
    <AuthContext.Provider value={{ user, loading, login, loginWithToken, switchRole, logout, reload, impersonate, stopImpersonating }}>{children}</AuthContext.Provider>
  )
}

// eslint-disable-next-line react-refresh/only-export-components
export function useAuth() {
  const ctx = useContext(AuthContext)
  if (!ctx) throw new Error('useAuth AuthProvider içinde kullanılmalı')
  return ctx
}
