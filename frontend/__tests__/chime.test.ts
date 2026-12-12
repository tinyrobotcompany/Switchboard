import { afterEach, expect, test, vi } from 'vitest'
import { playChime } from '../app/_overview/chime'

afterEach(() => vi.unstubAllGlobals())

test('plays two soft notes, then frees the audio', () => {
  vi.useFakeTimers()
  const notes: number[] = []
  let closed = false
  class FakeAudio {
    currentTime = 0
    destination = {}
    createOscillator() {
      // The tone is connected to its volume, which is connected to the speakers.
      const tone = { type: '', frequency: { value: 0 }, connect: () => ({ connect: () => ({}) }), start: () => notes.push(tone.frequency.value), stop() {} }
      return tone
    }
    createGain() { return { gain: { setValueAtTime() {}, exponentialRampToValueAtTime() {} }, connect: () => ({}) } }
    close() { closed = true; return Promise.resolve() }
  }
  vi.stubGlobal('AudioContext', FakeAudio)

  playChime()
  vi.advanceTimersByTime(1000)

  expect(notes).toEqual([660, 880])
  expect(closed).toBe(true)
  vi.useRealTimers()
})

test('without Web Audio, or when the browser refuses, it stays silent and never throws', () => {
  vi.stubGlobal('AudioContext', undefined)
  expect(() => playChime()).not.toThrow()
  vi.stubGlobal('AudioContext', class { constructor() { throw new Error('not allowed') } })
  expect(() => playChime()).not.toThrow()
})
