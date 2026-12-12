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

export interface SessionSnapshot {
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
}
