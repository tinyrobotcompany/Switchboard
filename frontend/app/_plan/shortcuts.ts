// Switchboard's tab shortcuts (#170, FB1): ⌃1, ⌃2 and ⌃3 on a Mac; Ctrl+Shift+1 to Ctrl+Shift+3 on Linux, where Chrome keeps
// Ctrl+1 to Ctrl+8 for its own tabs. Keys are matched by their place on the keyboard (event.code), never by the
// character they type, so AZERTY, QWERTZ, Dvorak and every other layout use the same keys.

export type TabKey = 'sessions' | 'plan' | 'factory'

const TabByKey: Record<string, TabKey> = { Digit1: 'sessions', Digit2: 'plan', Digit3: 'factory' }
const DigitOf: Record<TabKey, string> = { sessions: '1', plan: '2', factory: '3' }

/** The modifiers are the shortcut's own: Control (and Shift on Linux), nothing else. */
export function modifiersHeld(event: Pick<KeyboardEvent, 'ctrlKey' | 'shiftKey' | 'altKey' | 'metaKey'>, mac: boolean): boolean {
  return event.ctrlKey && event.shiftKey === !mac && !event.altKey && !event.metaKey
}

/** The tab a key chooses, or null. */
export function tabShortcut(event: KeyboardEvent, mac: boolean): TabKey | null {
  return modifiersHeld(event, mac) ? TabByKey[event.code] ?? null : null
}

/** The key caps to show, and the same keys as aria-keyshortcuts names them. */
export function shortcutKeys(tab: TabKey, mac: boolean): { caps: string[]; aria: string } {
  const digit = DigitOf[tab]
  return mac ? { caps: ['⌃', digit], aria: `Control+${digit}` } : { caps: ['Ctrl', '⇧', digit], aria: `Control+Shift+${digit}` }
}
