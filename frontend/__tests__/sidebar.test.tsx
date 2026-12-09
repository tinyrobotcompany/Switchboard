import { cleanup, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, test } from 'vitest'
import { SessionSidebar } from '../app/_overview/SessionSidebar'
import type { Sidebar, SidebarItem } from '../app/_overview/overview'

afterEach(cleanup)

const item = (id: string, state: SidebarItem['state'], open: boolean, terminalId: string | null = null): SidebarItem =>
  ({ id, name: id, agent: 'Codex', label: 'last line', age: '1m ago', state, terminalId, open })

function show(items: SidebarItem[], current: string | null = null) {
  const sidebar: Sidebar = { needsYou: [], inSwitchboard: [], projects: [{ project: 'p', path: '/p', items }], earlier: [] }
  render(<SessionSidebar sidebar={sidebar} current={current} onOverview={() => {}} onChoose={() => {}} />)
  return (name: string) => screen.getByRole('button', { name: `Codex on ${name} in p` })
}

describe('the sidebar shows which agents work and which are idle (Simon, 2026-12-09)', () => {
  test('each line says in words whether its agent is working or open but idle, not by colour alone', () => {
    const row = show([item('busy', 'working', true), item('waiting', 'idle', true), item('done', 'finished', true)])

    expect(within(row('busy')).getByText('Working')).toBeDefined()
    expect(within(row('waiting')).getByText('Idle')).toBeDefined()
    expect(within(row('done')).getByText('Idle')).toBeDefined() // A finished turn waits for Simon's next prompt.
  })

  test('a closed session is dimmed and says nothing about working', () => {
    const row = show([item('old', 'idle', false)])

    expect(row('old').dataset.open).toBe('false')
    expect(within(row('old')).queryByText('Idle')).toBeNull()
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
    expect(screen.getByRole('button', { name: 'Codex on waiting in p', description: 'Idle' })).toBeDefined()
    expect(screen.getByRole('button', { name: 'Codex on old in p', description: '' })).toBeDefined()
  })
})
