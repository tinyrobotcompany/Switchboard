'use client'

import { useState } from 'react'
import { startTerminal, type AgentKind } from './terminals'

const agents: { kind: AgentKind; name: string }[] = [
  { kind: 'claudeCode', name: 'Claude Code' },
  { kind: 'codex', name: 'Codex' },
]

/** Starts Claude Code or Codex in a project folder (PRD CTL-01, SWB-062 #45), then opens its terminal in a new tab. */
export function NewAgent({ recentProjects, onStarted }: { recentProjects: string[]; onStarted: () => void }) {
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

function NewAgentDialog({ recentProjects, onClose, onStarted }: { recentProjects: string[]; onClose: () => void; onStarted: () => void }) {
  const [agent, setAgent] = useState<AgentKind>('claudeCode')
  const [folder, setFolder] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [starting, setStarting] = useState(false)

  async function start() {
    setStarting(true)
    setError(null)
    // The tab opens on the click itself, where the browser allows it, and is pointed at the terminal once it exists.
    const tab = window.open('', '_blank')
    const result = await startTerminal(agent, folder.trim())
    if ('error' in result) {
      tab?.close()
      setError(result.error)
      setStarting(false)
      return
    }

    const terminal = `/terminal.html?id=${encodeURIComponent(result.terminal.id)}`
    if (!tab) {
      window.location.assign(terminal) // The browser gave no new tab, so the terminal opens in this one.
      return
    }

    tab.location.href = terminal
    onStarted()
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
            onChange={(event) => setFolder(event.target.value)}
            placeholder="/Users/you/Projects/…"
            className="rounded-lg border border-line bg-bg px-3 py-2 font-mono text-[13px] text-text"
          />
        </label>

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
