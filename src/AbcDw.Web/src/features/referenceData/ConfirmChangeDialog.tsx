import { useMutation, useQuery } from '@tanstack/react-query'
import { useId, useState, type FormEvent, type ReactNode } from 'react'
import type { Preview } from '../../api/references'
import { Dialog } from '../../components/Dialog'
import { ErrorNote, Loading } from '../../components/Feedback'

interface ConfirmChangeDialogProps {
  title: string
  /** What the change means for the user, in a sentence or two. */
  children: ReactNode
  confirmLabel: string
  /** True for a change that loses data, which is confirmed with a red button. */
  danger?: boolean
  /** Text the user must type before the change can be confirmed, for a change that loses a lot. */
  typeToConfirm?: string
  /** Asks the server what the change would do, without making it. */
  preview: () => Promise<Preview>
  /** Makes the change. */
  apply: () => Promise<unknown>
  onClose: () => void
  /** Called once the change has been made. */
  onDone: () => void
}

/**
 * Shows what a change to a reference's structure would do, step by step, before the user
 * decides to make it. The change can only be confirmed when the server says it would succeed.
 */
export function ConfirmChangeDialog({
  title,
  children,
  confirmLabel,
  danger = false,
  typeToConfirm,
  preview,
  apply,
  onClose,
  onDone,
}: ConfirmChangeDialogProps) {
  const dialogId = useId()
  const [typed, setTyped] = useState('')

  // Each dialog asks once, and its answer is not kept after it closes.
  const plan = useQuery({
    queryKey: ['preview', dialogId],
    queryFn: preview,
    gcTime: 0,
    staleTime: Infinity,
    retry: false,
    refetchOnWindowFocus: false,
  })
  const change = useMutation({ mutationFn: apply, onSuccess: onDone })

  const canConfirm =
    plan.data?.wouldSucceed === true && (typeToConfirm === undefined || typed === typeToConfirm) && !change.isPending

  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (canConfirm) {
      change.mutate()
    }
  }

  return (
    <Dialog title={title} onClose={onClose} wide>
      <form className="dialog-form" onSubmit={submit}>
        <div className="dialog-body">
          {children}

          {plan.isPending && <Loading label="Working out what this will do…" />}
          {plan.isError && <ErrorNote error={plan.error} onRetry={() => plan.refetch()} />}
          {plan.data && (
            <>
              {!plan.data.wouldSucceed && (
                <div className="note error" role="alert">
                  <p>This change cannot be made. {plan.data.failureReason}</p>
                </div>
              )}
              <h3>What this {plan.data.wouldSucceed ? 'will' : 'would'} do</h3>
              <ol className="steps">
                {plan.data.steps.map((step, index) => (
                  <li key={index}>{step.description}</li>
                ))}
              </ol>
              <details className="sql">
                <summary>Show the SQL</summary>
                <pre>{plan.data.steps.flatMap((step) => step.statements).join(';\n\n')}</pre>
              </details>
            </>
          )}

          {typeToConfirm !== undefined && plan.data?.wouldSucceed && (
            <div className="field">
              <label htmlFor={`${dialogId}-confirm`}>
                Type <strong className="mono">{typeToConfirm}</strong> to confirm
              </label>
              <input
                id={`${dialogId}-confirm`}
                type="text"
                className="mono"
                value={typed}
                autoComplete="off"
                spellCheck={false}
                onChange={(event) => setTyped(event.target.value)}
              />
            </div>
          )}

          {change.isError && <ErrorNote error={change.error} />}
        </div>

        <footer className="dialog-footer">
          <button type="button" className="button" onClick={onClose}>
            Cancel
          </button>
          <button type="submit" className={`button ${danger ? 'danger solid' : 'primary'}`} disabled={!canConfirm}>
            {change.isPending ? 'Working…' : confirmLabel}
          </button>
        </footer>
      </form>
    </Dialog>
  )
}
