// The parts of the session snapshot the overview reads (docs/contracts/session-model.md).

export type AttentionKind =
  | 'permissionPrompt'
  | 'workflowLaunchPrompt'
  | 'questionToSimon'
  | 'largeWorkflowWarning'
  | 'error'
  | 'finished'

export interface Attention {
  kind: AttentionKind
  detail: string | null
}

export interface TokenUsage {
  input: number
  output: number
  cacheRead: number
  cacheCreation: number
  reasoning: number
  total: number
}

export interface SubAgentSnapshot {
  id: string
  description: string | null
  agentType: string | null
  model: string | null
  workflowRunId: string | null
  workflowPhase: string | null
  workflowName: string | null
  startedAt: string | null
  lastActivityAt: string | null
  tokens: TokenUsage
  currentTool: { name: string; summary: string } | null
  lastMessage: { role: 'user' | 'assistant'; text: string } | null
  attention: Attention | null
  finished: boolean
}

/** A return-format report, field by field and word for word (issue #33); partial when it lacks fields. */
export interface Report {
  /** The sub-agent that wrote it; null for the session itself. */
  agentId: string | null
  timestamp: string | null
  fields: { name: string; value: string }[]
  partial: boolean
}

export interface BackgroundShell { id: string; command: string }

export interface SessionSnapshot {
  backgroundShells?: BackgroundShell[]
  id: string
  kind: 'claudeCode' | 'codex'
  title: string | null
  projectDirectory: string | null
  worktreePath: string | null
  gitBranch: string | null
  model: string | null
  startedAt: string | null
  lastActivityAt: string | null
  totalTokens: TokenUsage
  currentTool: { name: string; summary: string } | null
  lastMessage: { role: 'user' | 'assistant'; text: string } | null
  attention: Attention | null
  needsAttention: boolean
  /** What the screen of an agent Switchboard runs shows it is doing, background work included (ADR-0008). */
  screenActivity?: string | null
  agents: SubAgentSnapshot[]
  /** Its agents' return-format reports, oldest first (issue #33). */
  reports?: Report[]
}
