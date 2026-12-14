/**
 * Files dropped on an agent's terminal (Simon: images on 2026-12-11, any file on 2026-12-14, issue #162; ADR-0004). A
 * native terminal types a dropped file's path; a web page is never told where a dropped file lives, only what it holds
 * and its name. So each file is sent to Switchboard with its name, Switchboard keeps it and answers with its path, and
 * the paths are pasted as a native terminal types them. The agent then reads the files.
 */

const Unreachable = 'The file could not be sent to Switchboard. Is it still running?'

/** A path as macOS Terminal types a dropped file: each space, quote, bracket and backslash escaped. */
export function typedPath(path: string): string {
  return path.replace(/[\s\\'"()&;|<>$`!*?[\]{}#~]/g, (character) => `\\${character}`)
}

/**
 * Sends each file, then pastes the paths of those Switchboard kept, each followed by a space. Returns what went
 * wrong, to show Simon, or null when every file was given to the agent.
 */
export async function dropFiles(
  files: readonly File[],
  send: (file: File) => Promise<Response>,
  paste: (text: string) => void,
): Promise<string | null> {
  // Every file is sent, whatever type the browser gives it: that type can be empty or generic depending on where the
  // file was dragged from (Codex review of #143), and Switchboard takes any file.
  const paths: string[] = []
  let problem: string | null = null
  for (const file of files) {
    try {
      const answer = await send(file)
      const body: { path?: unknown; error?: unknown } = await answer.json().catch(() => ({}))
      if (answer.ok && typeof body.path === 'string') paths.push(body.path)
      else problem = typeof body.error === 'string' ? body.error : Unreachable
    } catch {
      problem = Unreachable
    }
  }

  if (paths.length > 0) paste(paths.map((path) => `${typedPath(path)} `).join(''))
  return problem
}

/**
 * Sends one file to Switchboard with its own name, which Switchboard cleans and keeps it under; the page's session
 * cookie goes with it and the browser adds Switchboard's own Origin.
 */
export function sendFile(file: File): Promise<Response> {
  return fetch(`/api/drops?name=${encodeURIComponent(file.name)}`, {
    method: 'POST',
    body: file,
    headers: { 'Content-Type': 'application/octet-stream' },
  })
}
