'use client'

import { useRef, useState, type KeyboardEvent } from 'react'
import { completeFolder, startTerminal, type AgentKind } from './terminals'

const agents: { kind: AgentKind; name: string }[] = [
  { kind: 'claudeCode', name: 'Claude Code' },
  { kind: 'codex', name: 'Codex' },
]

/** Starts Claude Code or Codex in a project folder (PRD CTL-01, SWB-062 #45); the page then shows its terminal. */
export function NewAgent({ recentProjects, onStarted }: { recentProjects: string[]; onStarted: (id: string) => void }) {
  const [open, setOpen] = useState(false)
  if (!open) {
    return (
      <button type="button" onClick={() => setOpen(true)} className="rounded-lg bg-accent px-3 py-1.5 text-[13px] font-semibold text-bg">
        New agent
      </button>
    )
  }

  return <NewAgentDialog recentProjects={recentProjects} onClose={() => setOpen(false)} onStarted={onStarted} />
}

function NewAgentDialog({ recentProjects, onClose, onStarted }: { recentProjects: string[]; onClose: () => void; onStarted: (id: string) => void }) {
  const [agent, setAgent] = useState<AgentKind>('claudeCode')
  const [folder, setFolder] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [starting, setStarting] = useState(false)
  const [matches, setMatches] = useState<string[]>([])
  const [hint, setHint] = useState<string | null>(null)
  const asking = useRef(false)

  /**
   * Tab completes the folder as a shell does and never leaves the field (Simon, 2026-12-11): with nothing to complete
   * it says so. Shift+Tab still goes back, so the field is no keyboard trap.
   */
  async function complete(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key !== 'Tab' || event.shiftKey) return
    event.preventDefault()
    if (folder === '' || asking.current) return // Nothing typed yet, or the first Tab is still being answered.
    const field = event.currentTarget
    const typed = folder
    asking.current = true
    const found = await completeFolder(typed).finally(() => {
      asking.current = false
    })
    // Typed on, or moved on, meanwhile: an answer for older text changes nothing (Codex review of #136).
    if (field.value !== typed || document.activeElement !== field) return
    if (found === null || found.length === 0) {
      setMatches([])
      setHint(found === null ? 'Could not read the folders. If Switchboard restarted, use the tab it opened.' : 'No folder matches.')
      return
    }

    setHint(null)

    const shared = found.length === 1 ? `${found[0]}/` : sharedStart(found)
    setFolder(shared.length > folder.length ? shared : folder)
    setMatches(found.length > 1 ? found : [])
  }

  function choose(path: string) {
    setFolder(path)
    setMatches([])
    setHint(null)
  }

  async function start() {
    setStarting(true)
    setError(null)
    const result = await startTerminal(agent, withoutEndSlash(folder.trim()))
    if ('error' in result) {
      setError(result.error)
      setStarting(false)
      return
    }

    onStarted(result.terminal.id)
    onClose()
  }

  return (
    <div className="fixed inset-0 z-10 flex items-start justify-center bg-black/60 px-4 pt-24">
      <div role="dialog" aria-modal="true" aria-labelledby="new-agent" className="flex w-full max-w-[560px] flex-col gap-4 rounded-xl border border-line bg-surface p-6">
        <h2 id="new-agent" className="m-0 text-lg font-bold">New agent</h2>

        <fieldset className="m-0 flex gap-5 border-0 p-0">
          <legend className="mb-2 text-[13px] text-muted">Agent</legend>
          {agents.map(({ kind, name }) => (
            <label key={kind} className="flex items-center gap-2">
              <input type="radio" name="agent" checked={agent === kind} onChange={() => setAgent(kind)} />
              {name}
            </label>
          ))}
        </fieldset>

        <label className="flex flex-col gap-2">
          <span className="text-[13px] text-muted">Project folder</span>
          <input
            type="text"
            value={folder}
            onChange={(event) => {
              setFolder(event.target.value)
              setMatches([])
              setHint(null)
            }}
            onKeyDown={complete}
            autoFocus
            autoComplete="off"
            spellCheck={false}
            placeholder="/Users/you/Projects/…"
            className="rounded-lg border border-line bg-bg px-3 py-2 font-mono text-[13px] text-text"
          />
        </label>

        {hint && <p role="status" className="m-0 -mt-2 text-[13px] text-muted">{hint}</p>}

        {matches.length > 0 && (
          <ul aria-label="Matching folders" className="m-0 -mt-2 flex max-h-48 list-none flex-col gap-0.5 overflow-y-auto rounded-lg border border-line p-1">
            {matches.map((path) => (
              <li key={path}>
                <button type="button" onClick={() => choose(`${path}/`)} className="w-full rounded-md px-2 py-1 text-left font-mono text-xs text-text hover:bg-raised">
                  {path}
                </button>
              </li>
            ))}
          </ul>
        )}

        {recentProjects.length > 0 && (
          <div className="flex flex-col gap-2">
            <span className="text-[13px] text-muted">Recent projects</span>
            <div className="flex flex-wrap gap-2">
              {recentProjects.map((path) => (
                <button
                  key={path}
                  type="button"
                  onClick={() => setFolder(path)}
                  className={`rounded-md border px-2 py-1 font-mono text-xs ${folder === path ? 'border-accent text-accent' : 'border-line text-muted'}`}
                >
                  {path}
                </button>
              ))}
            </div>
          </div>
        )}

        {error && <p role="alert" className="m-0 text-attn">{error}</p>}

        <div className="flex justify-end gap-2">
          {starting && <span className="self-center text-[13px] text-muted">Starting…</span>}
          {/* Once asked, Switchboard finishes the start, so it cannot be cancelled from here. */}
          <button type="button" onClick={onClose} disabled={starting} className="rounded-lg border border-line px-3 py-1.5 text-[13px] disabled:opacity-50">Cancel</button>
          <button
            type="button"
            onClick={start}
            disabled={starting || folder.trim() === ''}
            className="rounded-lg bg-accent px-3 py-1.5 text-[13px] font-semibold text-bg disabled:opacity-50"
          >
            Start
          </button>
        </div>
      </div>
    </div>
  )
}

/** The longest start the paths share, so Tab completes as far as they agree. */
function sharedStart(paths: string[]): string {
  return paths.reduce((shared, path) => {
    let i = 0
    while (i < shared.length && i < path.length && shared[i] === path[i]) i++
    return shared.slice(0, i)
  })
}

/** A completed folder ends in a slash to go on typing; the folder itself is started without it. */
function withoutEndSlash(path: string): string {
  return path.length > 1 ? path.replace(/\/+$/, '') : path
}

