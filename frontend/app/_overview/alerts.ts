import { useCallback, useEffect, useRef, useSyncExternalStore } from 'react'
import { playChime } from './chime'
import type { SidebarItem } from './overview'

/**
 * Telling Simon an agent needs him when he is not looking (Simon, 2026-12-12): the tab title counts them always; a
 * system notification and a chime only when he turns them on, in this browser.
 */
export type AlertSettings = { notify: boolean; sound: boolean }
const Off: AlertSettings = { notify: false, sound: false }

export const tabTitle = (count: number) => (count > 0 ? `(${count}) Switchboard` : 'Switchboard')

/** The agents that need Simon now but did not at the last look; none at the first look (`before` null). */
export function newArrivals(before: ReadonlySet<string> | null, items: SidebarItem[]): SidebarItem[] {
  return before === null ? [] : items.filter((item) => !before.has(item.terminalId))
}

/** What was saved; anything but true is off, so nothing alerts that Simon did not turn on. */
export function readAlertSettings(saved: string | null): AlertSettings {
  try {
    const value: unknown = JSON.parse(saved ?? '')
    if (!value || typeof value !== 'object' || Array.isArray(value)) return Off
    const { notify, sound } = value as Record<string, unknown>
    return { notify: notify === true, sound: sound === true }
  } catch {
    return Off
  }
}

const StorageKey = 'switchboard.alerts'
const listeners = new Set<() => void>()
let current: AlertSettings | null = null

function snapshot(): AlertSettings {
  if (current) return current
  try {
    current = readAlertSettings(localStorage.getItem(StorageKey))
  } catch {
    current = Off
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

export function useAlertSettings(): [AlertSettings, (change: Partial<AlertSettings>) => void] {
  const settings = useSyncExternalStore(subscribe, snapshot, () => Off)
  const change = useCallback((next: Partial<AlertSettings>) => {
    current = { ...snapshot(), ...next }
    try {
      localStorage.setItem(StorageKey, JSON.stringify(current))
    } catch {
      // Storage full or blocked: it still applies until the page reloads.
    }
    listeners.forEach((listener) => listener())
  }, [])
  return [settings, change]
}

/** For tests: forget the settings read, as a reload does. */
export function forgetAlertSettings() {
  current = null
}

/** A system notification, when the browser allows it; a click runs `clicked`. */
export function showNotification(title: string, body: string, clicked: () => void) {
  if (typeof Notification === 'undefined' || Notification.permission !== 'granted') return
  try {
    const shown = new Notification(title, { body, tag: title })
    shown.onclick = () => {
      clicked()
      shown.close()
    }
  } catch {
    // Some browsers allow notifications only from a service worker: the title still counts.
  }
}

/**
 * Keeps the tab title counting the agents in `items` (those that need Simon), and alerts him, as he chose, about each
 * one that newly needs him, unless it is the terminal he is looking at in a visible tab.
 */
export function useAttentionAlerts({ items, selected, beside = null, onOpen, notify = showNotification }: {
  items: SidebarItem[]
  selected: string | null
  /** The terminal beside the selected one in split view: on screen too. */
  beside?: string | null
  onOpen: (terminalId: string) => void
  notify?: (title: string, body: string, clicked: () => void) => void
}) {
  const [settings] = useAlertSettings()
  const before = useRef<Set<string> | null>(null)
  const key = items.map((item) => item.terminalId).join('\n')

  useEffect(() => {
    document.title = tabTitle(items.length)
    const arrived = newArrivals(before.current, items)
      .filter((item) => document.hidden || (item.terminalId !== selected && item.terminalId !== beside))
    before.current = new Set(items.map((item) => item.terminalId))
    if (arrived.length === 0) return
    if (settings.sound) playChime()
    if (settings.notify) {
      for (const item of arrived) {
        notify(`${item.agent} · ${item.name} needs you`, item.label, () => {
          window.focus()
          onOpen(item.terminalId)
        })
      }
    }
    // Only a change in who needs Simon alerts; the latest settings and callbacks are used when it does.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key])
}
