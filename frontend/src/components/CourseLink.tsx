import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'
import { useAuth } from '../auth'

/** Ders sayfası bağlantısı; bölüm başkanı öğretim elemanlarının ders sayfalarına girmez, yalnız metin görür. */
export function CourseLink({ id, className, children }: { id: number; className?: string; children: ReactNode }) {
  if (useAuth().user?.role === 'DepartmentHead') return <span className={className}>{children}</span>
  return (
    <Link to={`/dersler/${id}`} className={className}>
      {children}
    </Link>
  )
}
