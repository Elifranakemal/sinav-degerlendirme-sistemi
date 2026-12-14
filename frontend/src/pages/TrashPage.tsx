import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { RotateCcw, Trash2 } from 'lucide-react'
import { api } from '../api'
import { Layout } from '../components/Layout'
import { Alert, Button, Card, Spinner, errorMessage } from '../components/ui'

interface TrashItem {
  kind: 'Course' | 'Exam'
  id: number
  courseId: number
  title: string
  detail: string
  deletedAt: string
  purgeAt: string
}

const day = (s: string) => new Date(s).toLocaleDateString('tr-TR')

/** Silinen ders ve sınavlar: 30 gün içinde geri alınır, sonra kalıcı silinir. */
export default function TrashPage() {
  const qc = useQueryClient()
  const items = useQuery({ queryKey: ['trash'], queryFn: () => api.get<TrashItem[]>('/trash') })
  const restore = useMutation({
    mutationFn: (i: TrashItem) => api.post(`/trash/${i.kind === 'Course' ? 'courses' : 'exams'}/${i.id}/restore`),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['trash'] })
      qc.invalidateQueries({ queryKey: ['courses'] })
      qc.invalidateQueries({ queryKey: ['course'] })
    },
  })

  return (
    <Layout crumbs={[{ label: 'Çöp Kutusu' }]}>
      <Card title="Çöp Kutusu">
        <p className="-mt-2 mb-4 text-sm text-gray-600">
          Sildiğiniz ders ve sınavlar 30 gün burada kalır; geri alınca öğrenciler, puanlar ve eşleşmeler olduğu gibi döner. Süre dolunca kalıcı silinir.
        </p>
        {restore.isError && <Alert kind="error">{errorMessage(restore.error)}</Alert>}
        {!items.data ? (
          <Spinner />
        ) : items.data.length === 0 ? (
          <p className="flex items-center justify-center gap-2 py-10 text-sm text-gray-500">
            <Trash2 className="size-4" /> Çöp kutusu boş.
          </p>
        ) : (
          <table className="w-full text-sm">
            <thead className="text-left text-gray-500">
              <tr>
                <th className="py-2">Kayıt</th>
                <th>Tür</th>
                <th>Silindi</th>
                <th>Kalıcı silinme</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {items.data.map((i) => (
                <tr key={`${i.kind}-${i.id}`} className="border-t border-gray-100">
                  <td className="py-2">
                    <span className="font-semibold">{i.title}</span>
                    <span className="block text-xs text-gray-500">{i.detail}</span>
                  </td>
                  <td>{i.kind === 'Course' ? 'Ders' : 'Sınav'}</td>
                  <td>{day(i.deletedAt)}</td>
                  <td>{day(i.purgeAt)}</td>
                  <td className="text-right">
                    <Button variant="secondary" onClick={() => restore.mutate(i)} loading={restore.isPending && restore.variables === i}>
                      <RotateCcw className="size-4" /> Geri Al
                    </Button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </Card>
    </Layout>
  )
}
