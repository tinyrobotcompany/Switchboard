import { withoutEndSlash } from '../_overview/folderCompletion'
import { IdeaMaxLength, RepositoryNamePattern, type PlannerAgent, type StartPlanRequest } from './api'

// What the start form checks before posting (PIX-01), so a plan the schema or Switchboard would refuse is never asked
// for; where Switchboard has a sentence for it, the form uses the same one (#197 rules).

export interface StartFormValues {
  idea: string
  repository: 'existing' | 'new'
  folder: string
  /** The existing folder a new project is created in. */
  parent: string
  /** The new project's folder, created in `parent` (#197). */
  folderName: string
  /** Its GitHub repository as owner/name: optional, empty by default (Simon, #197). */
  name: string
  agent: PlannerAgent
}

export interface StartFormErrors {
  idea?: string
  folder?: string
  parent?: string
  folderName?: string
  name?: string
}

const FolderMaxLength = 1024 // plan-state.schema.json, repository.path.maxLength
const NameMaxLength = 200 // plan-state.schema.json, repository.name.maxLength
const FolderNameMaxBytes = 255 // NAME_MAX on macOS and Linux

export const GitHubNameError = 'Name the GitHub repository as owner/name, for example tinyrobotcompany/plant-care, or leave it empty.'

/** owner/name, where neither part is . or .. nor starts with "-", where a command would read an option (#197, B6). */
const isRepositoryName = (name: string) => RepositoryNamePattern.test(name)
  && name.split('/').every((part) => part !== '.' && part !== '..' && !part.startsWith('-'))

/** Why a new project's folder name cannot be used, or null. */
function folderNameError(name: string): string | null {
  if (name === '' || name === '.' || name === '..' || name.includes('/') || /[\u0000-\u001f\u007f]/.test(name)) return "Name the new project's folder, without /."
  if (name.startsWith('-')) return 'Choose a folder name that does not start with -.'
  if (new TextEncoder().encode(name).length > FolderNameMaxBytes) return 'Choose a shorter folder name: at most 255 bytes.'
  return null
}

/** The folder Switchboard creates for a new project: inside the chosen folder, under its folder name. */
export function newFolderOf(values: Pick<StartFormValues, 'parent' | 'folderName'>): string | null {
  const parent = withoutEndSlash(values.parent.trim())
  const name = values.folderName.trim()
  if (!parent.startsWith('/') || folderNameError(name) !== null) return null
  return `${parent === '/' ? '' : parent}/${name}`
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
  if (values.repository === 'new') {
    if (!withoutEndSlash(values.parent.trim()).startsWith('/') || values.parent.trim().length > FolderMaxLength) {
      errors.parent = 'Type the full path of the folder to create it in, starting with /.'
    } else if (created !== null && created.length > FolderMaxLength) {
      errors.parent = 'Choose a folder with a shorter path: at most 1,024 characters.'
    }
    const nameError = folderNameError(values.folderName.trim())
    if (nameError) errors.folderName = nameError
    if (name !== '' && (!isRepositoryName(name) || name.length > NameMaxLength)) errors.name = GitHubNameError
  }

  if (Object.keys(errors).length > 0) return { errors }
  const repository = values.repository === 'existing'
    ? { path: folder, name: null, isNew: false as const }
    : { path: created!, name: name === '' ? null : name, isNew: true as const }
  return { request: { idea, repository, agent: values.agent } }
}
