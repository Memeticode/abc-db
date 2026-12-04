import { useEffect, useId, useRef, type ReactNode } from 'react'
import { CloseIcon } from './icons'

interface DialogProps {
  title: string
  /** Called when the user closes the dialog, with the close button or the Escape key. */
  onClose: () => void
  /** `center` is a box in the middle of the window; `side` is a panel along its right edge. */
  placement?: 'center' | 'side'
  /** A wider box, for content such as SQL. */
  wide?: boolean
  children: ReactNode
}

/**
 * A modal dialog. While it is open the rest of the page cannot be used, and the keyboard
 * stays inside it. The content gives its own body and footer, with the classes
 * `dialog-body` and `dialog-footer`.
 */
export function Dialog({ title, onClose, placement = 'center', wide = false, children }: DialogProps) {
  const dialog = useRef<HTMLDialogElement>(null)
  const titleId = useId()

  useEffect(() => {
    if (dialog.current && !dialog.current.open) {
      dialog.current.showModal()
    }
  }, [])

  return (
    <dialog
      ref={dialog}
      className={`dialog ${placement}${wide ? ' wide' : ''}`}
      aria-labelledby={titleId}
      onClose={onClose}
    >
      <header className="dialog-header">
        <h2 id={titleId}>{title}</h2>
        <button type="button" className="icon-button" aria-label="Close" onClick={onClose}>
          <CloseIcon />
        </button>
      </header>
      {children}
    </dialog>
  )
}
