import { IdeaMaxLength, RepositoryNamePattern, type PlannerAgent, type StartPlanRequest } from './api'

// What the start form checks before posting (PIX-01), so a plan the schema would refuse is never asked for.

export interface StartFormValues {
  idea: string
  repository: 'existing' | 'new'
  folder: string
  name: string
  agent: PlannerAgent
}

export interface StartFormErrors {
  idea?: string
  folder?: string
  name?: string
}

const FolderMaxLength = 1024 // plan-state.schema.json, repository.path.maxLength
const NameMaxLength = 200 // plan-state.schema.json, repository.name.maxLength

/** The request to post, or what to fix first. */
export function checkStart(values: StartFormValues): { request: StartPlanRequest } | { errors: StartFormErrors } {
  const errors: StartFormErrors = {}
  const idea = values.idea.trim()
  if (idea === '') errors.idea = 'Type your idea first.'
  else if (idea.length > IdeaMaxLength) {
    errors.idea = `Keep the idea to ${IdeaMaxLength.toLocaleString('en-US')} characters; it has ${idea.length.toLocaleString('en-US')}.`
  }

  const folder = withoutEndSlash(values.folder.trim())
  const name = values.name.trim()
  if (values.repository === 'existing' && (!folder.startsWith('/') || folder.length > FolderMaxLength)) {
    errors.folder = 'Type the full path of the folder, starting with /.'
  }
  if (values.repository === 'new' && (!RepositoryNamePattern.test(name) || name.length > NameMaxLength)) {
    errors.name = 'Name the new repository as owner/name.'
  }

  if (Object.keys(errors).length > 0) return { errors }
  const repository = values.repository === 'existing'
    ? { path: folder, name: null, isNew: false as const }
    : { path: null, name, isNew: true as const }
  return { request: { idea, repository, agent: values.agent } }
}

/** A typed or completed folder may end in a slash; the folder itself is sent without it. */
function withoutEndSlash(path: string): string {
  return path.length > 1 ? path.replace(/\/+$/, '') : path
}
