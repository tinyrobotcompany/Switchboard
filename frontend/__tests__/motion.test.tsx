import { readFileSync } from 'node:fs'
import { afterEach, describe, expect, test } from 'vitest'
import { cleanup, render } from '@testing-library/react'
import { NeedsYouCard, SessionCard, StateMark } from '../app/_overview/Cards'
import type { Card } from '../app/_overview/overview'

// Simon's request (2026-12-07): "some kind of visual for working agents, to be cool visually" — as in the approved mockup.

const card = (state: Card['state']): Card => ({
  id: 's', project: 'Voxa', agent: 'Codex', branch: 'main', state, stateLabel: state, attentionDetail: null,
  activity: 'Bash: dotnet test', lastMessage: '', replied: false, tokens: '1k tokens', age: '2s ago', lastActivityAt: 0, recentlyActive: true,
})

/** Every animation is motion-safe, so it stops when the system asks to reduce motion. */
const motion = (container: HTMLElement) =>
  [...container.querySelectorAll('[data-motion]')].map((e) => [e.getAttribute('data-motion'), e.className.includes('motion-safe:animate-')])

describe('the motion of working and waiting sessions', () => {
  afterEach(cleanup)

  test.each([
    ['working', [['spin', true]]],
    ['needsYou', [['pulse', true]]],
    ['finished', []],
    ['idle', []],
  ] as const)('a %s session is marked %j', (state, expected) => {
    const { container } = render(<StateMark state={state} />)

    expect(motion(container)).toEqual(expected)
  })

  test('a working card has a light sweeping along its top, and a spinning mark', () => {
    const { container } = render(<SessionCard card={card('working')} />)

    expect(motion(container)).toEqual([['sweep', true], ['spin', true]])
  })

  test('a finished card stays still', () => {
    const { container } = render(<SessionCard card={card('finished')} />)

    expect(motion(container)).toEqual([])
  })

  test('a card that needs Simon pulses', () => {
    const { container } = render(<NeedsYouCard card={card('needsYou')} />)

    expect(motion(container)).toEqual([['pulse', true]])
  })

  test('the pulse and the sweep are defined for the page', () => {
    const css = readFileSync('app/globals.css', 'utf8') // Tests run from the frontend folder.

    expect(css).toMatch(/--animate-attention:/)
    expect(css).toMatch(/--animate-sweep:/)
  })
})
