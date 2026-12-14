import { useQuery } from '@tanstack/react-query'
import { useParams } from 'react-router-dom'
import { api, type CourseDetail } from '../api'
import { useAuth } from '../auth'
import { Assistants } from '../components/Assistants'
import { Layout } from '../components/Layout'
import { Alert, Spinner, errorMessage } from '../components/ui'

/** Yardımcı atama ders sayfasını kalabalıklaştırmasın diye ayrı sayfada. */
export default function AssistantsPage() {
  const { courseId } = useParams()
  const me = useAuth().user
  const detail = useQuery({ queryKey: ['course', courseId], queryFn: () => api.get<CourseDetail>(`/courses/${courseId}`) })
  if (detail.isError) return <Layout><Alert kind="error">{errorMessage(detail.error)}</Alert></Layout>
  if (!detail.data) return <Layout><Spinner /></Layout>
  const { course } = detail.data
  return (
    <Layout crumbs={[{ label: `${course.code} ${course.name}`, to: `/dersler/${course.id}` }, { label: 'Yardımcılar' }]}>
      <Assistants courseId={course.id} responsible={course.isResponsible} owner={me?.id === course.instructorId}
        coInstructor={course.coInstructorId === null ? null : { id: course.coInstructorId, name: course.coInstructorName }} />
    </Layout>
  )
}
