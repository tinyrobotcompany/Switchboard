import { cleanup, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, test } from 'vitest'
import { SessionSidebar } from '../app/_overview/SessionSidebar'
import type { Sidebar, SidebarItem } from '../app/_overview/overview'

afterEach(cleanup)

const item = (id: string, state: SidebarItem['state'], open: boolean, terminalId: string | null = null): SidebarItem =>
  ({ id, name: id, agent: 'Codex', label: 'last line', age: '1m ago', state, terminalId, open })

function show(items: SidebarItem[], current: string | null = null) {
  const sidebar: Sidebar = { working: [], needsYou: [], inSwitchboard: [], projects: [{ project: 'p', path: '/p', items }], earlier: [] }
  render(<SessionSidebar sidebar={sidebar} current={current} onOverview={() => {}} onChoose={() => {}} />)
  return (name: string) => screen.getByRole('button', { name: `Codex on ${name} in p` })
}

describe('the sidebar shows which agents work and which are idle (Simon, 2026-12-09)', () => {
  test('each line says in words whether its agent is working or open but idle, not by colour alone', () => {
    const row = show([item('busy', 'working', true), item('waiting', 'idle', true), item('done', 'finished', true)])

    expect(within(row('busy')).getByText('Working')).toBeDefined()
    expect(within(row('waiting')).getByText('Idle · 1m ago')).toBeDefined()
    expect(within(row('done')).getByText('Idle · 1m ago')).toBeDefined() // A finished turn waits for Simon's next prompt.
  })

  test('a closed session is dimmed and says nothing about working', () => {
    const row = show([item('old', 'idle', false)])

    expect(row('old').dataset.open).toBe('false')
    expect(within(row('old')).queryByText(/Idle/)).toBeNull()
    expect(within(row('old')).queryByText('Working')).toBeNull()
  })

  test('the line open in the main panel is marked for the eye as well as for a screen reader', () => {
    const row = show([item('a', 'idle', true, 't1'), item('b', 'idle', true, 't2')], 't1')

    expect(row('a').getAttribute('aria-current')).toBe('page')
    expect(row('a').dataset.current).toBe('true')
    expect(row('b').dataset.current).toBeUndefined()
  })

  test('a screen reader hears whether an open agent is working or idle too (Codex review of #118)', () => {
    show([item('busy', 'working', true), item('waiting', 'idle', true), item('old', 'idle', false)])

    expect(screen.getByRole('button', { name: 'Codex on busy in p', description: 'Working' })).toBeDefined()
    expect(screen.getByRole('button', { name: 'Codex on waiting in p', description: 'Idle · 1m ago' })).toBeDefined()
    expect(screen.getByRole('button', { name: 'Codex on old in p', description: '' })).toBeDefined()
  })

  test('working agents have their own section at the top, before Needs you (Simon, 2026-12-09)', () => {
    const sidebar: Sidebar = {
      working: [item('busy', 'working', true)],
      needsYou: [item('asks', 'needsYou', true)],
      inSwitchboard: [], projects: [{ project: 'p', path: '/p', items: [item('waiting', 'idle', true)] }], earlier: [],
    }
    render(<SessionSidebar sidebar={sidebar} current={null} onOverview={() => {}} onChoose={() => {}} />)

    const headings = screen.getAllByRole('heading').map((h) => h.textContent)
    expect(headings.slice(0, 2)).toEqual(['Working · 1', 'Needs you'])
    const busy = screen.getByRole('button', { name: 'Codex in busy', description: 'Working' })
    expect(busy.dataset.working).toBe('true')
    expect(busy.querySelector('[data-motion="sweep"]')).not.toBeNull() // A light runs along the line while it works.
  })

  test('an idle line carries no finished tick, only the word Idle and how long it has been idle', () => {
    const row = show([item('done', 'finished', true)])

    expect(row('done').querySelector('svg:not([role="img"])')).toBeNull()
    expect(within(row('done')).getByText('Idle · 1m ago')).toBeDefined()
  })

  // Simon, 2026-12-09 ("more professional looking, correctly centred"): in a long list the panel squeezed every line to
  // fit, clipping its second line, and the agent tag wrapped onto two lines.
  test('no line is squeezed when the list is longer than the panel, and the agent tag never wraps', () => {
    const items = Array.from({ length: 30 }, (_, i) => item(`s${i}`, i === 0 ? 'working' : 'idle', true))
    const sidebar: Sidebar = { working: [items[0]], needsYou: [], inSwitchboard: [], projects: [{ project: 'p', path: '/p', items: items.slice(1) }], earlier: [] }
    render(<SessionSidebar sidebar={sidebar} current={null} onOverview={() => {}} onChoose={() => {}} />)

    for (const button of screen.getAllByRole('button')) expect(button.className).toContain('shrink-0')
    for (const tag of screen.getAllByText('Codex')) expect(tag.className).toMatch(/whitespace-nowrap/)
  })

  test('in the Working section the word Working is for screen readers only: the heading already says it', () => {
    const sidebar: Sidebar = { working: [item('busy', 'working', true)], needsYou: [], inSwitchboard: [], projects: [], earlier: [] }
    render(<SessionSidebar sidebar={sidebar} current={null} onOverview={() => {}} onChoose={() => {}} />)

    expect(screen.getByRole('button', { name: 'Codex in busy', description: 'Working' })).toBeDefined()
    expect(screen.getByText('Working').className).toContain('sr-only')
  })
})
