// The terminals Switchboard started (GET /api/terminals, docs/contracts/terminal-socket.md).

export interface OwnedTerminal {
  id: string
  agent: 'claudeCode' | 'codex'
  projectDirectory: string
  startedAt: string
  exited: boolean
}

/** The terminals Switchboard started; none when the list cannot be read. */
export async function loadTerminals(): Promise<OwnedTerminal[]> {
  try {
    const response = await fetch('/api/terminals', { credentials: 'same-origin' })
    return response.ok ? ((await response.json()) as OwnedTerminal[]) : []
  } catch {
    return []
  }
}
