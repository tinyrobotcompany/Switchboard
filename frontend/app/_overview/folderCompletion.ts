'use client'

import { useRef, useState, type KeyboardEvent } from 'react'
import { completeFolder } from './terminals'

/**
 * Tab in a folder field completes the folder as a shell does and never leaves the field (Simon, 2026-12-11): with
 * nothing to complete it says so. Shift+Tab still goes back, so the field is no keyboard trap. Shared by New agent
 * and the Plan tab's start form.
 */
export function useFolderCompletion(folder: string, setFolder: (folder: string) => void) {
  const [matches, setMatches] = useState<string[]>([])
  const [hint, setHint] = useState<string | null>(null)
  const asking = useRef(false)

  async function complete(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key !== 'Tab' || event.shiftKey) return
    event.preventDefault()
    if (folder === '' || asking.current) return // Nothing typed yet, or the first Tab is still being answered.
    const field = event.currentTarget
    const typed = folder
    asking.current = true
    const found = await completeFolder(typed).finally(() => {
      asking.current = false
    })
    // Typed on, or moved on, meanwhile: an answer for older text changes nothing (Codex review of #136).
    if (field.value !== typed || document.activeElement !== field) return
    if (found === null || found.length === 0) {
      setMatches([])
      setHint(found === null ? 'Could not read the folders. If Switchboard restarted, use the tab it opened.' : 'No folder matches.')
      return
    }

    setHint(null)
    const shared = found.length === 1 ? `${found[0]}/` : sharedStart(found)
    setFolder(shared.length > folder.length ? shared : folder)
    setMatches(found.length > 1 ? found : [])
  }

  /** Typing or choosing a folder ends the last completion. */
  function reset() {
    setMatches([])
    setHint(null)
  }

  function choose(path: string) {
    setFolder(path)
    reset()
  }

  return { complete, choose, reset, matches, hint }
}

/** The longest start the paths share, so Tab completes as far as they agree. */
export function sharedStart(paths: string[]): string {
  return paths.reduce((shared, path) => {
    let i = 0
    while (i < shared.length && i < path.length && shared[i] === path[i]) i++
    return shared.slice(0, i)
  })
}

/** A completed folder ends in a slash to go on typing; the folder itself is used without it. */
export function withoutEndSlash(path: string): string {
  return path.length > 1 ? path.replace(/\/+$/, '') : path
}
