import { act, renderHook } from '@testing-library/react'
import { beforeEach, describe, expect, test, vi } from 'vitest'
import {
  CursorStyles, DefaultAppearance, Fonts, forgetAppearance, MaxFontSize, MinFontSize, Themes, biggerText, contrastRatio, readAppearance,
  smallerText, terminalOptions, useAppearance,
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
