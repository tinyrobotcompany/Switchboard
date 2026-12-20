import { afterEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { useEffect } from 'react'
import { PlanTabs, type SessionsView } from '../app/_plan/PlanTabs'
import { SignedIn } from './support/signedIn'
import type { PlanState } from '../app/_plan/api'
import building from '../../test/fixtures/plan/good/switchboard-build/plan.json'

const answer = (status: number, body: unknown) => ({ ok: status >= 200 && status < 300, status, json: () => Promise.resolve(body) })

/** A stand-in for the session overview: it reports what the real one would, and shows whether it is hidden. */
function FakeOverview({ view, needsYou, recentProjects = [] }: { view: SessionsView; needsYou: number; recentProjects?: string[] }) {
  const key = recentProjects.join('\n')
  useEffect(() => view.onSummary({ needsYou, recentProjects: key === '' ? [] : key.split('\n') }), [view, needsYou, key])
  useEffect(() => view.onSignedIn('signed-in'), [view])
  return <p data-hidden={String(view.hidden)}>Session overview</p>
}

function serve(folders: Record<string, string[]> = {}) {
  const fetchMock = vi.fn(async (url: string) => {
    if (url === '/api/plans') return answer(200, { plans: [] })
    const parsed = new URL(url, 'http://127.0.0.1')
    if (parsed.pathname === '/api/folders') return answer(200, { folders: folders[parsed.searchParams.get('path') ?? ''] ?? [] })
    return answer(404, {})
  })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

describe('the Sessions tab beside Plan', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('counts the sessions waiting for Simon, so they are seen from the Plan tab too (PUI-02)', async () => {
    serve()
    render(<PlanTabs sessions={(view) => <FakeOverview view={view} needsYou={2} />} />)
    await waitFor(() => expect(screen.getByRole('tab', { name: 'Sessions, 2 need you' })).toBeDefined())
  })

  test('tells the overview it is hidden while Plan is shown, so its terminals are not refitted', async () => {
    serve()
    render(<PlanTabs sessions={(view) => <FakeOverview view={view} needsYou={0} />} />)
    expect(screen.getByText('Session overview').dataset.hidden).toBe('false')
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    await screen.findByRole('heading', { name: 'Plans' })
    expect(screen.getByText('Session overview').dataset.hidden).toBe('true')
  })

  test('the start form offers the folders worked in, and Tab completes a folder as New agent does', async () => {
    serve({ '/Users/simon/Projects/Sw': ['/Users/simon/Projects/Switchboard'] })
    render(<PlanTabs sessions={(view) => <FakeOverview view={view} needsYou={0} recentProjects={['/p/Voxa']} />} />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    fireEvent.click(await screen.findByRole('button', { name: 'Start a plan' }))
    const form = screen.getByRole('form', { name: 'Start a plan' })
    const folder = within(form).getByRole('textbox', { name: 'Folder' }) as HTMLInputElement

    fireEvent.click(within(form).getByRole('button', { name: '/p/Voxa' }))
    expect(folder.value).toBe('/p/Voxa')

    folder.focus()
    fireEvent.change(folder, { target: { value: '/Users/simon/Projects/Sw' } })
    await act(async () => { fireEvent.keyDown(folder, { key: 'Tab' }) })
    await waitFor(() => expect(folder.value).toBe('/Users/simon/Projects/Switchboard/'))
  })

  test('a terminal opened from a notification while Plan is shown brings Sessions back', async () => {
    serve()
    render(<PlanTabs sessions={(view) => <SignedIn view={view}><button type="button" onClick={view.onShow}>Open from notification</button></SignedIn>} />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    await screen.findByRole('heading', { name: 'Plans' })

    fireEvent.click(screen.getByRole('button', { name: 'Open from notification', hidden: true }))

    expect(screen.getByRole('tab', { name: 'Sessions' }).getAttribute('aria-selected')).toBe('true')
  })

  test('a half-typed start form is still there after a look at Sessions', async () => {
    serve()
    render(<PlanTabs sessions={(view) => <FakeOverview view={view} needsYou={0} />} />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    fireEvent.click(await screen.findByRole('button', { name: 'Start a plan' }))
    fireEvent.change(screen.getByRole('textbox', { name: 'Your idea' }), { target: { value: 'A long idea' } })

    fireEvent.click(screen.getByRole('tab', { name: 'Sessions' }))
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))

    expect((screen.getByRole('textbox', { name: 'Your idea' }) as HTMLTextAreaElement).value).toBe('A long idea')
  })

  test('plans are read only once the overview has signed in, so the first read carries the session cookie', async () => {
    const fetchMock = serve()
    let signIn: (result: 'signed-in' | 'failed') => void = () => {}
    render(<PlanTabs sessions={(view) => { signIn = view.onSignedIn; return <p>Session overview</p> }} />)
    await act(async () => {})
    expect(fetchMock.mock.calls.filter(([url]) => url === '/api/plans')).toHaveLength(0)

    await act(async () => { signIn('signed-in') })

    expect(fetchMock.mock.calls.filter(([url]) => url === '/api/plans')).toHaveLength(1)
  })

  test('when sign-in failed, Plan sends no request and points to the reason the Sessions tab gives', async () => {
    const fetchMock = serve()
    let done: (result: 'signed-in' | 'failed') => void = () => {}
    render(<PlanTabs sessions={(view) => { done = view.onSignedIn; return <p>Session overview</p> }} />)
    await act(async () => { done('failed') })
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))

    expect((await screen.findByRole('alert')).textContent).toBe('Switchboard could not sign this page in: the Sessions tab says why.')
    expect(fetchMock.mock.calls.filter(([url]) => url === '/api/plans')).toHaveLength(0)
  })

  test('when sign-in failed, no plan can be started either', async () => {
    const fetchMock = serve()
    let done: (result: 'signed-in' | 'failed') => void = () => {}
    render(<PlanTabs sessions={(view) => { done = view.onSignedIn; return <p>Session overview</p> }} />)
    await act(async () => { done('failed') })
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    await screen.findByRole('alert')

    expect(screen.queryByRole('button', { name: /New plan|Start a plan/ })).toBeNull()
    expect(fetchMock).not.toHaveBeenCalled()
  })
})

describe('planners shown in Sessions (#170)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('CP5: the Sessions tab is told the recorded planners, never the terminal a plan file names', async () => {
    const running = { plan: { ...building, planner: { agent: 'claudeCode', terminal: 'tmux-agent-named' } } as PlanState, workflow: null, plannerTerminal: 'tmux-planner-1' }
    vi.stubGlobal('fetch', vi.fn(async (url: string) => url === '/api/plans' ? answer(200, { plans: [running, { plan: building as PlanState, workflow: null }] }) : answer(404, {})))
    function Planners({ view }: { view: SessionsView }) {
      useEffect(() => view.onSignedIn('signed-in'), [view])
      return <p>{[...view.planners].join(',') || 'none'}</p>
    }

    render(<PlanTabs sessions={(view) => <Planners view={view} />} />)

    expect((await screen.findByText(/tmux-/)).textContent).toBe('tmux-planner-1')
  })
})
