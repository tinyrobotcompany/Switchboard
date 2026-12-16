import { withoutEndSlash } from '../_overview/folderCompletion'
import { IdeaMaxLength, RepositoryNamePattern, type PlannerAgent, type StartPlanRequest } from './api'

// What the start form checks before posting (PIX-01), so a plan the schema would refuse is never asked for.

export interface StartFormValues {
  idea: string
  repository: 'existing' | 'new'
  folder: string
  /** The existing folder a new repository is created in. */
  parent: string
  name: string
  agent: PlannerAgent
}

export interface StartFormErrors {
  idea?: string
  folder?: string
  parent?: string
  name?: string
}

const FolderMaxLength = 1024 // plan-state.schema.json, repository.path.maxLength
const NameMaxLength = 200 // plan-state.schema.json, repository.name.maxLength

/** owner/name, where neither part is . or .., as each names a folder too (#170 review). */
const isRepositoryName = (name: string) => RepositoryNamePattern.test(name) && name.split('/').every((part) => part !== '.' && part !== '..')

/** The folder Switchboard creates for a new repository: inside the chosen folder, named after the repository. */
export function newFolderOf(values: Pick<StartFormValues, 'parent' | 'name'>): string | null {
  const parent = withoutEndSlash(values.parent.trim())
  const name = values.name.trim()
  if (!parent.startsWith('/') || !isRepositoryName(name)) return null
  return `${parent === '/' ? '' : parent}/${name.slice(name.indexOf('/') + 1)}`
}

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
  const created = newFolderOf(values)
  if (values.repository === 'new' && (!withoutEndSlash(values.parent.trim()).startsWith('/') || values.parent.trim().length > FolderMaxLength)) {
    errors.parent = 'Type the full path of the folder to create it in, starting with /.'
  }
  if (values.repository === 'new' && !errors.parent && created !== null && created.length > FolderMaxLength) {
    errors.parent = 'Choose a folder with a shorter path: at most 1,024 characters.'
  }
  if (values.repository === 'new' && (!isRepositoryName(name) || name.length > NameMaxLength)) {
    errors.name = 'Name the new repository as owner/name.'
  }

  if (Object.keys(errors).length > 0) return { errors }
  const repository = values.repository === 'existing'
    ? { path: folder, name: null, isNew: false as const }
    : { path: created!, name, isNew: true as const }
  return { request: { idea, repository, agent: values.agent } }
}

