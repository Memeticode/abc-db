import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useId, useState, type FormEvent } from 'react'
import { queryKeys, removeRow, type Reference, type RowValues } from '../../api/references'
import { Dialog } from '../../components/Dialog'
import { ErrorNote } from '../../components/Feedback'
import { describeKey, keyOf } from './values'

interface RemoveRowDialogProps {
  reference: Reference
  row: RowValues
  onClose: () => void
}

/** Asks whether to remove one row, with a comment that is recorded with the removal. */
export function RemoveRowDialog({ reference, row, onClose }: RemoveRowDialogProps) {
  const queryClient = useQueryClient()
  const commentId = useId()
  const [comment, setComment] = useState('')
  const key = keyOf(reference, row)

  const remove = useMutation({
    mutationFn: () => removeRow(reference.id, key, comment),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: queryKeys.reference(reference.id) })
      onClose()
    },
  })

  const submit = (event: FormEvent) => {
    event.preventDefault()
    remove.mutate()
  }

  return (
    <Dialog title="Remove row" onClose={onClose}>
      <form className="dialog-form" onSubmit={submit}>
        <div className="dialog-body">
          <p>
            Remove the row <strong className="mono">{describeKey(key)}</strong>? The removal is kept in the
            history, and a row with the same key can be added again later.
          </p>
          <div className="field">
            <label htmlFor={commentId}>
              <span>Comment</span>
              <span className="field-kind">Optional</span>
            </label>
            <textarea
              id={commentId}
              rows={2}
              maxLength={2000}
              placeholder="Why the row is removed. It is kept in the history."
              value={comment}
              onChange={(event) => setComment(event.target.value)}
            />
          </div>
          {remove.isError && <ErrorNote error={remove.error} />}
        </div>
        <footer className="dialog-footer">
          <button type="button" className="button" onClick={onClose}>
            Cancel
          </button>
          <button type="submit" className="button danger solid" disabled={remove.isPending}>
            {remove.isPending ? 'Removing…' : 'Remove row'}
          </button>
        </footer>
      </form>
    </Dialog>
  )
}
