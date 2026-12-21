'use client'

import { useRef, useState, type FormEvent } from 'react'
import { FolderField } from './FolderField'
import { startPlan } from './api'
import { checkStart, newFolderOf, type StartFormErrors, type StartFormValues } from './startForm'

const field = 'rounded-lg border border-line bg-bg px-3 py-2 text-text aria-[invalid=true]:border-attn'

/**
 * Starts a plan (PIX-01): the idea, an existing folder or a new project, and the planner. A new project needs no GitHub
 * repository; naming one is optional (Simon, #197). What Switchboard would refuse is refused here first; its own
 * refusal is shown beside Start.
 */
export function StartPlan({ folderExample, folders, onStarted, onCancel }: { folderExample?: string; folders: string[]; onStarted: () => void; onCancel: () => void }) {
  const [values, setValues] = useState<StartFormValues>({ idea: '', repository: 'existing', folder: '', parent: '', folderName: '', name: '', agent: 'claudeCode' })
  const [errors, setErrors] = useState<StartFormErrors>({})
  const [refusal, setRefusal] = useState<string | null>(null)
  const [starting, setStarting] = useState(false)
  const busy = useRef(false) // A second click before the first is answered starts nothing (PIX-09).
  const set = (change: Partial<StartFormValues>) => setValues((current) => ({ ...current, ...change }))
  const created = newFolderOf(values)

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy.current) return
    const checked = checkStart(values)
    setRefusal(null)
    if ('errors' in checked) {
      setErrors(checked.errors)
      const first = (['idea', 'folder', 'parent', 'folderName', 'name'] as const).find((key) => checked.errors[key])
      event.currentTarget.querySelector<HTMLElement>(`[name="${first}"]`)?.focus()
      return
    }

    setErrors({})
    busy.current = true
    setStarting(true)
    const result = await startPlan(checked.request)
    busy.current = false
    setStarting(false)
    if ('error' in result) setRefusal(result.error)
    else onStarted()
  }

  return (
    <form aria-labelledby="start-plan" noValidate onSubmit={submit} className="flex flex-col gap-4 rounded-xl border border-line bg-surface p-5">
      <h3 id="start-plan" className="m-0 text-[15px] font-semibold">Start a plan</h3>

      <div className="flex flex-col gap-2">
        <label htmlFor="plan-idea" className="text-[13px] text-muted">Your idea</label>
        <textarea id="plan-idea" name="idea" rows={3} autoFocus value={values.idea} onChange={(e) => set({ idea: e.target.value })}
          aria-invalid={errors.idea ? true : undefined} aria-describedby={errors.idea ? 'plan-idea-error plan-idea-hint' : 'plan-idea-hint'}
          className={`${field} resize-y`} />
        {errors.idea && <p id="plan-idea-error" className="m-0 text-[13px] text-attn">{errors.idea}</p>}
        <p id="plan-idea-hint" className="m-0 text-xs text-muted">Example: An app that reminds me to water my plants. The planner confirms it understood before asking its questions.</p>
      </div>

      <fieldset className="m-0 flex flex-col gap-2 border-0 p-0">
        <legend className="mb-2 text-[13px] text-muted">Repository</legend>
        <div className="flex gap-5">
          <label className="flex items-center gap-2">
            <input type="radio" name="repository" checked={values.repository === 'existing'} onChange={() => set({ repository: 'existing' })} />
            Existing folder
          </label>
          <label className="flex items-center gap-2">
            <input type="radio" name="repository" checked={values.repository === 'new'} onChange={() => set({ repository: 'new' })} />
            New project
          </label>
        </div>
        {values.repository === 'existing' ? (
          <>
            <FolderField key="folder" name="folder" label="Folder" example={folderExample} value={values.folder}
              error={errors.folder} onChange={value => set({ folder: value })} />
            {folders.length > 0 && (
              <div className="flex flex-wrap gap-2">
                {folders.map((path) => (
                  <button key={path} type="button" onClick={() => set({ folder: path })}
                    className={`rounded-md border px-2 py-1 font-mono text-xs ${values.folder === path ? 'border-accent text-accent' : 'border-line text-muted'}`}>
                    {path}
                  </button>
                ))}
              </div>
            )}
          </>
        ) : (
          <>
            <FolderField key="parent" name="parent" label="Create it in" example={folderExample} value={values.parent}
              error={errors.parent} onChange={value => set({ parent: value })} />
            <label htmlFor="plan-folder-name" className="text-[13px] text-muted">Folder name</label>
            <input id="plan-folder-name" name="folderName" type="text" value={values.folderName} onChange={(e) => set({ folderName: e.target.value })}
              aria-invalid={errors.folderName ? true : undefined} aria-describedby={errors.folderName ? 'plan-folder-name-error plan-folder-example' : 'plan-folder-example'}
              autoComplete="off" spellCheck={false} className={`${field} font-mono text-[13px]`} />
            <p id="plan-folder-example" className="m-0 text-xs text-muted">Example: plant-care</p>
            {errors.folderName && <p id="plan-folder-name-error" className="m-0 text-[13px] text-attn">{errors.folderName}</p>}
            <label htmlFor="plan-name" className="text-[13px] text-muted">GitHub repository (optional)</label>
            <input id="plan-name" name="name" type="text" value={values.name} onChange={(e) => set({ name: e.target.value })}
              aria-invalid={errors.name ? true : undefined} aria-describedby={errors.name ? 'plan-name-error plan-name-hint' : 'plan-name-hint'}
              autoComplete="off" spellCheck={false} className={`${field} font-mono text-[13px]`} />
            {errors.name && <p id="plan-name-error" className="m-0 text-[13px] text-attn">{errors.name}</p>}
            <p id="plan-name-hint" className="m-0 text-xs text-muted">Example: owner/name. The planner saves the name for later. Nothing is created on GitHub now.</p>
            {created && (
              <p className="m-0 text-xs text-muted">
                Switchboard creates <code className="font-mono text-text">{created}</code> and starts the planner there.
              </p>
            )}
          </>
        )}
      </fieldset>

      <fieldset className="m-0 flex gap-5 border-0 p-0">
        <legend className="mb-2 text-[13px] text-muted">Planner</legend>
        <label className="flex items-center gap-2">
          <input type="radio" name="agent" checked={values.agent === 'claudeCode'} onChange={() => set({ agent: 'claudeCode' })} />
          Claude Code
        </label>
        {/* The Codex planner comes in PL5 (PRD D-02). */}
        <label className="flex items-center gap-2 text-muted">
          <input type="radio" name="agent" disabled checked={false} onChange={() => {}} />
          Codex (later)
        </label>
      </fieldset>

      <div className="flex flex-wrap items-center justify-end gap-3">
        {refusal && <p role="alert" className="m-0 mr-auto text-attn">{refusal}</p>}
        <button type="button" onClick={onCancel} disabled={starting} className="rounded-lg border border-line px-3 py-1.5 text-[13px] disabled:opacity-50">
          Cancel
        </button>
        <button type="submit" disabled={starting} className="rounded-lg bg-accent px-3 py-1.5 text-[13px] font-semibold text-bg disabled:opacity-50">
          {starting ? 'Starting…' : 'Start'}
        </button>
      </div>
    </form>
  )
}
