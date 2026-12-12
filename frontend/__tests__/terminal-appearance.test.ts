import { act, renderHook } from '@testing-library/react'
import { beforeEach, describe, expect, test, vi } from 'vitest'
import {
  CursorStyles, DefaultAppearance, Fonts, forgetAppearance, MaxFontSize, MinFontSize, Themes, biggerText, contrastRatio, readAppearance,
  smallerText, terminalOptions, useAppearance, forgetTerminalAppearance,
} from '../app/_terminal/appearance'

const StorageKey = 'switchboard.appearance'
beforeEach(() => {
  localStorage.clear()
  forgetAppearance()
})

describe('the terminal themes (Simon, 2026-12-12)', () => {
  test('there is a dark default, a light one and playful ones, each with a name', () => {
    expect(Themes.map((theme) => theme.id)).toEqual(['midnight', 'daylight', 'ember', 'neon'])
    expect(Themes[0].colors.background).toBe('#0e1014') // The terminal looks as it did before.
    expect(Themes.filter((theme) => theme.light).map((theme) => theme.id)).toEqual(['daylight'])
    for (const theme of Themes) expect(theme.name).not.toBe('')
  })

  test.each(Themes.map((theme) => [theme.id, theme] as const))('%s keeps every text colour readable (WCAG 2.2 1.4.3, 1.4.11)', (_, theme) => {
    const { colors } = theme
    const text = ['foreground', 'red', 'green', 'yellow', 'blue', 'magenta', 'cyan',
      'brightRed', 'brightGreen', 'brightYellow', 'brightBlue', 'brightMagenta', 'brightCyan'] as const
    // The colour that is the background's own (black on a dark theme, white on a light one) is meant to fade into it.
    const strong = theme.light ? (['black'] as const) : (['white', 'brightWhite'] as const)
    for (const name of [...text, ...strong]) {
      expect(contrastRatio(colors[name], colors.background), `${name} on the background`).toBeGreaterThanOrEqual(4.5)
    }
    // Dimmed hints, such as Claude Code's, and the cursor are at least 3:1.
    expect(contrastRatio(colors.brightBlack, colors.background), 'brightBlack').toBeGreaterThanOrEqual(3)
    expect(contrastRatio(colors.cursor, colors.background), 'the cursor').toBeGreaterThanOrEqual(3)
    expect(contrastRatio(colors.foreground, colors.selectionBackground), 'selected text').toBeGreaterThanOrEqual(4.5)
  })

  test('contrast is measured as WCAG defines it', () => {
    expect(contrastRatio('#000000', '#ffffff')).toBeCloseTo(21, 5)
    expect(contrastRatio('#ffffff', '#ffffff')).toBe(1)
    expect(contrastRatio('#777777', '#ffffff')).toBeCloseTo(4.48, 2)
  })
})

describe('the saved appearance', () => {
  test('is the default when nothing, or nothing readable, is saved', () => {
    expect(DefaultAppearance).toEqual({ theme: 'midnight', fontSize: 13, font: 'jetbrains-mono', cursor: 'block' })
    for (const saved of [null, '', 'not json', '[]', '42', 'null']) expect(readAppearance(saved)).toEqual(DefaultAppearance)
  })

  test('keeps every value it knows and replaces only the ones it does not', () => {
    expect(readAppearance(JSON.stringify({ theme: 'neon', fontSize: 18, font: 'fira-code', cursor: 'bar' })))
      .toEqual({ theme: 'neon', fontSize: 18, font: 'fira-code', cursor: 'bar' })
    expect(readAppearance(JSON.stringify({ theme: 'evil', fontSize: 18, font: 'Comic Sans', cursor: 'bar' })))
      .toEqual({ ...DefaultAppearance, fontSize: 18, cursor: 'bar' })
    for (const fontSize of [MinFontSize - 1, MaxFontSize + 1, 13.5, '13', NaN]) {
      expect(readAppearance(JSON.stringify({ fontSize })).fontSize, String(fontSize)).toBe(13)
    }
  })

  test('the text size moves one point at a time, between 10 and 24', () => {
    expect([MinFontSize, MaxFontSize]).toEqual([10, 24])
    expect(biggerText({ ...DefaultAppearance, fontSize: 13 }).fontSize).toBe(14)
    expect(biggerText({ ...DefaultAppearance, fontSize: 24 }).fontSize).toBe(24)
    expect(smallerText({ ...DefaultAppearance, fontSize: 13 }).fontSize).toBe(12)
    expect(smallerText({ ...DefaultAppearance, fontSize: 10 }).fontSize).toBe(10)
  })

  test('offers three fonts served by Switchboard and three cursors', () => {
    expect(Fonts.map((font) => font.name)).toEqual(['JetBrains Mono', 'Fira Code', 'IBM Plex Mono'])
    expect(CursorStyles).toEqual(['block', 'bar', 'underline'])
  })

  test('becomes the options of the terminal, which also lifts any colour an agent draws too faintly', () => {
    const options = terminalOptions({ theme: 'daylight', fontSize: 16, font: 'ibm-plex-mono', cursor: 'underline' }, "'IBM Plex Mono'")
    expect(options).toEqual({
      theme: Themes[1].colors,
      fontSize: 16,
      fontFamily: "'IBM Plex Mono', monospace",
      cursorStyle: 'underline',
      minimumContrastRatio: 4.5,
    })
    expect(terminalOptions(DefaultAppearance, '').fontFamily).toBe('monospace')
  })
})

describe('useAppearance', () => {
  test('a change is kept across reloads and reaches every terminal of the page', () => {
    const first = renderHook(() => useAppearance())
    const second = renderHook(() => useAppearance())

    act(() => first.result.current[1]({ theme: 'ember' }))

    expect(second.result.current[0].theme).toBe('ember')
    expect(JSON.parse(localStorage.getItem(StorageKey) ?? '{}')).toEqual({ ...DefaultAppearance, theme: 'ember' })
    first.unmount()
    second.unmount()
    forgetAppearance() // As a reload does.
    expect(renderHook(() => useAppearance()).result.current[0].theme).toBe('ember')
  })

  test('follows a change made in another tab', () => {
    const { result } = renderHook(() => useAppearance())

    act(() => {
      localStorage.setItem(StorageKey, JSON.stringify({ ...DefaultAppearance, fontSize: 20 }))
      window.dispatchEvent(new StorageEvent('storage', { key: StorageKey }))
    })

    expect(result.current[0].fontSize).toBe(20)
  })

  test('blocked storage still lets Simon change the appearance until the page reloads', () => {
    const setItem = vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error('blocked') })
    const { result } = renderHook(() => useAppearance())

    act(() => result.current[1]({ cursor: 'bar' }))

    expect(result.current[0].cursor).toBe('bar')
    setItem.mockRestore()
  })
})

describe('each terminal its own appearance (Simon, 2026-12-12: "one setting impacts every terminal window")', () => {
  const OwnKey = 'switchboard.appearance.terminals'

  test('a change in one terminal is that terminal\'s alone; the others keep the default', () => {
    const one = renderHook(() => useAppearance('t1'))
    const two = renderHook(() => useAppearance('t2'))

    act(() => one.result.current[1]({ theme: 'neon' }))

    expect(one.result.current[0].theme).toBe('neon')
    expect(one.result.current[2].own).toBe(true)
    expect(two.result.current[0].theme).toBe('midnight')
    expect(two.result.current[2].own).toBe(false)
    expect(JSON.parse(localStorage.getItem(OwnKey) ?? '{}')).toEqual({ t1: { ...DefaultAppearance, theme: 'neon' } })
    expect(localStorage.getItem(StorageKey)).toBeNull() // The default did not change.
  })

  test('the default is the appearance chosen before, so nothing changes on the update', () => {
    localStorage.setItem(StorageKey, JSON.stringify({ ...DefaultAppearance, theme: 'ember', fontSize: 16 }))

    expect(renderHook(() => useAppearance('t1')).result.current[0]).toEqual({ ...DefaultAppearance, theme: 'ember', fontSize: 16 })
  })

  test('Use for all terminals makes this one\'s look the default, for every terminal', () => {
    const one = renderHook(() => useAppearance('t1'))
    const two = renderHook(() => useAppearance('t2'))
    act(() => two.result.current[1]({ cursor: 'bar' }))
    act(() => one.result.current[1]({ theme: 'daylight', fontSize: 15 }))

    act(() => one.result.current[2].useForAll())

    expect(two.result.current[0]).toEqual({ ...DefaultAppearance, theme: 'daylight', fontSize: 15 })
    expect(one.result.current[2].own).toBe(false)
    expect(two.result.current[2].own).toBe(false)
    expect(JSON.parse(localStorage.getItem(StorageKey) ?? '{}')).toEqual({ ...DefaultAppearance, theme: 'daylight', fontSize: 15 })
  })

  test('Use the default drops this terminal\'s own settings', () => {
    localStorage.setItem(StorageKey, JSON.stringify({ ...DefaultAppearance, theme: 'ember' }))
    const one = renderHook(() => useAppearance('t1'))
    act(() => one.result.current[1]({ theme: 'neon' }))

    act(() => one.result.current[2].useDefault())

    expect(one.result.current[0].theme).toBe('ember')
    expect(one.result.current[2].own).toBe(false)
  })

  test('kept across reloads, and forgotten when its agent ends', () => {
    const first = renderHook(() => useAppearance('t1'))
    act(() => first.result.current[1]({ font: 'fira-code' }))
    first.unmount()
    forgetAppearance()
    expect(renderHook(() => useAppearance('t1')).result.current[0].font).toBe('fira-code')

    act(() => forgetTerminalAppearance('t1'))

    expect(renderHook(() => useAppearance('t1')).result.current[0].font).toBe('jetbrains-mono')
    expect(JSON.parse(localStorage.getItem(OwnKey) ?? '{}')).toEqual({})
  })

  test('a terminal id that names a built-in property is a terminal like any other (Codex review of #153)', () => {
    for (const id of ['constructor', 'toString', '__proto__', 'hasOwnProperty']) {
      const hook = renderHook(() => useAppearance(id))
      expect(hook.result.current[0]).toEqual(DefaultAppearance)
      expect(hook.result.current[2].own).toBe(false)
      act(() => hook.result.current[1]({ theme: 'ember' }))
      expect(hook.result.current[0].theme).toBe('ember')
      act(() => forgetTerminalAppearance(id))
      expect(hook.result.current[0]).toEqual(DefaultAppearance)
      hook.unmount()
    }
    expect(renderHook(() => useAppearance('t1')).result.current[0]).toEqual(DefaultAppearance)
  })

  test('an unreadable saved list is ignored, and a bad entry falls back to the default field by field', () => {
    localStorage.setItem(OwnKey, JSON.stringify({ t1: { theme: 'nope', fontSize: 99, cursor: 'bar' }, t2: 'junk' }))
    expect(renderHook(() => useAppearance('t1')).result.current[0]).toEqual({ ...DefaultAppearance, cursor: 'bar' })
    expect(renderHook(() => useAppearance('t2')).result.current[2].own).toBe(false)
    forgetAppearance()
    localStorage.setItem(OwnKey, '{not json')
    expect(renderHook(() => useAppearance('t1')).result.current[2].own).toBe(false)
  })
})
