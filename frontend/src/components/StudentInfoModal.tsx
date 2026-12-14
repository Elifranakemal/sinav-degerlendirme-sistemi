import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { api } from '../api'
import { Alert, Button, Input, Modal, errorMessage } from './ui'

/** Yanlış yazılan numara, ad ve optik harfini (kitapçık) düzeltir. Kitapçık yalnız optikten gelen öğrencide değişir; puanı yeniden hesaplanır. */
export function StudentInfoModal({
  examId,
  student,
  booklets,
  reason,
  onClose,
}: {
  examId: number
  student: { id: number; studentNo: string; fullName: string; booklet: string; inOptic: boolean }
  booklets: string[]
  reason?: string
  onClose: () => void
}) {
  const qc = useQueryClient()
  const [no, setNo] = useState(student.studentNo)
  const [name, setName] = useState(student.fullName)
  const [booklet, setBooklet] = useState(student.booklet)
  const save = useMutation({
    mutationFn: () => api.put(`/exams/${examId}/students/${student.id}/info`, { studentNo: no, fullName: name, booklet: student.inOptic ? booklet : null, reason }),
    onSuccess: async () => {
      await Promise.all([qc.invalidateQueries({ queryKey: ['matching', examId] }), qc.invalidateQueries({ queryKey: ['students', examId] })])
      onClose()
    },
  })
  return (
    <Modal title="Öğrenci bilgisini düzelt" subtitle="Numara, ad ve optik harfi sonradan düzeltilebilir; değişiklik işlem kaydına yazılır." onClose={onClose}>
      <form
        className="space-y-3"
        onSubmit={(e) => {
          e.preventDefault()
          save.mutate()
        }}
      >
        <Input label="Öğrenci No" value={no} onChange={(e) => setNo(e.target.value)} maxLength={20} autoFocus />
        <Input label="Ad Soyad" value={name} onChange={(e) => setName(e.target.value)} maxLength={200} />
        {student.inOptic && booklets.length > 0 && (
          <label className="block text-sm">
            <span className="mb-1 block font-semibold">Kitapçık (optik harfi)</span>
            <select value={booklet} onChange={(e) => setBooklet(e.target.value)} className="rounded-lg border border-gray-200 bg-white px-3 py-2">
              {!booklets.includes(booklet) && <option value={booklet}>{booklet || '—'}</option>}
              {booklets.map((b) => <option key={b} value={b}>{b}</option>)}
            </select>
            <span className="mt-1 block text-xs text-gray-500">Harf değişirse öğrenci o kitapçığın anahtarıyla yeniden puanlanır.</span>
          </label>
        )}
        {save.isError && <Alert kind="error">{errorMessage(save.error)}</Alert>}
        <Button type="submit" className="w-full" loading={save.isPending} disabled={!no.trim() || !name.trim()}>
          Kaydet
        </Button>
      </form>
    </Modal>
  )
}
