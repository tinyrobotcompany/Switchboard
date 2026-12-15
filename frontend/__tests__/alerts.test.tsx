import { act, cleanup, fireEvent, render, renderHook, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest'
import type { SidebarItem } from '../app/_overview/overview'
import {
  forgetAlertSettings, newArrivals, showNotification, readAlertSettings, tabTitle, useAlertSettings, useAttentionAlerts,
} from '../app/_overview/alerts'

const chimes = vi.hoisted(() => ({ played: 0 }))
vi.mock('../app/_overview/chime', () => ({ playChime: () => { chimes.played++ } }))
import AlertsMenu from '../app/_overview/AlertsMenu'

const item = (terminalId: string, label = 'Which branch should I use?'): SidebarItem =>
  ({ id: `s-${terminalId}`, name: 'Voxa', agent: 'Claude Code', label, age: '1 min', state: 'needsYou', unread: false, terminalId })

const hidden = (value: boolean) => Object.defineProperty(document, 'hidden', { configurable: true, value })

beforeEach(() => {
  localStorage.clear()
  forgetAlertSettings()
  chimes.played = 0
  hidden(false)
  document.title = 'Switchboard'
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('the tab title (Simon, 2026-12-12)', () => {
  test('counts the agents that need Simon, so a hidden tab still shows it', () => {
    expect(tabTitle(0)).toBe('Switchboard')
    expect(tabTitle(2)).toBe('(2) Switchboard')
  })
})

describe('which agents have just come to need Simon', () => {
  test('none on the first look, so opening the page alerts nothing', () => {
    expect(newArrivals(null, [item('a')])).toEqual([])
  })

  test('an agent that newly needs Simon, once; again only after it stopped needing him', () => {
    expect(newArrivals(new Set(), [item('a')]).map((i) => i.terminalId)).toEqual(['a'])
    expect(newArrivals(new Set(['a']), [item('a'), item('b')]).map((i) => i.terminalId)).toEqual(['b'])
    expect(newArrivals(new Set(['a', 'b']), [item('a'), item('b')])).toEqual([])
  })
})

describe('the saved alert settings', () => {
  test('are off until Simon turns them on, and anything unreadable is off', () => {
    for (const saved of [null, 'nope', '[]', '{"notify":"yes","sound":1}']) {
      expect(readAlertSettings(saved)).toEqual({ notify: false, sound: false })
    }
    expect(readAlertSettings('{"notify":true,"sound":true}')).toEqual({ notify: true, sound: true })
  })

  test('a change is kept across reloads', () => {
    const { result, unmount } = renderHook(() => useAlertSettings())
    act(() => result.current[1]({ sound: true }))
    unmount()
    forgetAlertSettings()

    expect(renderHook(() => useAlertSettings()).result.current[0]).toEqual({ notify: false, sound: true })
  })
})

describe('useAttentionAlerts', () => {
  function alerts(initial: SidebarItem[], selected: string | null = null) {
    const notify = vi.fn()
    const onOpen = vi.fn()
    const hook = renderHook(({ items, chosen, shown = true }: { items: SidebarItem[]; chosen: string | null; shown?: boolean }) => useAttentionAlerts({ items, selected: chosen, shown, onOpen, notify }), {
      initialProps: { items: initial, chosen: selected } as { items: SidebarItem[]; chosen: string | null; shown?: boolean },
    })
    return { notify, onOpen, ...hook }
  }

  test('keeps the tab title counting', () => {
    const { rerender } = alerts([item('a')])
    expect(document.title).toBe('(1) Switchboard')

    rerender({ items: [], chosen: null })

    expect(document.title).toBe('Switchboard')
  })

  test('with notifications on, a new question is shown by the system, and clicking it opens that terminal', () => {
    localStorage.setItem('switchboard.alerts', JSON.stringify({ notify: true, sound: false }))
    const focus = vi.spyOn(window, 'focus').mockImplementation(() => {})
    const { notify, onOpen, rerender } = alerts([])
    hidden(true)

    rerender({ items: [item('a')], chosen: null })

    expect(notify).toHaveBeenCalledTimes(1)
    const [title, body, clicked, tag] = notify.mock.calls[0]
    expect([title, body, tag]).toEqual(['Claude Code · Voxa needs you', 'Which branch should I use?', 'a'])
    clicked()
    expect(onOpen).toHaveBeenCalledWith('a')
    expect(focus).toHaveBeenCalled()
    focus.mockRestore()
  })

  test('with the sound on, a new question chimes once', () => {
    localStorage.setItem('switchboard.alerts', JSON.stringify({ notify: false, sound: true }))
    const { notify, rerender } = alerts([])

    rerender({ items: [item('a')], chosen: null })
    rerender({ items: [item('a')], chosen: null })

    expect(chimes.played).toBe(1)
    expect(notify).not.toHaveBeenCalled()
  })

  test('nor about the terminal open beside it in split view', () => {
    localStorage.setItem('switchboard.alerts', JSON.stringify({ notify: true, sound: true }))
    const notify = vi.fn()
    const { rerender } = renderHook(({ items }) => useAttentionAlerts({ items, selected: 'a', beside: 'b', onOpen: vi.fn(), notify }), {
      initialProps: { items: [] as SidebarItem[] },
    })

    rerender({ items: [item('b')] })

    expect(notify).not.toHaveBeenCalled()
    expect(chimes.played).toBe(0)
  })

  test('says nothing about the terminal Simon is looking at', () => {
    localStorage.setItem('switchboard.alerts', JSON.stringify({ notify: true, sound: true }))
    const { notify, rerender } = alerts([], 'a')

    rerender({ items: [item('a')], chosen: 'a' })

    expect(notify).not.toHaveBeenCalled()
    expect(chimes.played).toBe(0)
  })

  test('the terminal selected behind another Switchboard tab is not looked at, so it alerts', () => {
    localStorage.setItem('switchboard.alerts', JSON.stringify({ notify: true, sound: false }))
    const { notify, rerender } = alerts([], 'a')
    rerender({ items: [], chosen: 'a', shown: false })

    rerender({ items: [item('a')], chosen: 'a', shown: false })

    expect(notify).toHaveBeenCalledTimes(1)
  })

  test('a question held back while Simon looked at it alerts once he switches to another Switchboard tab', () => {
    localStorage.setItem('switchboard.alerts', JSON.stringify({ notify: true, sound: false }))
    const { notify, rerender } = alerts([], 'a')
    rerender({ items: [item('a')], chosen: 'a' })
    expect(notify).not.toHaveBeenCalled()

    rerender({ items: [item('a')], chosen: 'a', shown: false })

    expect(notify).toHaveBeenCalledTimes(1)
  })

  test('but does once he has left the tab, even on that terminal', () => {
    localStorage.setItem('switchboard.alerts', JSON.stringify({ notify: true, sound: false }))
    const { notify, rerender } = alerts([], 'a')
    hidden(true)

    rerender({ items: [item('a')], chosen: 'a' })

    expect(notify).toHaveBeenCalledTimes(1)
  })

  test('a question asked while Simon looked at it alerts once he leaves the tab with it still waiting (Codex review of #149)', () => {
    localStorage.setItem('switchboard.alerts', JSON.stringify({ notify: true, sound: true }))
    const { notify, rerender } = alerts([], 'a')
    rerender({ items: [item('a')], chosen: 'a' })
    expect(notify).not.toHaveBeenCalled()

    hidden(true)
    act(() => { document.dispatchEvent(new Event('visibilitychange')) })
    hidden(false)
    act(() => { document.dispatchEvent(new Event('visibilitychange')) })
    hidden(true)
    act(() => { document.dispatchEvent(new Event('visibilitychange')) })

    expect(notify).toHaveBeenCalledTimes(1) // Once, not each time he leaves.
    expect(chimes.played).toBe(1)
  })

  test('but not once it no longer waits, or for one already alerted', () => {
    localStorage.setItem('switchboard.alerts', JSON.stringify({ notify: true, sound: false }))
    const { notify, rerender } = alerts([], 'a')
    rerender({ items: [item('a')], chosen: 'a' })
    rerender({ items: [item('b')], chosen: 'a' }) // a was answered; b arrived elsewhere and was alerted.
    expect(notify).toHaveBeenCalledTimes(1)

    hidden(true)
    act(() => { document.dispatchEvent(new Event('visibilitychange')) })

    expect(notify).toHaveBeenCalledTimes(1)
  })

  test('leaving the page puts the plain title back (Codex review of #149)', () => {
    const { unmount } = alerts([item('a')])
    expect(document.title).toBe('(1) Switchboard')

    unmount()

    expect(document.title).toBe('Switchboard')
  })

  test('with both off, nothing but the title', () => {
    const { notify, rerender } = alerts([])
    hidden(true)

    rerender({ items: [item('a')], chosen: null })

    expect(notify).not.toHaveBeenCalled()
    expect(chimes.played).toBe(0)
    expect(document.title).toBe('(1) Switchboard')
  })
})

describe('the Alerts menu', () => {
  class FakeNotification {
    static permission: NotificationPermission = 'default'
    static answer: NotificationPermission = 'granted'
    static asked = 0
    static requestPermission() {
      FakeNotification.asked++
      FakeNotification.permission = FakeNotification.answer
      return Promise.resolve(FakeNotification.answer)
    }
  }
  beforeEach(() => {
    FakeNotification.permission = 'default'
    FakeNotification.answer = 'granted'
    FakeNotification.asked = 0
    vi.stubGlobal('Notification', FakeNotification)
  })

  const open = () => fireEvent.click(screen.getByRole('button', { name: 'Alerts' }))
  const box = (name: string) => screen.getByRole('checkbox', { name }) as HTMLInputElement

  test('asks the browser for notifications only when Simon turns them on', async () => {
    render(<AlertsMenu />)
    open()
    expect(FakeNotification.asked).toBe(0)

    fireEvent.click(box('Desktop notifications'))

    await waitFor(() => expect(box('Desktop notifications').checked).toBe(true))
    expect(FakeNotification.asked).toBe(1)
    expect(readAlertSettings(localStorage.getItem('switchboard.alerts')).notify).toBe(true)
  })

  test('refused by the browser, they stay off and it says how to allow them', async () => {
    FakeNotification.answer = 'denied'
    render(<AlertsMenu />)
    open()

    fireEvent.click(box('Desktop notifications'))

    await waitFor(() => expect(screen.getByText(/blocks notifications/)).toBeDefined())
    expect(box('Desktop notifications').checked).toBe(false)
  })

  test('the sound is played once when turned on, so Simon hears what it will be', () => {
    render(<AlertsMenu />)
    open()

    fireEvent.click(box('Sound'))

    expect(box('Sound').checked).toBe(true)
    expect(chimes.played).toBe(1)
    fireEvent.click(box('Sound'))
    expect(chimes.played).toBe(1)
  })

  test('a browser without notifications offers the sound only', () => {
    vi.stubGlobal('Notification', undefined)
    render(<AlertsMenu />)
    open()

    expect(box('Desktop notifications').disabled).toBe(true)
    expect(screen.getByText(/cannot show notifications/)).toBeDefined()
  })

  test('opened, it takes the focus, so Escape, pressed at once, closes it and gives the focus back', () => {
    render(<AlertsMenu />)
    open()
    expect(document.activeElement).toBe(box('Desktop notifications'))

    fireEvent.keyDown(document.activeElement!, { key: 'Escape' })

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Alerts' }))
  })
})

describe('showNotification', () => {
  test('one notification per terminal: two agents in same-named projects do not replace each other (Codex review of #149)', () => {
    const tags: (string | undefined)[] = []
    vi.stubGlobal('Notification', class {
      static permission = 'granted'
      constructor(_title: string, options: NotificationOptions) { tags.push(options.tag) }
    })

    showNotification('Codex · Voxa needs you', 'Run the tests?', () => {}, 't1')
    showNotification('Codex · Voxa needs you', 'Run the tests?', () => {}, 't2')

    expect(tags).toEqual(['switchboard-t1', 'switchboard-t2'])
  })

  test('shows the question when the browser allows it, and a click runs the action and closes it', () => {
    const shown: { title: string; options: NotificationOptions; onclick: (() => void) | null; closed: boolean }[] = []
    vi.stubGlobal('Notification', class {
      static permission = 'granted'
      onclick: (() => void) | null = null
      closed = false
      constructor(public title: string, public options: NotificationOptions) { shown.push(this) }
      close() { this.closed = true }
    })
    const clicked = vi.fn()

    showNotification('Codex · Voxa needs you', 'Run the tests?', clicked)
    shown[0].onclick?.()

    expect([shown[0].title, shown[0].options.body]).toEqual(['Codex · Voxa needs you', 'Run the tests?'])
    expect(clicked).toHaveBeenCalled()
    expect(shown[0].closed).toBe(true)
  })

  test('shows nothing without permission, or where the browser throws', () => {
    const made = vi.fn()
    vi.stubGlobal('Notification', class { static permission = 'default'; constructor() { made() } })
    showNotification('t', 'b', () => {})
    expect(made).not.toHaveBeenCalled()

    vi.stubGlobal('Notification', class { static permission = 'granted'; constructor() { throw new TypeError('use a service worker') } })
    expect(() => showNotification('t', 'b', () => {})).not.toThrow()
  })
})
