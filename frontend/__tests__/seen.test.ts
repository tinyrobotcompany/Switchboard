import { act, renderHook } from '@testing-library/react'
import { beforeEach, describe, expect, test } from 'vitest'
import { useSeen } from '../app/_overview/seen'

beforeEach(() => localStorage.clear())

describe('what Simon has seen of each session (Simon, 2026-12-10)', () => {
  test('is remembered across reloads', () => {
    const first = renderHook(() => useSeen())
    act(() => first.result.current[1]('a', 100, ['a']))
    first.unmount()

    expect(renderHook(() => useSeen()).result.current[0]).toEqual({ a: 100 })
  })

  test('forgets sessions no longer running, even when nothing new was seen (Codex review of #129)', () => {
    localStorage.setItem('switchboard.seen', JSON.stringify({ a: 100, gone: 50 }))
    const { result } = renderHook(() => useSeen())

    act(() => result.current[1]('a', 100, ['a']))

    expect(result.current[0]).toEqual({ a: 100 })
    expect(JSON.parse(localStorage.getItem('switchboard.seen') ?? '{}')).toEqual({ a: 100 })
  })

  test('forgets ended sessions as soon as they end, without opening another (Codex review of #129)', () => {
    localStorage.setItem('switchboard.seen', JSON.stringify({ a: 100, gone: 50 }))
    const { result, rerender } = renderHook(({ running }) => useSeen(running), { initialProps: { running: ['a', 'gone'] } })

    rerender({ running: ['a'] })

    expect(result.current[0]).toEqual({ a: 100 })
    expect(JSON.parse(localStorage.getItem('switchboard.seen') ?? '{}')).toEqual({ a: 100 })
  })

  test('keeps every record while the running agents are not known yet, or none runs', () => {
    localStorage.setItem('switchboard.seen', JSON.stringify({ a: 100 }))

    expect(renderHook(() => useSeen([])).result.current[0]).toEqual({ a: 100 })
    expect(JSON.parse(localStorage.getItem('switchboard.seen') ?? '{}')).toEqual({ a: 100 })
  })

  test('never moves back to an older time', () => {
    const { result } = renderHook(() => useSeen())
    act(() => result.current[1]('a', 100, ['a']))
    act(() => result.current[1]('a', 40, ['a']))

    expect(result.current[0]).toEqual({ a: 100 })
  })

  test('unreadable storage counts every reply as new', () => {
    localStorage.setItem('switchboard.seen', 'not json')

    expect(renderHook(() => useSeen()).result.current[0]).toEqual({})
  })
})
