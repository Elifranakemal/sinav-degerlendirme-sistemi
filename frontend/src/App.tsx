import type { ReactNode } from 'react'
import { Navigate, Route, Routes } from 'react-router-dom'
import type { UserRole } from './api'
import { useAuth } from './auth'
import { Spinner } from './components/ui'
import AdminPage from './pages/admin/AdminPage'
import ApprovalsPage from './pages/ApprovalsPage'
import AnalysisInboxPage from './pages/AnalysisInboxPage'
import AuditPage from './pages/AuditPage'
import OpticTemplatesPage from './pages/OpticTemplatesPage'
import GradingPage from './pages/GradingPage'
import FacultyAdminPage from './pages/FacultyAdminPage'
import TermSetupPage from './pages/TermSetupPage'
import CoursePage from './pages/CoursePage'
import AssistantsPage from './pages/AssistantsPage'
import DashboardPage from './pages/DashboardPage'
import DepartmentCoursesPage from './pages/DepartmentCoursesPage'
import LoginPage from './pages/LoginPage'
import OverviewPage from './pages/OverviewPage'
import MudekPage from './pages/MudekPage'
import { ChangePasswordPage, ResetPasswordPage } from './pages/PasswordPages'
import PanelSelectPage from './pages/PanelSelectPage'
import PrivacyPage from './pages/PrivacyPage'
import ReportPage from './pages/ReportPage'
import TermPage from './pages/TermPage'
import TrashPage from './pages/TrashPage'
import ExamWizard from './pages/wizard/ExamWizard'

function Protected({ children, roles }: { children: ReactNode; roles?: UserRole[] }) {
  const { user, loading } = useAuth()
  if (loading) return <Spinner />
  if (!user) return <Navigate to="/giris" replace />
  if (user.mustChangePassword) return <ChangePasswordPage />
  if (roles && !roles.includes(user.role)) return <Navigate to="/" replace />
  return children
}

/** Rolün açılış sayfası: admin paneli, dekan/bölüm başkanı genel bakış, öğretim elemanı ders panosu. */
function Home() {
  const { user } = useAuth()
  if (user?.role === 'Admin') return <Navigate to="/yonetim" replace />
  if (user?.role === 'Dean' || user?.role === 'DepartmentHead') return <Navigate to="/genel-bakis" replace />
  return <DashboardPage />
}

export default function App() {
  return (
    <Routes>
      <Route path="/giris" element={<LoginPage />} />
      <Route path="/sifre-sifirla" element={<ResetPasswordPage />} />
      <Route path="/aydinlatma-metni" element={<PrivacyPage />} />
      <Route path="/" element={<Protected><Home /></Protected>} />
      <Route path="/panel-sec" element={<Protected><PanelSelectPage /></Protected>} />
      <Route path="/genel-bakis" element={<Protected roles={['Dean', 'DepartmentHead', 'Admin']}><OverviewPage /></Protected>} />
      <Route path="/mudek" element={<Protected roles={['DepartmentHead', 'Admin']}><MudekPage /></Protected>} />
      <Route path="/bolum-dersleri" element={<Protected roles={['DepartmentHead', 'Admin']}><DepartmentCoursesPage /></Protected>} />
      <Route path="/analiz-durumu" element={<Protected roles={['DepartmentHead', 'Admin']}><AnalysisInboxPage /></Protected>} />
      <Route path="/sifre-talepleri" element={<Protected roles={['DepartmentHead', 'Admin']}><ApprovalsPage /></Protected>} />
      <Route path="/fakulte-yonetimi" element={<Protected roles={['Dean']}><FacultyAdminPage /></Protected>} />
      <Route path="/donem-kurulumu/:year/:season" element={<Protected roles={['Dean', 'Admin']}><TermSetupPage /></Protected>} />
      <Route path="/notlandirma" element={<Protected roles={['Dean', 'Admin']}><GradingPage /></Protected>} />
      <Route path="/optik-formlar" element={<Protected roles={['Dean', 'Admin']}><OpticTemplatesPage /></Protected>} />
      <Route path="/islem-kayitlari" element={<Protected roles={['Admin', 'Dean', 'DepartmentHead']}><AuditPage /></Protected>} />
      <Route path="/dersler/:courseId" element={<Protected roles={['Instructor', 'Dean', 'Admin']}><CoursePage /></Protected>} />
      <Route path="/dersler/:courseId/yardimcilar" element={<Protected roles={['Instructor', 'Dean', 'Admin']}><AssistantsPage /></Protected>} />
      <Route path="/dersler/:courseId/donem" element={<Protected roles={['Instructor', 'Dean', 'Admin']}><TermPage /></Protected>} />
      <Route path="/sinavlar/:examId/giris" element={<Protected roles={['Instructor']}><ExamWizard /></Protected>} />
      <Route path="/sinavlar/:examId/rapor" element={<Protected><ReportPage /></Protected>} />
      <Route path="/cop-kutusu" element={<Protected roles={['Instructor']}><TrashPage /></Protected>} />
      <Route path="/yonetim" element={<Protected roles={['Admin']}><AdminPage /></Protected>} />
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  )
}
