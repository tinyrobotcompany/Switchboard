// The update notice (Simon, 2026-12-09): the local server says whether a newer release exists. It asks GitHub at most
// once a day (ADR-0004 rule 8); the page only ever asks the local server.

/** installCommand: what an apt install runs to upgrade (ADR-0009, "Tell, don't run"), or null when running switchboard does it. */
export type Update = { current: string; latest: string; available: true; releaseUrl: string; installCommand: string | null }

/** The only command ever shown to copy. */
const AptCommand = 'sudo apt update && sudo apt upgrade switchboard'

const Releases = 'https://github.com/tinyrobotcompany/Switchboard/releases/tag/v'
const Version = /^\d+\.\d+\.\d+$/

/** A newer release to offer, or null: none, run from source, check turned off, or the answer cannot be read. */
export async function readUpdate(): Promise<Update | null> {
  try {
    const response = await fetch('/api/update', { credentials: 'same-origin' })
    if (!response.ok) return null
    const body = (await response.json()) as Partial<Record<keyof Update, unknown>> | null
    if (body === null || typeof body !== 'object' || body.available !== true) return null
    const { current, latest, releaseUrl, installCommand = null } = body
    if (typeof current !== 'string' || typeof latest !== 'string' || !Version.test(latest)) return null
    // Only Switchboard's own release page is ever linked.
    if (releaseUrl !== Releases + latest) return null
    if (installCommand !== null && installCommand !== AptCommand) return null
    return { current, latest, available: true, releaseUrl, installCommand }
  } catch {
    return null
  }
}
