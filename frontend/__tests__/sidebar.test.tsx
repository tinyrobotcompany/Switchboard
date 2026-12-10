import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, test } from 'vitest'
import { SessionSidebar } from '../app/_overview/SessionSidebar'
import type { Sidebar, SidebarItem } from '../app/_overview/overview'

afterEach(cleanup)

const item = (id: string, state: SidebarItem['state'], label = 'last line', unread = false): SidebarItem =>
  ({ id, name: id, agent: 'Codex', label, age: '3m ago', state, unread, terminalId: `t-${id}` })
const none: Sidebar = { needsYou: [], yourTurn: [], working: [], quiet: [] }

function show(sidebar: Partial<Sidebar>, current: string | null = null) {
  render(<SessionSidebar sidebar={{ ...none, ...sidebar }} current={current} onOverview={() => {}} onChoose={() => {}} />)
  return (name: string) => screen.getByRole('button', { name: `Codex in ${name}` })
}

const everyKind = () => ({
  needsYou: [item('a', 'needsYou', 'git push')], yourTurn: [item('b', 'finished', 'Done.', true), item('e', 'finished')], working: [item('c', 'working')], quiet: [item('d', 'finished')],
})

// Simon, 2026-12-10: "really unclear which sessions I am actively working on", and whether an idle agent waits for him
// to read its reply or for an answer. Sections say what each agent needs from him, most urgent first.
describe('the sidebar groups the agents Switchboard runs by what they need from Simon', () => {
  test('the sections come in order of urgency: needs you, your turn, working, quiet', () => {
    show(everyKind())

    expect(screen.getAllByRole('heading').map((h) => h.textContent)).toEqual(['Needs you (1)', 'Your turn (2)', 'Working (1)', 'Quiet (1)'])
  })

  test('an empty section has no heading', () => {
    show({ working: [item('c', 'working')] })

    expect(screen.getAllByRole('heading').map((h) => h.textContent)).toEqual(['Working (1)'])
  })

  test('there are no project groups and no Earlier: history lives on the overview', () => {
    show({ quiet: [item('d', 'finished')] })

    expect(screen.queryByRole('heading', { name: 'Earlier' })).toBeNull()
    expect(screen.queryByRole('button', { name: /Load older/ })).toBeNull()
  })

  test('each line says in words what its agent needs, also to a screen reader, not by colour alone (WCAG 1.4.1)', () => {
    const row = show(everyKind())

    expect(screen.getByRole('button', { name: 'Codex in a', description: 'Needs you · 3m ago' })).toBeDefined()
    expect(within(row('a')).getByText('git push')).toBeDefined() // The question or request itself.
    expect(screen.getByRole('button', { name: 'Codex in b', description: 'New reply · 3m ago' })).toBeDefined()
    expect(screen.getByRole('button', { name: 'Codex in c', description: 'Working' })).toBeDefined()
    // A reply already read still waits for his next message (Simon, 2026-12-10).
    expect(screen.getByRole('button', { name: 'Codex in e', description: 'Your turn · 3m ago' })).toBeDefined()
    expect(screen.getByRole('button', { name: 'Codex in d', description: 'Quiet · 3m ago' })).toBeDefined()
  })

  test('each section has its own look: amber, green, blue or plain', () => {
    const row = show(everyKind())

    expect(['a', 'b', 'c', 'd'].map((n) => row(n).dataset.need)).toEqual(['needsYou', 'yourTurn', 'working', 'quiet'])
    expect(row('a').querySelector('[data-motion="pulse"]')).not.toBeNull()
    expect(row('b').querySelector('[data-mark="new-reply"]')).not.toBeNull()
    expect(row('e').dataset.need).toBe('yourTurn')
    expect(row('e').querySelector('[data-mark="new-reply"]')).toBeNull() // Read: no new-reply dot.
    expect(row('c').querySelector('[data-motion="sweep"]')).not.toBeNull()
    expect(row('d').querySelector('[data-mark], [data-motion]')).toBeNull()
  })

  test('the line open in the main panel is marked for the eye as well as for a screen reader', () => {
    const row = show({ quiet: [item('a', 'finished'), item('b', 'finished')] }, 't-a')

    expect(row('a').getAttribute('aria-current')).toBe('page')
    expect(row('a').dataset.current).toBe('true')
    expect(row('b').dataset.current).toBeUndefined()
  })

  // Simon, 2026-12-10: "I should be able to click anywhere and deselect the agent that was previously selected". Its
  // terminal stays on screen; only the highlight goes, so the line shows its section's colour again.
  test('a click anywhere else removes the highlight; the agent stays the one on screen', () => {
    const row = show({ yourTurn: [item('a', 'finished')], quiet: [item('b', 'finished')] }, 't-a')
    expect(row('a').dataset.current).toBe('true')

    fireEvent.pointerDown(document.body)

    expect(row('a').dataset.current).toBeUndefined()
    expect(row('a').getAttribute('aria-current')).toBe('page')
    expect(row('a').className).toContain('bg-ok/10') // Its section's green again.

    fireEvent.pointerDown(row('a'))
    fireEvent.click(row('a'))
    expect(row('a').dataset.current).toBe('true')
  })

  // Simon, 2026-12-09: in a long list the panel squeezed every line, and the agent tag wrapped onto two lines.
  test('no line is squeezed when the list is longer than the panel, and the agent tag never wraps', () => {
    show({ quiet: Array.from({ length: 30 }, (_, i) => item(`s${i}`, 'finished')) })

    for (const button of screen.getAllByRole('button')) expect(button.className).toContain('shrink-0')
    for (const tag of screen.getAllByText('Codex')) expect(tag.className).toMatch(/whitespace-nowrap/)
  })
})
