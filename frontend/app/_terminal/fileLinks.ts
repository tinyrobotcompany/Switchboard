import { useCallback, useSyncExternalStore } from 'react'

/**
 * File paths an agent prints in its terminal, opened in the editor each user chooses (issue #156; Simon, 2026-12-13).
 * Files are opened through the editors' own links, so the server launches nothing.
 */

export const Editors = [
  { id: 'none', name: "Don't open" },
  { id: 'vscode', name: 'VS Code' },
  { id: 'cursor', name: 'Cursor' },
  { id: 'zed', name: 'Zed' },
  { id: 'idea', name: 'IntelliJ IDEA' },
] as const

export type EditorId = (typeof Editors)[number]['id']

export interface FoundPath {
  /** The path as printed, without its line and column. */
  path: string
  line?: number
  column?: number
  /** Where the link starts and ends in the line's text, and what it covers: the path with its line and column. */
  start: number
  end: number
  text: string
}

// A path is not part of a longer word, address or path; its last name has an extension that starts with a letter, so
// version numbers and figures are not paths. It may end in :line or :line:column.
const PathPattern =
  /(?<![\w./~:@+-])((?:~\/|\.{1,2}\/|\/)?(?:[\w.@+-]+\/)*[\w@+-][\w.@+-]*\.[A-Za-z][A-Za-z0-9]{0,9})(?::(\d+)(?::(\d+))?)?(?![\w/])/g

/**
 * The file paths in one line of a terminal. A bare name (README.md) counts only with a line number, so ordinary words
 * with a dot stay plain text.
 */
export function filePathsIn(text: string): FoundPath[] {
  const found: FoundPath[] = []
  for (const match of text.matchAll(PathPattern)) {
    const [whole, path, line, column] = match
    if (!path.includes('/') && line === undefined) continue
    found.push({
      path,
      line: line === undefined ? undefined : Number(line),
      column: column === undefined ? undefined : Number(column),
      start: match.index,
      end: match.index + whole.length,
      text: whole,
    })
  }
  return found
}

/**
 * The full path a printed path points to: a relative one is in the agent's folder, and ~ is the home folder that folder
 * is in. Null when ~ cannot be told.
 */
export function resolvePath(path: string, folder: string): string | null {
  let full: string
  if (path.startsWith('/')) full = path
  else if (path.startsWith('~/')) {
    const home = /^\/(?:Users|home)\/[^/]+/.exec(folder)?.[0]
    if (!home) return null
    full = `${home}/${path.slice(2)}`
  } else full = `${folder}/${path}`

  const names: string[] = []
  for (const name of full.split('/')) {
    if (name === '' || name === '.') continue
    if (name === '..') names.pop()
    else names.push(name)
  }
  return `/${names.join('/')}`
}

/** The link that opens a file in an editor, at its line and column when known; null for Don't open. */
export function editorLink(editor: EditorId, file: string, line?: number, column?: number): string | null {
  const at = line === undefined ? '' : `:${line}${column === undefined ? '' : `:${column}`}`
  const encoded = file.split('/').map(encodeURIComponent).join('/')
  switch (editor) {
    case 'vscode':
    case 'cursor':
    case 'zed':
      return `${editor}://file${encoded}${at}`
    case 'idea':
      return `idea://open?file=${encodeURIComponent(file)}${line === undefined ? '' : `&line=${line}`}`
    default:
      return null
  }
}

/** The stored choice; none until chosen, and for anything unreadable. */
export function readEditor(stored: string | null): EditorId {
  try {
    const value: unknown = stored === null ? null : JSON.parse(stored)
    return Editors.find((editor) => editor.id === value)?.id ?? 'none'
  } catch {
    return 'none'
  }
}

const StorageKey = 'switchboard.editor'
const listeners = new Set<() => void>()
let current: EditorId | null = null

function snapshot(): EditorId {
  if (current) return current
  try {
    current = readEditor(localStorage.getItem(StorageKey))
  } catch {
    current = 'none'
  }
  return current
}

function subscribe(listener: () => void) {
  listeners.add(listener)
  const otherTab = (event: StorageEvent) => {
    if (event.key !== StorageKey && event.key !== null) return
    current = null
    listener()
  }
  window.addEventListener('storage', otherTab)
  return () => {
    listeners.delete(listener)
    window.removeEventListener('storage', otherTab)
  }
}

/** The editor file paths open in, kept in this browser for every terminal. */
export function useEditor(): [EditorId, (editor: EditorId) => void] {
  const editor = useSyncExternalStore(subscribe, snapshot, () => 'none' as const)
  const choose = useCallback((next: EditorId) => {
    current = next
    try {
      localStorage.setItem(StorageKey, JSON.stringify(next))
    } catch {
      // Storage full or blocked: it still applies until the page reloads.
    }
    listeners.forEach((listener) => listener())
  }, [])
  return [editor, choose]
}

/** The chosen editor, read outside React, as the terminal does when a path is clicked. */
export function chosenEditor(): EditorId {
  return snapshot()
}

/** For tests: forget the choice read, as a reload does. */
export function forgetEditor() {
  current = null
}
