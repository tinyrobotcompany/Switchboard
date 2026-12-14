import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import { BackgroundShells } from '../app/_overview/BackgroundShells'

afterEach(() => { cleanup(); vi.unstubAllGlobals() })
const shells = [{ id: 'b1', command: 'npm run dev' }, { id: 'b2', command: 'sleep 600' }]

test('shows every shell and stops only the confirmed one, waiting for completion evidence', async () => {
  const fetch = vi.fn().mockResolvedValue(new Response(null, { status: 202 }))
  vi.stubGlobal('fetch', fetch)
  const { rerender } = render(<BackgroundShells shells={shells} terminalId="t1" />)
  expect(screen.getByText('npm run dev')).toBeTruthy()
  const shell = within(screen.getByRole('group', { name: 'Shell b2' }))
  fireEvent.click(shell.getByRole('button', { name: 'Stop' }))
  expect(fetch).not.toHaveBeenCalled()
  fireEvent.click(shell.getByRole('button', { name: 'Confirm stop' }))
  expect(await shell.findByText('Stop requested · waiting for confirmation')).toBeTruthy()
  expect(fetch).toHaveBeenCalledWith('/api/terminals/t1/shells/b2/stop', { method: 'POST', credentials: 'same-origin' })
  expect(screen.getByText('sleep 600')).toBeTruthy()
  rerender(<BackgroundShells shells={[shells[0]]} terminalId="t1" />)
  expect(screen.queryByText('sleep 600')).toBeNull()
})

test('cancelling does nothing and a refused stop shows its reason', async () => {
  const fetch = vi.fn().mockResolvedValue(new Response(JSON.stringify({ error: 'Finish your draft first.' }), { status: 409 }))
  vi.stubGlobal('fetch', fetch)
  render(<BackgroundShells shells={[shells[0]]} terminalId="t1" />)
  fireEvent.click(screen.getByRole('button', { name: 'Stop' }))
  fireEvent.click(screen.getByRole('button', { name: 'Cancel' }))
  expect(fetch).not.toHaveBeenCalled()
  fireEvent.click(screen.getByRole('button', { name: 'Stop' }))
  fireEvent.click(screen.getByRole('button', { name: 'Confirm stop' }))
  expect((await screen.findByRole('alert')).textContent).toBe('Finish your draft first.')
  expect((screen.getByRole('button', { name: 'Stop' }) as HTMLButtonElement).disabled).toBe(false)
})

test('a session outside Switchboard is read only', () => {
  render(<BackgroundShells shells={shells} />)
  expect(screen.queryByRole('button')).toBeNull()
  expect(screen.getByText(/Manage these shells in their agent/)).toBeTruthy()
})
