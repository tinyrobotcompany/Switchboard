// A session's recent conversation (issue #39; GET /api/sessions/{id}/messages, docs/contracts/session-model.md).

export interface RecentMessage {
  role: 'user' | 'assistant'
  text: string
  at: string | null
}

/** The session's last messages, oldest first; none when they cannot be read. */
export async function loadMessages(sessionId: string): Promise<RecentMessage[]> {
  try {
    const response = await fetch(`/api/sessions/${encodeURIComponent(sessionId)}/messages`, { credentials: 'same-origin' })
    return response.ok ? ((await response.json()) as RecentMessage[]) : []
  } catch {
    return []
  }
}
