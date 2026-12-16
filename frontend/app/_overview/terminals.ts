import { refusalText } from './refusal'
// The terminals Switchboard started (GET /api/terminals, docs/contracts/terminal-socket.md).

export interface OwnedTerminal {
  id: string
  agent: 'claudeCode' | 'codex'
  projectDirectory: string
  startedAt: string
  /** The session the terminal runs, when known, so its card can open it. */
  sessionId?: string | null
}

/** The terminals Switchboard started; none when the list cannot be read. */
export async function loadTerminals(): Promise<OwnedTerminal[]> {
  return (await readTerminals()) ?? []
}

/** The terminals, or null when they could not be read: an empty list then says nothing about which ended. */
export async function readTerminals(): Promise<OwnedTerminal[] | null> {
  try {
    const response = await fetch('/api/terminals', { credentials: 'same-origin' })
    return response.ok ? ((await response.json()) as OwnedTerminal[]) : null
  } catch {
    return null
  }
}

export type AgentKind = OwnedTerminal['agent']

/** Starts the agent in the folder (PRD CTL-01): the new terminal, or why it did not start. */
export function startTerminal(agent: AgentKind, projectDirectory: string): Promise<{ terminal: OwnedTerminal } | { error: string }> {
  return start({ agent, projectDirectory })
}

/** Continues a session Switchboard shows in a new terminal of its own (Simon's review, point 3). */
export function resumeSession(sessionId: string): Promise<{ terminal: OwnedTerminal } | { error: string }> {
  return start({ resume: sessionId })
}

async function start(body: object): Promise<{ terminal: OwnedTerminal } | { error: string }> {
  try {
    const response = await fetch('/api/terminals', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
      credentials: 'same-origin',
    })
    return response.ok ? { terminal: (await response.json()) as OwnedTerminal } : { error: await reason(response, 'start the agent') }
  } catch {
    return { error: 'Could not reach Switchboard.' }
  }
}

/** Stops the terminal and its agent (PRD CTL-03; the page asks first). Null once it is gone, otherwise why not. */
export async function stopTerminal(id: string): Promise<string | null> {
  try {
    const response = await fetch(`/api/terminals/${encodeURIComponent(id)}`, { method: 'DELETE', credentials: 'same-origin' })
    return response.ok || response.status === 404 ? null : await reason(response, 'stop the agent')
  } catch {
    return 'Could not reach Switchboard.'
  }
}

/** The reason in Switchboard's error answer, or a plain sentence for its status when it gave none. */
async function reason(response: Response, action: string): Promise<string> {
  try {
    const body = (await response.json()) as { error?: unknown }
    if (typeof body.error === 'string') return body.error
  } catch {
    // No JSON reason: fall back to the status.
  }
  return refusalText(response.status, action)
}

/**
 * The folders inside the home folder that complete what is typed, as Tab does in a shell (Simon, 2026-12-10), or null
 * when Switchboard refused or did not answer in time, so the page can say so rather than do nothing.
 */
export async function completeFolder(path: string): Promise<string[] | null> {
  // An answer later than this is no use to Tab, which must move on rather than wait (Codex review of #136).
  const controller = new AbortController()
  const timeout = setTimeout(() => controller.abort(), CompletionTimeoutMs)
  try {
    const response = await fetch(`/api/folders?path=${encodeURIComponent(path)}`, { credentials: 'same-origin', signal: controller.signal })
    if (!response.ok) return null
    const body = (await response.json()) as { folders?: unknown }
    return Array.isArray(body.folders) ? body.folders.filter((f): f is string => typeof f === 'string') : null
  } catch {
    return null // Not reachable, or too slow.
  } finally {
    clearTimeout(timeout)
  }
}

const CompletionTimeoutMs = 2000

/** Requests a stop for one shell; a later session update confirms that it ended. */
export async function stopBackgroundShell(terminalId: string, shellId: string): Promise<string | null> {
  try {
    const response = await fetch(`/api/terminals/${encodeURIComponent(terminalId)}/shells/${encodeURIComponent(shellId)}/stop`, { method: 'POST', credentials: 'same-origin' })
    return response.ok ? null : await reason(response, 'stop the shell')
  } catch {
    return 'Could not reach Switchboard. Check the shell before trying again.'
  }
}
