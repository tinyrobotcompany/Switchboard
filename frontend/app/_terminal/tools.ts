import type { ThemeColors } from './appearance'

/**
 * Opens a web address an agent printed, in a new tab that cannot reach back to Switchboard (no opener, no referrer).
 * Only http and https: a javascript:, file: or data: address printed in a terminal is never followed.
 */
export function openLink(_event: MouseEvent, uri: string) {
  let address: URL
  try {
    address = new URL(uri)
  } catch {
    return
  }
  if (address.protocol !== 'http:' && address.protocol !== 'https:') return
  window.open(address.href === uri ? uri : address.href, '_blank', 'noopener,noreferrer')
}

/**
 * Whether a key opens the find bar: Cmd+F on a Mac; Ctrl+Shift+F elsewhere, as Linux terminals do, since Ctrl+F is
 * the shell's "forward one character".
 */
export function findKey(event: KeyboardEvent, mac: boolean): boolean {
  if (event.key.toLowerCase() !== 'f' || event.altKey) return false
  return mac ? event.metaKey && !event.ctrlKey && !event.shiftKey : event.ctrlKey && event.shiftKey && !event.metaKey
}

/** How every match, and the current one, are highlighted, in the theme's own colours. */
export function searchDecorations(colors: ThemeColors) {
  return {
    matchBackground: colors.selectionBackground,
    matchOverviewRuler: colors.yellow,
    activeMatchBackground: colors.yellow,
    activeMatchColorOverviewRuler: colors.yellow,
  }
}
