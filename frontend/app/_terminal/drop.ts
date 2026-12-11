/**
 * Images dropped on an agent's terminal (Simon, 2026-12-11; ADR-0004, decision of 2026-12-11). A native terminal types
 * a dropped file's path; a web page is never told where a dropped file lives, only what it holds. So each image is
 * sent to Switchboard, which keeps it and answers with its path, and the paths are pasted as a native terminal types
 * them. The agent (Claude Code) then attaches the images.
 */

const Unreachable = 'The image could not be sent to Switchboard. Is it still running?'

/** A path as macOS Terminal types a dropped file: each space, quote, bracket and backslash escaped. */
export function typedPath(path: string): string {
  return path.replace(/[\s\\'"()&;|<>$`!*?[\]{}#~]/g, (character) => `\\${character}`)
}

/**
 * Sends each file, then pastes the paths of those Switchboard kept, each followed by a space. Returns what went
 * wrong, to show Simon, or null when every image was given to the agent.
 */
export async function dropImages(
  files: readonly File[],
  send: (file: File) => Promise<Response>,
  paste: (text: string) => void,
): Promise<string | null> {
  // Every file is sent: Switchboard judges it by its bytes, as the type the browser gives can be empty or generic
  // depending on where the file was dragged from (Codex review of #143).
  const paths: string[] = []
  let problem: string | null = null
  for (const image of files) {
    try {
      const answer = await send(image)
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

/** Sends one image to Switchboard, with the page's session cookie; the browser adds Switchboard's own Origin. */
export function sendImage(file: File): Promise<Response> {
  return fetch('/api/drops', { method: 'POST', body: file, headers: { 'Content-Type': 'application/octet-stream' } })
}
