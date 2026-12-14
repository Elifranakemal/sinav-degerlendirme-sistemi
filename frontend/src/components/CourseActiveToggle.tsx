import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { api, type Course } from '../api'
import { Alert, Button, Modal, errorMessage } from './ui'

/** Dersi aktif/pasif yapar (bölüm başkanı, admin ya da dersin öğretim elemanı); gerekçe zorunludur ve işlem kayıtlarına yazılır. */
export function CourseActiveToggle({ course, compact = false }: { course: Course; compact?: boolean }) {
  const qc = useQueryClient()
  const [open, setOpen] = useState(false)
  const [reason, setReason] = useState('')
  const next = !course.active
  const save = useMutation({
    mutationFn: () => api.put(`/courses/${course.id}/active`, { active: next, reason: reason.trim() }),
    onSuccess: () => {
      setOpen(false)
      setReason('')
      qc.invalidateQueries({ queryKey: ['courses'] })
      qc.invalidateQueries({ queryKey: ['course'] })
    },
  })
  return (
    <>
      <Button variant="secondary" className={compact ? 'px-2 py-1 text-xs' : ''} onClick={() => setOpen(true)}>
        {next ? 'Aktife Al' : 'Pasife Al'}
      </Button>
      {open && (
        <Modal
          title={`${course.code} ${course.name} — ${next ? 'aktife al' : 'pasife al'}`}
          subtitle={next ? 'Ders yeniden sınav girişine açılır.' : 'Pasif derse sınav girilmez; genel bakış ve analizlere girmez. Mevcut sınavlar silinmez.'}
          onClose={() => setOpen(false)}
        >
          <textarea
            value={reason}
            onChange={(e) => setReason(e.target.value)}
            maxLength={500}
            rows={3}
            autoFocus
            placeholder="Gerekçe (zorunlu) — işlem kayıtlarına yazılır"
            aria-label="Gerekçe"
            className="w-full rounded-lg border border-gray-200 bg-white px-3 py-2 text-sm"
          />
          <div className="mt-4 flex justify-end gap-2">
            <Button variant="secondary" onClick={() => setOpen(false)}>Vazgeç</Button>
            <Button disabled={!reason.trim()} loading={save.isPending} onClick={() => save.mutate()}>{next ? 'Aktife Al' : 'Pasife Al'}</Button>
          </div>
          {save.isError && <div className="mt-3"><Alert kind="error">{errorMessage(save.error)}</Alert></div>}
        </Modal>
      )}
    </>
  )
}

/** Ders durumu rozeti. */
export function ActiveBadge({ active }: { active: boolean }) {
  return active
    ? <span className="rounded-full bg-green-100 px-2 py-0.5 text-xs text-green-700">Aktif</span>
    : <span className="rounded-full bg-gray-200 px-2 py-0.5 text-xs text-gray-700">Pasif</span>
}
