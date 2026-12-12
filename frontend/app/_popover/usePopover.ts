import { useEffect, useRef, useState } from 'react'

const Controls = 'input:checked:not(:disabled), input:not(:disabled), select:not(:disabled), button:not(:disabled)'

/**
 * A button that opens a panel, as keyboard and screen-reader users expect: opened, the focus moves to the panel's
 * chosen option or first control; Escape, wherever the focus is, closes it and gives the focus back to the button
 * (Codex review of #148); a click outside closes it.
 */
export function usePopover() {
  const [open, setOpen] = useState(false)
  const button = useRef<HTMLButtonElement>(null)
  const panel = useRef<HTMLDivElement>(null)

  useEffect(() => {
    if (!open) return
    ;(panel.current?.querySelector<HTMLElement>(Controls) ?? panel.current)?.focus()
    const outside = (event: PointerEvent) => {
      const target = event.target as Node
      if (!panel.current?.contains(target) && !button.current?.contains(target)) setOpen(false)
    }
    const escape = (event: KeyboardEvent) => {
      if (event.key !== 'Escape') return
      setOpen(false)
      button.current?.focus()
    }
    document.addEventListener('pointerdown', outside)
    document.addEventListener('keydown', escape)
    return () => {
      document.removeEventListener('pointerdown', outside)
      document.removeEventListener('keydown', escape)
    }
  }, [open])

  return { open, toggle: () => setOpen((now) => !now), button, panel }
}
