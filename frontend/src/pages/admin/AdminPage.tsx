import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Activity, Archive, Building2, FileText, History, KeyRound, LayoutDashboard, Library, LogIn, Pencil, Plus, ScrollText, Trash2, Users } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { api, roleLabel, type BolognaProgram, type Course, type Faculty, type User, type UserRole } from '../../api'
import { useAuth } from '../../auth'
import { AuditTable } from '../../components/AuditTable'
import { Layout } from '../../components/Layout'
import { ResetRequests } from '../../components/ResetRequests'
import { Alert, Button, Input, Modal, Spinner, errorMessage } from '../../components/ui'
import { Box } from './Box'
import { GradingPanel, OpticPanel } from './SettingsPanels'
import { TermsPanel } from './TermsPanel'
import { SystemLogPanel } from './SystemLogPanel'

type Tab = 'users' | 'structure' | 'courses' | 'terms' | 'resets' | 'grading' | 'optic' | 'audit' | 'logs'

const tabs: { id: Tab; label: string; icon: typeof KeyRound }[] = [
  { id: 'users', label: 'Kullanıcılar ve Roller', icon: Users },
  { id: 'structure', label: 'Fakülte / Bölüm', icon: Building2 },
  { id: 'courses', label: 'Dersler', icon: Library },
  { id: 'terms', label: 'Dönemler ve Arşiv', icon: Archive },
  { id: 'resets', label: 'Şifre Talepleri', icon: KeyRound },
  { id: 'grading', label: 'Notlandırma Yönetmeliği', icon: ScrollText },
  { id: 'optic', label: 'Optik Form Ayarları', icon: FileText },
  { id: 'audit', label: 'İşlem Kayıtları', icon: History },
  { id: 'logs', label: 'Sistem Günlüğü', icon: Activity },
]

export default function AdminPage() {
  const [tab, setTab] = useState<Tab>('users')

  return (
    <Layout crumbs={[{ label: 'Yönetim Paneli' }]}>
      <div className="mb-8 flex flex-wrap items-center justify-between gap-4">
        <span className="text-[17px]">Sistem Yönetimi</span>
        <Link to="/genel-bakis" className="inline-flex items-center gap-2 rounded-lg border border-gray-300 bg-white px-3 py-1.5 text-sm font-semibold hover:bg-gray-50">
          <LayoutDashboard className="size-4" /> Genel Bakış (salt okunur)
        </Link>
      </div>
      <div className="grid gap-6 lg:grid-cols-[280px_1fr]">
        <nav className="h-fit space-y-1 rounded-2xl border border-gray-200 bg-white p-6">
          {tabs.map((t) => (
            <button
              key={t.id}
              onClick={() => setTab(t.id)}
              className={`flex w-full items-center gap-3 rounded-lg px-4 py-2.5 text-left text-sm font-semibold ${tab === t.id ? 'bg-brand' : 'hover:bg-gray-50'}`}
            >
              <t.icon className="size-4" /> {t.label}
            </button>
          ))}
        </nav>
        <div className="min-w-0">
          {tab === 'users' && <UsersPanel />}
          {tab === 'structure' && <StructurePanel />}
          {tab === 'courses' && <CoursesPanel />}
          {tab === 'terms' && <TermsPanel />}
          {tab === 'resets' && (
            <Box title="Şifre Sıfırlama Talepleri">
              <ResetRequests hint="Talepleri normalde öğretim elemanları için bölüm başkanı, bölüm başkanları için yalnız admin onaylar. Admin; bölüm başkanlarının, dekanların ve onaylayanı olmayan kullanıcıların taleplerini burada sonuçlandırır. Yeni şifreyi kullanıcı kendisi belirler." />
            </Box>
          )}
          {tab === 'grading' && <GradingPanel />}
          {tab === 'optic' && <OpticPanel />}
          {tab === 'logs' && <SystemLogPanel />}
          {tab === 'audit' && (
            <Box title="İşlem Kayıtları">
              <p className="-mt-2 mb-4 text-sm text-gray-600">Tüm sistemdeki not değişiklikleri (eski/yeni değer ve gerekçe), atamalar, ders aktif/pasif değişiklikleri ve ayar değişiklikleri.</p>
              <AuditTable />
            </Box>
          )}
        </div>
      </div>
    </Layout>
  )
}

const useFaculties = () => useQuery({ queryKey: ['admin-faculties'], queryFn: () => api.get<Faculty[]>('/admin/faculties') })

// ---------------- Kullanıcılar ve roller ----------------

const roleScope: Record<UserRole, string> = {
  Admin: 'Tüm sistem · kullanıcı, rol ve ayar yönetimi',
  Dean: 'Fakültesi · salt okunur',
  DepartmentHead: 'Bölümü · salt okunur, öğretim elemanlarının şifre taleplerini onaylar',
  Instructor: 'Yalnız kendi dersleri · okuma ve yazma',
}

/** Admin: tüm kullanıcılar. Dekan (Fakülte Yönetimi): fakültesinin bölüm başkanı ve öğretim elemanları. */
export function UsersPanel() {
  const users = useQuery({ queryKey: ['admin-users'], queryFn: () => api.get<User[]>('/admin/users') })
  const [filter, setFilter] = useState<UserRole | ''>('')
  const [q, setQ] = useState('')
  const [editing, setEditing] = useState<User | 'new' | null>(null)
  const [actingAs, setActingAs] = useState<User | null>(null)

  if (!users.data) return <Spinner />
  const fold = (x: string | null) => (x ?? '').toLocaleLowerCase('tr-TR')
  const needle = fold(q.trim())
  const rows = users.data.filter(
    (u) =>
      (filter === '' || u.role === filter || (filter === 'Instructor' && u.alsoInstructor)) &&
      (!needle || [u.fullName, u.email, u.departmentName, u.facultyName].some((x) => fold(x).includes(needle))),
  )

  return (
    <Box
      title="Kullanıcılar ve Roller"
      actions={
        <div className="flex flex-wrap gap-2">
          <input
            value={q}
            onChange={(e) => setQ(e.target.value)}
            placeholder="Ad, e-posta ya da bölüm ara…"
            className="w-60 rounded-lg border border-gray-200 bg-white px-3 py-2 text-sm"
            aria-label="Kullanıcı ara"
          />
          <select value={filter} onChange={(e) => setFilter(e.target.value as UserRole | '')} className="rounded-lg border border-gray-200 bg-gray-50 px-3 py-2 text-sm">
            <option value="">Tüm roller</option>
            {(Object.keys(roleLabel) as UserRole[]).map((r) => <option key={r} value={r}>{roleLabel[r]}</option>)}
          </select>
          <Button onClick={() => setEditing('new')}>
            <Plus className="size-4" /> Yeni Kullanıcı
          </Button>
        </div>
      }
    >
      <div className="mb-4">
        <Alert kind="info">
          Ders veren dekan ya da bölüm başkanı için ayrı hesap açılmaz: kullanıcıyı düzenleyip <b>Ayrıca ders veriyor</b>u işaretleyin. Aynı e-posta ve şifreyle
          girişte hangi panele (dekanlık/bölüm başkanlığı ya da öğretim elemanı) gireceğini seçer, üst çubuktan paneller arasında geçer.
        </Alert>
      </div>
      <div className="overflow-x-auto">
        <table className="w-full text-sm">
          <thead className="text-left">
            <tr className="border-b border-gray-200">
              {['Ad Soyad', 'E-posta', 'Rol', 'Kapsam', 'Durum', ''].map((h) => <th key={h} className="px-2 py-3">{h}</th>)}
            </tr>
          </thead>
          <tbody>
            {rows.map((u) => (
              <tr key={u.id} className={`border-b border-gray-100 ${u.isActive ? '' : 'text-gray-400'}`}>
                <td className="px-2 py-3 font-semibold">{u.fullName}</td>
                <td className="px-2 py-3">{u.email}</td>
                <td className="px-2 py-3">
                  <span className="rounded-full bg-gray-100 px-2 py-0.5 text-xs font-semibold">{roleLabel[u.role]}</span>
                  {u.alsoInstructor && <span className="ml-1 rounded-full bg-amber-50 px-2 py-0.5 text-xs font-semibold text-amber-700">+ {roleLabel.Instructor}</span>}
                </td>
                <td className="px-2 py-3">{u.role === 'Admin' ? 'Tüm sistem' : u.role === 'Dean' ? u.facultyName : u.departmentName}</td>
                <td className="px-2 py-3">{u.isActive ? 'Aktif' : 'Pasif'}</td>
                <td className="px-2 py-3 text-right whitespace-nowrap">
                  {u.isActive && u.role !== 'Admin' && (
                    <button
                      onClick={() => setActingAs(u)}
                      className="mr-3 text-gray-500 hover:text-gray-900"
                      aria-label={`${u.fullName} yerine geç`}
                      title="Gerekçe yazarak bu kullanıcının hesabına geç ve onun yetkileriyle düzenle"
                    >
                      <LogIn className="size-4" />
                    </button>
                  )}
                  <button onClick={() => setEditing(u)} className="text-gray-500 hover:text-gray-900" aria-label="Düzenle">
                    <Pencil className="size-4" />
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {editing && <UserModal user={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
      {actingAs && <ImpersonateModal user={actingAs} onClose={() => setActingAs(null)} />}
    </Box>
  )
}

/** Gerekçeyle kullanıcının hesabına geçiş: işlemler adminin adına kaydedilir, şifre ve kişisel bilgiler kapalıdır. */
function ImpersonateModal({ user, onClose }: { user: User; onClose: () => void }) {
  const { impersonate } = useAuth()
  const qc = useQueryClient()
  const navigate = useNavigate()
  const [reason, setReason] = useState('')
  const go = useMutation({
    mutationFn: () => impersonate(user.id, reason.trim()),
    onSuccess: () => {
      qc.clear()
      navigate('/')
    },
  })
  return (
    <Modal title={`${user.fullName} hesabına geç`} subtitle={roleLabel[user.role]} onClose={onClose}>
      <div className="space-y-3 text-sm">
        <p className="text-gray-600">
          Bu kullanıcının sayfalarını onun yetkileriyle görür ve düzenlersiniz. Yaptığınız her işlem <b>sizin adınıza</b> ve bu gerekçeyle işlem kayıtlarına düşer. Kullanıcının
          e-postası, şifresi ve şifre talepleri size kapalıdır. Geçiş 2 saat geçerlidir.
        </p>
        <textarea
          value={reason}
          onChange={(e) => setReason(e.target.value)}
          rows={3}
          placeholder="Gerekçe (en az 10 karakter), ör. hoca raporlu, bütünleme notu düzeltmesi isteniyor"
          className="w-full rounded-lg border border-gray-200 px-3 py-2"
          aria-label="Geçiş gerekçesi"
        />
        {go.isError && <Alert kind="error">{errorMessage(go.error)}</Alert>}
        <div className="flex justify-end gap-2">
          <Button variant="secondary" onClick={onClose}>
            Vazgeç
          </Button>
          <Button disabled={reason.trim().length < 10} loading={go.isPending} onClick={() => go.mutate()}>
            <LogIn className="size-4" /> Hesaba geç
          </Button>
        </div>
      </div>
    </Modal>
  )
}

function UserModal({ user, onClose }: { user: User | null; onClose: () => void }) {
  const qc = useQueryClient()
  const { user: me } = useAuth()
  const faculties = useFaculties()
  const [form, setForm] = useState({
    email: user?.email ?? '',
    fullName: user?.fullName ?? '',
    role: user?.role ?? ('Instructor' as UserRole),
    facultyId: user?.facultyId ?? null,
    departmentId: user?.departmentId ?? null,
    isActive: user?.isActive ?? true,
    alsoInstructor: user?.alsoInstructor ?? false,
  })
  const canTeach = form.role === 'Dean' || form.role === 'DepartmentHead'
  const save = useMutation({
    mutationFn: () => {
      const body = { ...form, alsoInstructor: canTeach && form.alsoInstructor }
      return user ? api.put(`/admin/users/${user.id}`, body) : api.post('/admin/users', body)
    },
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin-users'] })
      onClose()
    },
  })
  const remove = useMutation({
    mutationFn: () => api.del(`/admin/users/${user!.id}`),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin-users'] })
      onClose()
    },
  })
  const submit = (e: FormEvent) => {
    e.preventDefault()
    save.mutate()
  }
  const departments = faculties.data?.flatMap((f) => f.departments.map((d) => ({ ...d, facultyName: f.name, facultyOf: f.id }))) ?? []
  const isSelf = user?.id === me?.id

  return (
    <Modal title={user ? 'Kullanıcıyı Düzenle' : 'Yeni Kullanıcı'} onClose={onClose}>
      <form onSubmit={submit} className="space-y-4">
        <Input label="Ad Soyad" value={form.fullName} onChange={(e) => setForm({ ...form, fullName: e.target.value })} required />
        {!user && <Input label="E-posta" type="email" value={form.email} onChange={(e) => setForm({ ...form, email: e.target.value })} required />}
        {!user && <p className="text-xs text-gray-500">Şifre girilmez: sistem geçici şifre üretip bu adrese e-postayla gönderir; kullanıcı ilk girişte kendi şifresini belirler.</p>}

        <label className="block">
          <span className="mb-1.5 block text-sm font-semibold">Rol</span>
          <select
            value={form.role}
            disabled={isSelf}
            onChange={(e) => setForm({ ...form, role: e.target.value as UserRole })}
            className="w-full rounded-lg border border-gray-200 bg-gray-50 px-3 py-2 text-sm"
          >
            {(Object.keys(roleLabel) as UserRole[])
              .filter((r) => me?.role === 'Admin' || r === 'DepartmentHead' || r === 'Instructor') // dekan bölüm başkanı ve öğretim elemanı atar
              .map((r) => <option key={r} value={r}>{roleLabel[r]}</option>)}
          </select>
          <span className="mt-1 block text-xs text-gray-500">{roleScope[form.role]}</span>
        </label>

        {form.role === 'Dean' && (
          <label className="block">
            <span className="mb-1.5 block text-sm font-semibold">Fakülte</span>
            <select
              value={form.facultyId ?? ''}
              onChange={(e) => setForm({ ...form, facultyId: e.target.value ? Number(e.target.value) : null })}
              className="w-full rounded-lg border border-gray-200 bg-gray-50 px-3 py-2 text-sm"
              required
            >
              <option value="">Seçin…</option>
              {faculties.data?.map((f) => <option key={f.id} value={f.id}>{f.code} · {f.name}</option>)}
            </select>
          </label>
        )}
        {canTeach && (
          <label className="flex items-start gap-2 text-sm font-semibold">
            <input
              type="checkbox"
              checked={form.alsoInstructor}
              onChange={(e) => setForm({ ...form, alsoInstructor: e.target.checked })}
              className="mt-0.5 size-4 accent-amber-500"
            />
            <span>
              Ayrıca ders veriyor
              <span className="block font-normal text-gray-500">
                Aynı e-posta ve şifreyle öğretim elemanı paneline de girer; girişte hangi panele gireceğini seçer.
              </span>
            </span>
          </label>
        )}
        {(form.role === 'DepartmentHead' || form.role === 'Instructor' || (form.role === 'Dean' && form.alsoInstructor)) && (
          <label className="block">
            <span className="mb-1.5 block text-sm font-semibold">{form.role === 'Dean' ? 'Ders verdiği bölüm' : 'Bölüm'}</span>
            <select
              value={form.departmentId ?? ''}
              onChange={(e) => setForm({ ...form, departmentId: e.target.value ? Number(e.target.value) : null })}
              className="w-full rounded-lg border border-gray-200 bg-gray-50 px-3 py-2 text-sm"
              required
            >
              <option value="">Seçin…</option>
              {departments.filter((d) => form.role !== 'Dean' || d.facultyOf === form.facultyId).map((d) => <option key={d.id} value={d.id}>{d.facultyName} · {d.name}</option>)}
            </select>
          </label>
        )}
        {user && (
          <label className="flex items-center gap-2 text-sm font-semibold">
            <input type="checkbox" checked={form.isActive} disabled={isSelf} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} className="size-4 accent-amber-500" />
            Hesap aktif <span className="font-normal text-gray-500">(görev değişince hesap silinmez, pasifleştirilir)</span>
          </label>
        )}
        {(save.isError || remove.isError) && <Alert kind="error">{errorMessage(save.error ?? remove.error)}</Alert>}
        <div className="flex gap-3">
          <Button type="submit" loading={save.isPending} className="flex-1">
            Kaydet
          </Button>
          {user && !isSelf && (
            <Button type="button" variant="danger" loading={remove.isPending} onClick={() => remove.mutate()}>
              <Trash2 className="size-4" /> Sil
            </Button>
          )}
        </div>
      </form>
    </Modal>
  )
}

// ---------------- Fakülte / bölüm ----------------

/** Admin: fakülte ve bölümler. Dekan: yalnız kendi fakültesinin bölümleri (fakülte tanımı ve Bologna programı adminde). */
export function StructurePanel() {
  const qc = useQueryClient()
  const isAdmin = useAuth().user?.role === 'Admin'
  const faculties = useFaculties()
  const [editing, setEditing] = useState<{ kind: 'faculty' | 'department'; id?: number; facultyId?: number; code: string; name: string } | null>(null)
  const [linking, setLinking] = useState<{ id: number; name: string; faculty: string } | null>(null)
  const [error, setError] = useState('')
  const set = (data: Faculty[]) => qc.setQueryData(['admin-faculties'], data)
  const remove = useMutation({
    mutationFn: (v: { kind: 'faculties' | 'departments'; id: number }) => api.del<Faculty[]>(`/admin/${v.kind}/${v.id}`),
    onSuccess: set,
    onError: (e) => setError(errorMessage(e)),
  })

  if (!faculties.data) return <Spinner />
  return (
    <Box
      title="Fakülte ve Bölümler"
      actions={
        isAdmin && <Button onClick={() => setEditing({ kind: 'faculty', code: '', name: '' })}>
          <Plus className="size-4" /> Fakülte Ekle
        </Button>
      }
    >
      <p className="-mt-2 mb-4 text-sm text-gray-600">Fakülte kodu, ders kodlarının ilk iki hanesidir (ör. 3301651 → 33).</p>
      {error && (
        <div className="mb-4">
          <Alert kind="error">{error}</Alert>
        </div>
      )}
      <div className="space-y-4">
        {faculties.data.map((f) => (
          <div key={f.id} className="rounded-xl border border-gray-200">
            <div className="flex items-center justify-between bg-gray-50 px-4 py-3">
              <span className="font-semibold">
                <span className="mr-2 rounded bg-brand px-2 py-0.5 font-mono text-xs">{f.code}</span>
                {f.name}
              </span>
              <span className="flex gap-3">
                <button onClick={() => setEditing({ kind: 'department', facultyId: f.id, code: '', name: '' })} className="text-sm font-semibold text-gray-700 hover:text-gray-900">
                  + Bölüm
                </button>
                {isAdmin && <button onClick={() => setEditing({ kind: 'faculty', id: f.id, code: f.code, name: f.name })} aria-label="Düzenle"><Pencil className="size-4 text-gray-500" /></button>}
                {isAdmin && <button onClick={() => remove.mutate({ kind: 'faculties', id: f.id })} aria-label="Sil"><Trash2 className="size-4 text-gray-400 hover:text-red-600" /></button>}
              </span>
            </div>
            <ul className="divide-y divide-gray-100">
              {f.departments.length === 0 && <li className="px-4 py-3 text-sm text-gray-500">Bölüm yok.</li>}
              {f.departments.map((d) => (
                <li key={d.id} className="flex items-center justify-between px-4 py-2.5 text-sm">
                  <span>
                    <span className="mr-2 font-mono text-xs text-gray-500">{d.code}</span>
                    {d.name}
                    <button
                      type="button"
                      disabled={!isAdmin}
                      onClick={() => setLinking({ id: d.id, name: d.name, faculty: f.name })}
                      className="ml-3 text-xs text-gray-500 hover:text-gray-900 hover:underline"
                      title="Bölüm başkanının Bologna'dan ders çektiği program"
                    >
                      Bologna: {d.bolognaProgramName ?? 'otomatik bulunur'}
                    </button>
                  </span>
                  <span className="flex gap-3">
                    <button onClick={() => setEditing({ kind: 'department', id: d.id, facultyId: f.id, code: d.code, name: d.name })} aria-label="Düzenle"><Pencil className="size-4 text-gray-500" /></button>
                    <button onClick={() => remove.mutate({ kind: 'departments', id: d.id })} aria-label="Sil"><Trash2 className="size-4 text-gray-400 hover:text-red-600" /></button>
                  </span>
                </li>
              ))}
            </ul>
          </div>
        ))}
      </div>
      {editing && <StructureModal value={editing} onClose={() => setEditing(null)} onSaved={set} />}
      {linking && <BolognaProgramModal department={linking} onClose={() => setLinking(null)} />}
    </Box>
  )
}

/** Admin: bölümün Bologna programını bağlar (otomatik eşleşme bulunamazsa). Bölüm başkanı bu listeyi görmez. */
function BolognaProgramModal({ department, onClose }: { department: { id: number; name: string; faculty: string }; onClose: () => void }) {
  const qc = useQueryClient()
  const programs = useQuery({ queryKey: ['bologna-programs'], queryFn: () => api.get<BolognaProgram[]>('/bologna/programs'), staleTime: Infinity })
  const [q, setQ] = useState(department.name)
  const save = useMutation({
    mutationFn: (programId: string | null) => api.put(`/bologna/departments/${department.id}/program`, { programId }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin-faculties'] })
      onClose()
    },
  })
  const needle = q.toLocaleLowerCase('tr')
  const found = (programs.data ?? []).filter((p) => `${p.faculty} ${p.name} ${p.level}`.toLocaleLowerCase('tr').includes(needle)).slice(0, 30)
  return (
    <Modal title={`Bologna Programı · ${department.name}`} onClose={onClose}>
      <p className="mb-3 text-sm text-gray-600">
        Program bağlı değilse Bologna'da <b>{department.faculty} · {department.name}</b> adıyla otomatik aranır. Yalnız ad farklıysa buradan bağlayın.
      </p>
      <input
        autoFocus
        value={q}
        onChange={(e) => setQ(e.target.value)}
        placeholder="Program ara"
        className="w-full rounded-lg border border-gray-200 bg-gray-50 px-3 py-2 text-sm focus:border-gray-400 focus:bg-white focus:outline-none"
      />
      {programs.isLoading && <Spinner label="Bologna program listesi okunuyor…" />}
      {programs.isError && <Alert kind="error">{errorMessage(programs.error)}</Alert>}
      {save.isError && <Alert kind="error">{errorMessage(save.error)}</Alert>}
      <ul className="mt-2 max-h-64 overflow-auto text-sm">
        {found.map((p) => (
          <li key={p.id}>
            <button type="button" onClick={() => save.mutate(p.id)} className="w-full rounded px-2 py-1.5 text-left hover:bg-gray-100">
              <b>{p.name}</b> <span className="text-gray-500">({p.level}) · {p.faculty}</span>
            </button>
          </li>
        ))}
      </ul>
      <button type="button" onClick={() => save.mutate(null)} className="mt-3 text-xs font-semibold text-gray-500 hover:text-red-600">
        Bağlantıyı kaldır (otomatik aransın)
      </button>
    </Modal>
  )
}

function StructureModal({
  value,
  onClose,
  onSaved,
}: {
  value: { kind: 'faculty' | 'department'; id?: number; facultyId?: number; code: string; name: string }
  onClose: () => void
  onSaved: (f: Faculty[]) => void
}) {
  const [code, setCode] = useState(value.code)
  const [name, setName] = useState(value.name)
  const base = value.kind === 'faculty' ? '/admin/faculties' : '/admin/departments'
  const save = useMutation({
    mutationFn: () => {
      const body = value.kind === 'faculty' ? { code, name } : { facultyId: value.facultyId, code, name }
      return value.id ? api.put<Faculty[]>(`${base}/${value.id}`, body) : api.post<Faculty[]>(base, body)
    },
    onSuccess: (f) => {
      onSaved(f)
      onClose()
    },
  })
  const title = `${value.kind === 'faculty' ? 'Fakülte' : 'Bölüm'} ${value.id ? 'Düzenle' : 'Ekle'}`
  return (
    <Modal title={title} onClose={onClose}>
      <form
        onSubmit={(e) => {
          e.preventDefault()
          save.mutate()
        }}
        className="space-y-4"
      >
        <Input label="Kod" placeholder={value.kind === 'faculty' ? '33' : '01'} value={code} onChange={(e) => setCode(e.target.value)} required />
        <Input label="Ad" value={name} onChange={(e) => setName(e.target.value)} required />
        {save.isError && <Alert kind="error">{errorMessage(save.error)}</Alert>}
        <Button type="submit" loading={save.isPending} className="w-full">
          Kaydet
        </Button>
      </form>
    </Modal>
  )
}

// ---------------- Dersler ----------------

function CoursesPanel() {
  const qc = useQueryClient()
  const courses = useQuery({ queryKey: ['admin-courses'], queryFn: () => api.get<Course[]>('/admin/courses') })
  const users = useQuery({ queryKey: ['admin-users'], queryFn: () => api.get<User[]>('/admin/users') })
  const faculties = useFaculties()
  const [error, setError] = useState('')
  const [department, setDepartment] = useState<number | null>(null)
  const assign = useMutation({
    mutationFn: (v: { courseId: number; instructorId: number }) => api.put(`/courses/${v.courseId}/instructor`, { instructorId: v.instructorId }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin-courses'] }),
    onError: (e) => setError(errorMessage(e)),
  })
  if (!courses.data || !users.data || !faculties.data) return <Spinner />
  const instructors = users.data.filter((u) => u.role === 'Instructor' && u.isActive)
  // Ortak dersler (ör. TÜRK DİLİ) her bölümde ayrı derstir ve ayrı hocası olabilir: liste bölüm bölüm gösterilir.
  const rows = courses.data.filter((c) => c.departmentId === department)

  return (
    <Box title="Dersler">
      <p className="-mt-2 mb-4 text-sm text-gray-600">
        Her bölümün dersleri ayrıdır; aynı ders (ör. TÜRK DİLİ) farklı bölümlerde farklı öğretim elemanına verilebilir. Bir öğretim elemanı ayrılırsa dersi aynı bölümdeki başka bir öğretim elemanına buradan devredebilirsiniz.
      </p>
      <label className="mb-4 flex flex-wrap items-center gap-2 text-sm">
        <span className="font-semibold">Bölüm</span>
        <select
          value={department ?? ''}
          onChange={(e) => setDepartment(e.target.value ? Number(e.target.value) : null)}
          className="rounded-lg border border-gray-200 bg-white px-3 py-2"
        >
          <option value="">Bölüm seçin…</option>
          {faculties.data.map((f) => (
            <optgroup key={f.id} label={f.name}>
              {f.departments.map((d) => (
                <option key={d.id} value={d.id}>
                  {d.name} ({courses.data.filter((c) => c.departmentId === d.id).length} ders)
                </option>
              ))}
            </optgroup>
          ))}
        </select>
      </label>
      {error && (
        <div className="mb-4">
          <Alert kind="error">{error}</Alert>
        </div>
      )}
      {department === null ? (
        <p className="rounded-lg bg-gray-50 py-8 text-center text-sm text-gray-500">Dersleri görmek için bir bölüm seçin.</p>
      ) : (
      <div className="overflow-x-auto">
        <table className="w-full text-sm">
          <thead className="text-left">
            <tr className="border-b border-gray-200">
              {['Akademik Yıl', 'Ders', 'Öğretim Elemanı', 'İkinci Öğretim Elemanı'].map((h) => <th key={h} className="px-2 py-3">{h}</th>)}
            </tr>
          </thead>
          <tbody>
            {rows.length === 0 && (
              <tr>
                <td colSpan={4} className="py-6 text-center text-gray-500">Bu bölümde kayıtlı ders yok.</td>
              </tr>
            )}
            {rows.map((c) => {
              const options = instructors.filter((i) => i.departmentId === c.departmentId)
              return (
                <tr key={c.id} className="border-b border-gray-100">
                  <td className="px-2 py-3">{c.academicYear}</td>
                  <td className="px-2 py-3">
                    <Link to={`/dersler/${c.id}`} className="hover:underline">
                      <b className="font-mono">{c.code}</b> {c.name}
                    </Link>
                  </td>
                  <td className="px-2 py-3">
                    <select
                      value={c.instructorId ?? ''}
                      onChange={(e) => e.target.value && assign.mutate({ courseId: c.id, instructorId: Number(e.target.value) })}
                      className="rounded-lg border border-gray-200 bg-gray-50 px-2 py-1.5"
                    >
                      {c.instructorId === null && <option value="">— Atanmamış —</option>}
                      {c.instructorId !== null && !options.some((i) => i.id === c.instructorId) && <option value={c.instructorId}>{c.instructorName}</option>}
                      {options.map((i) => <option key={i.id} value={i.id}>{i.fullName}</option>)}
                    </select>
                  </td>
                  <td className="px-2 py-3 text-gray-600">{c.coInstructorName || '—'}</td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
      )}
    </Box>
  )
}
