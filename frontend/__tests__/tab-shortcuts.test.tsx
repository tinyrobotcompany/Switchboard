import { afterEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react'
import { PlanTabs } from '../app/_plan/PlanTabs'
import { tabShortcut } from '../app/_plan/shortcuts'
import { textSizeKey, DefaultAppearance } from '../app/_terminal/appearance'
import { SignedIn } from './support/signedIn'

// #170: ⌃1 and ⌃2 move between Sessions and Plan on a Mac; Ctrl+Shift+1 and Ctrl+Shift+2 on Linux, where Chrome keeps
// Ctrl+digit for its own tabs. Keys are matched by their place on the keyboard (event.code), so every layout works.
const key = (code: string, key: string, mods: Partial<Pick<KeyboardEvent, 'ctrlKey' | 'shiftKey' | 'altKey' | 'metaKey'>>) =>
  ({ code, key, ctrlKey: false, shiftKey: false, altKey: false, metaKey: false, ...mods }) as KeyboardEvent

describe('which tab a key chooses', () => {
  test.each([
    ['Mac, US layout', true, key('Digit1', '1', { ctrlKey: true }), 'sessions'],
    ['Mac, US layout', true, key('Digit2', '2', { ctrlKey: true }), 'plan'],
    ['Mac, AZERTY (the key types & and é)', true, key('Digit1', '&', { ctrlKey: true }), 'sessions'],
    ['Mac, AZERTY', true, key('Digit2', 'é', { ctrlKey: true }), 'plan'],
    ['Mac, QWERTZ', true, key('Digit2', '2', { ctrlKey: true }), 'plan'],
    ['Mac, ⌘1 is the browser’s', true, key('Digit1', '1', { metaKey: true }), null],
    ['Mac, ⌃⇧1 is not the shortcut', true, key('Digit1', '!', { ctrlKey: true, shiftKey: true }), null],
    ['Mac, ⌃⌥1 is not the shortcut', true, key('Digit1', '1', { ctrlKey: true, altKey: true }), null],
    ['Mac, ⌃3 chooses Factory (FB1)', true, key('Digit3', '3', { ctrlKey: true }), 'factory'],
    ['Linux, Ctrl+Shift+3 chooses Factory (FB1)', false, key('Digit3', '#', { ctrlKey: true, shiftKey: true }), 'factory'],
    ['Mac, ⌃4 chooses nothing', true, key('Digit4', '4', { ctrlKey: true }), null],
    ['Linux, US layout', false, key('Digit1', '!', { ctrlKey: true, shiftKey: true }), 'sessions'],
    ['Linux, AZERTY', false, key('Digit2', '2', { ctrlKey: true, shiftKey: true }), 'plan'],
    ['Linux, Ctrl+1 is Chrome’s', false, key('Digit1', '1', { ctrlKey: true }), null],
    ['Linux, Alt+1 is left alone', false, key('Digit1', '1', { altKey: true }), null],
  ])('%s: %o', (_, mac, event, tab) => {
    expect(tabShortcut(event, mac)).toBe(tab)
  })
})

describe('the same rule for the terminal text size', () => {
  test('⌘0 resets the text size on AZERTY too, where that key types à', () => {
    const reset = textSizeKey(key('Digit0', 'à', { metaKey: true }), true)
    expect(reset?.({ ...DefaultAppearance, fontSize: DefaultAppearance.fontSize + 4 }).fontSize).toBe(DefaultAppearance.fontSize)
  })

  // Round-4 review (#170): with NumLock off the keypad 0 is Insert, and Ctrl+Insert copies on Linux, so the keypad
  // resets the text size only when it types 0.
  test('Ctrl+Insert on the keypad copies on Linux and leaves the text size alone', () => {
    expect(textSizeKey(key('Numpad0', 'Insert', { ctrlKey: true }), false)).toBeNull()
  })

  test('Ctrl+0 on the keypad with NumLock on still resets the text size', () => {
    const reset = textSizeKey(key('Numpad0', '0', { ctrlKey: true }), false)
    expect(reset?.({ ...DefaultAppearance, fontSize: DefaultAppearance.fontSize + 4 }).fontSize).toBe(DefaultAppearance.fontSize)
  })
})

describe('the tab shortcuts on the page', () => {
  const platform = (name: string) => Object.defineProperty(navigator, 'platform', { configurable: true, value: name })
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  function show() {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, status: 200, json: () => Promise.resolve({ plans: [] }) }))
    render(<PlanTabs sessions={(view) => <SignedIn view={view}><textarea aria-label="Terminal input" /></SignedIn>} />)
  }

  test('⌃2 and ⌃1 switch tabs from anywhere on the page, even while typing in a terminal', () => {
    platform('MacIntel')
    show()
    const terminal = screen.getByRole('textbox', { name: 'Terminal input' })
    terminal.focus()

    const toPlan = fireEvent.keyDown(terminal, { code: 'Digit2', key: 'é', ctrlKey: true })
    expect(screen.getByRole('tab', { name: /^Plan/ }).getAttribute('aria-selected')).toBe('true')
    expect(toPlan).toBe(false) // Handled: the terminal never sees it.

    fireEvent.keyDown(window, { code: 'Digit1', key: '&', ctrlKey: true })
    expect(screen.getByRole('tab', { name: /^Sessions/ }).getAttribute('aria-selected')).toBe('true')
  })

  test('each tab shows its keys as key caps, named for assistive technology, in the platform’s own form', () => {
    platform('MacIntel')
    show()
    const sessions = screen.getByRole('tab', { name: /^Sessions/ })
    expect(sessions.getAttribute('aria-keyshortcuts')).toBe('Control+1')
    expect(screen.getByRole('tab', { name: /^Plan/ }).getAttribute('aria-keyshortcuts')).toBe('Control+2')
    expect([...sessions.querySelectorAll('kbd')].map((cap) => cap.textContent)).toEqual(['⌃', '1'])
    cleanup()

    platform('Linux x86_64')
    show()
    expect(screen.getByRole('tab', { name: /^Plan/ }).getAttribute('aria-keyshortcuts')).toBe('Control+Shift+2')
    expect([...screen.getByRole('tab', { name: /^Plan/ }).querySelectorAll('kbd')].map((cap) => cap.textContent)).toEqual(['Ctrl', '⇧', '2'])
  })

  test('holding the modifier lights the key caps up, and letting go or leaving the window dims them', () => {
    platform('MacIntel')
    show()
    const caps = () => screen.getByRole('tablist').querySelector('[data-armed]')?.getAttribute('data-armed')
    expect(caps()).toBe('false')

    fireEvent.keyDown(window, { code: 'ControlLeft', key: 'Control', ctrlKey: true })
    expect(caps()).toBe('true')
    fireEvent.keyUp(window, { code: 'ControlLeft', key: 'Control', ctrlKey: false })
    expect(caps()).toBe('false')

    // Releasing Control dims them even when the event still reports Control held, as Chrome's automation sends it
    // (seen in the #170 demo) and as a key the system kept for itself can leave it.
    fireEvent.keyDown(window, { code: 'ControlLeft', key: 'Control', ctrlKey: true })
    fireEvent.keyUp(window, { code: 'ControlLeft', key: 'Control', ctrlKey: true })
    expect(caps()).toBe('false')

    fireEvent.keyDown(window, { code: 'ControlLeft', key: 'Control', ctrlKey: true })
    act(() => {
      window.dispatchEvent(new Event('blur'))
    })
    expect(caps()).toBe('false')
  })
})
