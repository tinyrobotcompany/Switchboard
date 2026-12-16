import { useCallback, useSyncExternalStore } from 'react'

/**
 * How Simon likes his terminals to look (Simon, 2026-12-12): a theme, a text size, a font and a cursor. One appearance
 * for every terminal, kept in this browser only: it is nobody else's business and needs no server.
 */

/** A full 16-colour palette, so the colours Claude Code and Codex draw change with the theme. */
export type ThemeColors = {
  background: string; foreground: string; cursor: string; cursorAccent: string; selectionBackground: string
  black: string; red: string; green: string; yellow: string; blue: string; magenta: string; cyan: string; white: string
  brightBlack: string; brightRed: string; brightGreen: string; brightYellow: string
  brightBlue: string; brightMagenta: string; brightCyan: string; brightWhite: string
}
export type Theme = { id: string; name: string; light: boolean; colors: ThemeColors }

/** Every colour is checked for contrast by the tests (WCAG 2.2 AA). */
export const Themes: readonly Theme[] = [
  {
    id: 'midnight', name: 'Midnight', light: false,
    colors: {
      background: '#0e1014', foreground: '#e8eaef', cursor: '#7cb0ff', cursorAccent: '#0e1014', selectionBackground: '#2c3a52',
      black: '#1c2029', red: '#ff6b6b', green: '#3ccf91', yellow: '#f5c451', blue: '#7cb0ff', magenta: '#d59cff', cyan: '#7fd6e0', white: '#c9ced8',
      brightBlack: '#8790a0', brightRed: '#ff8f8f', brightGreen: '#6be3ad', brightYellow: '#ffd77a',
      brightBlue: '#a3c8ff', brightMagenta: '#e3b8ff', brightCyan: '#a6e6ee', brightWhite: '#ffffff',
    },
  },
  {
    id: 'daylight', name: 'Daylight', light: true,
    colors: {
      background: '#fbfaf7', foreground: '#1f2430', cursor: '#2459c4', cursorAccent: '#fbfaf7', selectionBackground: '#cfdcf5',
      black: '#1f2430', red: '#b3261e', green: '#1c7a4a', yellow: '#855d00', blue: '#2459c4', magenta: '#8a3ab9', cyan: '#0e7280', white: '#e6e3dc',
      brightBlack: '#5f6675', brightRed: '#c0322a', brightGreen: '#1f7f4c', brightYellow: '#8f6500',
      brightBlue: '#2f62c9', brightMagenta: '#9440c2', brightCyan: '#117884', brightWhite: '#ffffff',
    },
  },
  {
    id: 'ember', name: 'Ember', light: false,
    colors: {
      background: '#17110e', foreground: '#f1e3d3', cursor: '#ff9e5e', cursorAccent: '#17110e', selectionBackground: '#4a2f22',
      black: '#2a1f1a', red: '#ff7a6b', green: '#b5d67a', yellow: '#ffc561', blue: '#8fb4e8', magenta: '#e59ac2', cyan: '#8fd3c4', white: '#e0cfbd',
      brightBlack: '#9a8576', brightRed: '#ff9c8f', brightGreen: '#cbe69a', brightYellow: '#ffd88a',
      brightBlue: '#b0cbf0', brightMagenta: '#f0b7d6', brightCyan: '#b0e3d8', brightWhite: '#fff6ec',
    },
  },
  {
    id: 'neon', name: 'Neon', light: false,
    colors: {
      background: '#120b1f', foreground: '#f3eaff', cursor: '#ff4fd8', cursorAccent: '#120b1f', selectionBackground: '#3b2466',
      black: '#22183a', red: '#ff5c8a', green: '#4dffb4', yellow: '#ffe14d', blue: '#6ea8ff', magenta: '#ff6be6', cyan: '#4ff0ff', white: '#d8ccf0',
      brightBlack: '#8f7fb3', brightRed: '#ff86a8', brightGreen: '#85ffcb', brightYellow: '#fff08a',
      brightBlue: '#9cc4ff', brightMagenta: '#ff9cf0', brightCyan: '#8af6ff', brightWhite: '#ffffff',
    },
  },
]

/** Fonts next/font serves from Switchboard itself (PRD SEC-04), named by the CSS variable the page layout sets. */
export const Fonts = [
  { id: 'jetbrains-mono', name: 'JetBrains Mono', variable: '--font-jetbrains-mono' },
  { id: 'fira-code', name: 'Fira Code', variable: '--font-fira-code' },
  { id: 'ibm-plex-mono', name: 'IBM Plex Mono', variable: '--font-ibm-plex-mono' },
] as const
export type FontId = (typeof Fonts)[number]['id']

export const CursorStyles = ['block', 'bar', 'underline'] as const
export type CursorStyle = (typeof CursorStyles)[number]

export const MinFontSize = 10
export const MaxFontSize = 24

export type Appearance = { theme: string; fontSize: number; font: FontId; cursor: CursorStyle }
export const DefaultAppearance: Appearance = { theme: 'midnight', fontSize: 13, font: 'jetbrains-mono', cursor: 'block' }

export const themeOf = (appearance: Appearance): Theme => Themes.find((theme) => theme.id === appearance.theme) ?? Themes[0]
export const fontOf = (appearance: Appearance) => Fonts.find((font) => font.id === appearance.font) ?? Fonts[0]

/** What was saved, value by value: anything unknown or out of range is replaced by its default, never trusted. */
export function readAppearance(saved: string | null): Appearance {
  let value: unknown
  try {
    value = JSON.parse(saved ?? '')
  } catch {
    return DefaultAppearance
  }
  if (!value || typeof value !== 'object' || Array.isArray(value)) return DefaultAppearance
  const { theme, fontSize, font, cursor } = value as Record<string, unknown>
  return {
    theme: Themes.some((known) => known.id === theme) ? (theme as string) : DefaultAppearance.theme,
    fontSize: Number.isInteger(fontSize) && (fontSize as number) >= MinFontSize && (fontSize as number) <= MaxFontSize
      ? (fontSize as number) : DefaultAppearance.fontSize,
    font: Fonts.some((known) => known.id === font) ? (font as FontId) : DefaultAppearance.font,
    cursor: CursorStyles.includes(cursor as CursorStyle) ? (cursor as CursorStyle) : DefaultAppearance.cursor,
  }
}

export const biggerText = (appearance: Appearance): Appearance =>
  ({ ...appearance, fontSize: Math.min(MaxFontSize, appearance.fontSize + 1) })
export const smallerText = (appearance: Appearance): Appearance =>
  ({ ...appearance, fontSize: Math.max(MinFontSize, appearance.fontSize - 1) })

/**
 * The xterm.js options for an appearance. Agents draw some text in their own colours, not the theme's (Claude Code's
 * dark theme draws white text, for one), so xterm.js lifts any colour below 4.5:1 against the background.
 */
export function terminalOptions(appearance: Appearance, fontFamily: string) {
  return {
    theme: themeOf(appearance).colors,
    fontSize: appearance.fontSize,
    fontFamily: fontFamily ? `${fontFamily}, monospace` : 'monospace',
    cursorStyle: appearance.cursor,
    minimumContrastRatio: 4.5,
  }
}

/** The WCAG 2.2 contrast ratio of two #rrggbb colours. */
export function contrastRatio(first: string, second: string): number {
  const [lighter, darker] = [luminance(first), luminance(second)].sort((a, b) => b - a)
  return (lighter + 0.05) / (darker + 0.05)
}

function luminance(hex: string): number {
  const [r, g, b] = [1, 3, 5].map((at) => {
    const channel = parseInt(hex.slice(at, at + 2), 16) / 255
    return channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4
  })
  return 0.2126 * r + 0.7152 * g + 0.0722 * b
}

// The default appearance, and each terminal's own (Simon, 2026-12-12: "one setting impacts every terminal window"),
// kept in this browser and followed across tabs. The default is what was saved before terminals had their own.
const StorageKey = 'switchboard.appearance'
const OwnKey = 'switchboard.appearance.terminals'
const listeners = new Set<() => void>()
// A Map, not an object: a terminal id such as "constructor" is a key like any other (Codex review of #153).
let current: { fallback: Appearance; own: ReadonlyMap<string, Appearance> } | null = null

function readOwn(saved: string | null): ReadonlyMap<string, Appearance> {
  let value: unknown
  try {
    value = JSON.parse(saved ?? '')
  } catch {
    return new Map()
  }
  if (!value || typeof value !== 'object' || Array.isArray(value)) return new Map()
  const own = new Map<string, Appearance>()
  for (const [terminal, entry] of Object.entries(value)) {
    if (entry && typeof entry === 'object' && !Array.isArray(entry)) own.set(terminal, readAppearance(JSON.stringify(entry)))
  }
  return own
}

function state() {
  if (current) return current
  try {
    current = { fallback: readAppearance(localStorage.getItem(StorageKey)), own: readOwn(localStorage.getItem(OwnKey)) }
  } catch {
    current = { fallback: DefaultAppearance, own: new Map() } // Blocked storage.
  }
  return current
}

function subscribe(listener: () => void) {
  listeners.add(listener)
  const otherTab = (event: StorageEvent) => {
    if (event.key !== StorageKey && event.key !== OwnKey && event.key !== null) return
    current = null
    listener()
  }
  window.addEventListener('storage', otherTab)
  return () => {
    listeners.delete(listener)
    window.removeEventListener('storage', otherTab)
  }
}

function save(next: { fallback: Appearance; own: ReadonlyMap<string, Appearance> }) {
  const before = state()
  current = next
  try {
    if (next.fallback !== before.fallback) localStorage.setItem(StorageKey, JSON.stringify(next.fallback))
    if (next.own !== before.own) localStorage.setItem(OwnKey, JSON.stringify(Object.fromEntries(next.own)))
  } catch {
    // Storage full or blocked: it still applies until the page reloads.
  }
  listeners.forEach((listener) => listener())
}

export interface OwnAppearance {
  /** Whether this terminal has its own appearance, not the default. */
  own: boolean
  /** Makes this terminal's appearance the default, for every terminal: none keeps its own. */
  useForAll: () => void
  /** Drops this terminal's own appearance: it takes the default again. */
  useDefault: () => void
}

/**
 * The appearance of a terminal (or, without one, the default), and a function that changes part of it, or all of it
 * from the current one. A change made for a terminal is that terminal's alone.
 */
export function useAppearance(terminal?: string): [
  Appearance, (change: Partial<Appearance> | ((now: Appearance) => Appearance)) => void, OwnAppearance,
] {
  const appearance = useSyncExternalStore(
    subscribe,
    () => (terminal === undefined ? undefined : state().own.get(terminal)) ?? state().fallback,
    () => DefaultAppearance,
  )
  const own = useSyncExternalStore(subscribe, () => terminal !== undefined && state().own.has(terminal), () => false)
  const change = useCallback((next: Partial<Appearance> | ((now: Appearance) => Appearance)) => {
    const now = state()
    const before = (terminal === undefined ? undefined : now.own.get(terminal)) ?? now.fallback
    const after = typeof next === 'function' ? next(before) : { ...before, ...next }
    save(terminal === undefined ? { ...now, fallback: after } : { ...now, own: new Map(now.own).set(terminal, after) })
  }, [terminal])
  const useForAll = useCallback(() => {
    const now = state()
    save({ fallback: (terminal === undefined ? undefined : now.own.get(terminal)) ?? now.fallback, own: new Map() })
  }, [terminal])
  const useDefault = useCallback(() => {
    if (terminal !== undefined) forgetTerminalAppearance(terminal)
  }, [terminal])
  return [appearance, change, { own, useForAll, useDefault }]
}

/** Forgets a terminal's own appearance, as when its agent ends. */
export function forgetTerminalAppearance(terminal: string) {
  const now = state()
  if (!now.own.has(terminal)) return
  const rest = new Map(now.own)
  rest.delete(terminal)
  save({ ...now, own: rest })
}

/** Keeps the own appearance of these terminals only: the others' agents have ended. */
export function keepTerminalAppearances(running: readonly string[]) {
  const now = state()
  const kept = new Map([...now.own].filter(([terminal]) => running.includes(terminal)))
  if (kept.size !== now.own.size) save({ ...now, own: kept })
}

/** For tests: forget the appearance read, as a reload does. */
export function forgetAppearance() {
  current = null
}

/**
 * The text-size change a key asks for in the terminal, or null for a key that goes to the agent: Cmd with plus, minus
 * or 0 on a Mac, Ctrl elsewhere, as native terminals do. Ctrl+minus stays the shell's undo on a Mac.
 */
export function textSizeKey(event: KeyboardEvent, mac: boolean): ((now: Appearance) => Appearance) | null {
  if ((mac ? !event.metaKey || event.ctrlKey : !event.ctrlKey || event.metaKey) || event.altKey) return null
  if (event.key === '=' || event.key === '+') return biggerText
  if (event.key === '-' || event.key === '_') return smallerText
  // The main-row 0 by its place too: on AZERTY it types à unless Shift is held (#170). The keypad only when it types 0:
  // with NumLock off it is Insert, and Ctrl+Insert copies on Linux.
  if (event.key === '0' || event.code === 'Digit0') return (now) => ({ ...now, fontSize: DefaultAppearance.fontSize })
  return null
}

export const onMac = () => /Mac|iPhone|iPad/.test(navigator.platform || navigator.userAgent)
