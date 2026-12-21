import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { completeFolder } from '../_overview/terminals'
import { sharedStart } from '../_overview/folderCompletion'

export function FolderField({ name, label, value, example, error, onChange }: {
  name: string; label: string; value: string; example?: string; error?: string; onChange: (path: string) => void
}) {
  const id = 'plan-' + name
  const input = useRef<HTMLInputElement>(null)
  const request = useRef<symbol | null>(null)
  const advance = useRef(false)
  const [matches, setMatches] = useState<string[]>([])
  const [active, setActive] = useState(-1)
  const [hint, setHint] = useState('')

  function dismiss() {
    request.current = null
    advance.current = false
    setActive(-1)
    setMatches([])
    setHint('')
  }

  useEffect(() => {
    function outside(event: PointerEvent) {
      if (!input.current?.parentElement?.contains(event.target as Node)) dismiss()
    }
    document.addEventListener('pointerdown', outside)
    return () => {
      document.removeEventListener('pointerdown', outside)
      request.current = null
    }
  }, [])

  function choose(path: string) {
    dismiss()
    onChange(path + '/')
    input.current?.focus()
  }

  async function keyDown(event: KeyboardEvent<HTMLInputElement>) {
    const key = event.key || event.code
    if (key === 'Escape') {
      event.preventDefault()
      event.stopPropagation()
      dismiss()
      advance.current = true
      return
    }
    if (matches.length && (key === 'ArrowDown' || key === 'ArrowUp')) {
      event.preventDefault()
      const next = key === 'ArrowDown' ? Math.min(active + 1, matches.length - 1) : active < 0 ? matches.length - 1 : Math.max(0, active - 1)
      setActive(next)
      document.getElementById(id + '-' + next)?.scrollIntoView?.({block:'nearest'})
      return
    }
    if (key === 'Enter' && (request.current || matches.length > 0)) {
      event.preventDefault()
      if (active >= 0) choose(matches[active])
      return
    }
    if (key !== 'Tab' || event.shiftKey || advance.current) return
    const path = value || example
    if (!path) return
    event.preventDefault()
    if (request.current) return
    dismiss()
    if (!value) onChange(path)
    const token = Symbol()
    request.current = token
    const found = await completeFolder(path)
    if (request.current !== token || input.current !== document.activeElement) return
    request.current = null
    if (!found?.length) {
      setHint(found ? 'No folder matches.' : 'Could not read the folders. Try again.')
    } else if (value && found.length === 1) {
      choose(found[0])
    } else {
      const prefix = sharedStart(found)
      if (value && prefix.length > value.length) onChange(prefix)
      setMatches(found)
    }
  }

  return <div className="flex flex-col gap-2">
    <label htmlFor={id} className="text-[13px] text-muted">{label}</label>
    <input ref={input} id={id} name={name} value={value} autoComplete="off" spellCheck={false}
      onKeyDown={keyDown} onBlur={dismiss} onChange={event => { dismiss(); onChange(event.target.value) }}
      aria-invalid={!!error} aria-describedby={id + '-hint' + (error ? ' ' + id + '-error' : '')}
      className="rounded-lg border border-line bg-bg px-3 py-2 font-mono text-[13px] text-text aria-[invalid=true]:border-attn" />
    <p id={id + '-hint'} className="m-0 text-xs text-muted">
      {example && <>Example: {example} · </>}Tab completes. ↑ and ↓ browse. Enter selects. Escape closes, then Tab moves on.
    </p>
    {error && <p id={id + '-error'} className="m-0 text-[13px] text-attn">{error}</p>}
    <span role="status" className={hint ? 'text-sm text-muted' : 'sr-only'}>{hint || matches[active]}</span>
    {matches.length > 0 && <ul aria-label="Matching folders" className="m-0 max-h-48 list-none overflow-y-auto rounded-lg border border-line p-1">
      {matches.map((path, i) => <li key={path}>
        <button id={id + '-' + i} type="button" tabIndex={-1} onMouseDown={e => e.preventDefault()}
          onClick={() => choose(path)} className={`w-full rounded-md px-2 py-1 text-left font-mono text-xs hover:bg-raised ${active === i ? 'bg-raised outline outline-accent' : ''}`}>
          {path}
        </button>
      </li>)}
    </ul>}
  </div>
}
