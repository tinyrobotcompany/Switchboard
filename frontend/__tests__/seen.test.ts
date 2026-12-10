import { act, renderHook } from '@testing-library/react'
import { beforeEach, describe, expect, test } from 'vitest'
import { useSeen } from '../app/_overview/seen'

beforeEach(() => localStorage.clear())
const stored = () => JSON.parse(localStorage.getItem('switchboard.seen') ?? '{}')

describe('what Simon has seen of each session (Simon, 2026-12-10)', () => {
  test('is remembered across reloads', () => {
    const first = renderHook(() => useSeen(['a']))
    act(() => first.result.current[1]('a', 100))
    first.unmount()

    expect(renderHook(() => useSeen(['a'])).result.current[0]).toEqual({ a: 100 })
  })

  test('forgets sessions no longer running, in memory and in storage (Codex review of #129)', () => {
    localStorage.setItem('switchboard.seen', JSON.stringify({ a: 100, gone: 50 }))
    const { result, rerender } = renderHook(({ running }) => useSeen(running), { initialProps: { running: ['a', 'gone'] } })
    expect(result.current[0]).toEqual({ a: 100, gone: 50 })

    rerender({ running: ['a'] })

    expect(result.current[0]).toEqual({ a: 100 })
    expect(stored()).toEqual({ a: 100 })
  })

  test('a forgotten record stays forgotten when the running agents are briefly unknown again (Codex review of #129)', () => {
    localStorage.setItem('switchboard.seen', JSON.stringify({ a: 100, gone: 50 }))
    const { result, rerender } = renderHook(({ running }) => useSeen(running), { initialProps: { running: ['a'] } })

    rerender({ running: [] })

    expect(result.current[0]).toEqual({ a: 100 })
  })

  test('keeps every record while the running agents are not known yet, even when one is marked seen (Codex review of #129)', () => {
    localStorage.setItem('switchboard.seen', JSON.stringify({ a: 100 }))
    const { result } = renderHook(() => useSeen([]))

    act(() => result.current[1]('elsewhere', 70))

    expect(result.current[0]).toEqual({ a: 100, elsewhere: 70 })
    expect(stored()).toEqual({ a: 100, elsewhere: 70 })
  })

  test('never moves back to an older time', () => {
    const { result } = renderHook(() => useSeen(['a']))
    act(() => result.current[1]('a', 100))
    act(() => result.current[1]('a', 40))

    expect(result.current[0]).toEqual({ a: 100 })
  })

  test('only plausible times are trusted from storage (Codex review of #129)', () => {
    localStorage.setItem('switchboard.seen', JSON.stringify({ ok: 100, text: '9999', future: Date.now() + 86_400_000, negative: -1, list: [1] }))

    expect(renderHook(() => useSeen([])).result.current[0]).toEqual({ ok: 100 })
  })

  test('unreadable storage counts every reply as new', () => {
    localStorage.setItem('switchboard.seen', 'not json')

    expect(renderHook(() => useSeen([])).result.current[0]).toEqual({})
  })
})
