import { afterEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { useEffect } from 'react'
import { PlanTabs, type SessionsView } from '../app/_plan/PlanTabs'
import { sendReplies, type PlanEntry, type PlanState } from '../app/_plan/api'
import s3 from '../../test/fixtures/plan/good/plant-care-s3/plan.json'
import a2 from '../../test/fixtures/plan/good/plant-care-a2/plan.json'
import building from '../../test/fixtures/plan/good/switchboard-build/plan.json'
import { PlanRefreshMs } from '../app/_plan/PlanTabs'

vi.mock('../app/_terminal/TerminalView', () => ({
  default: ({ id }: { id: string }) => <div data-testid={`terminal ${id}`} />,
}))

// Simon, 2026-12-17: Connect its planner, for a plan started by hand. The agreed rules are in docs/rules/CP-connect-planner.md.
const answer = (status: number, body: unknown) => ({ ok: status >= 200 && status < 300, status, json: () => Promise.resolve(body) })
const named = 'swb-plan-plant-care' // The terminal the fixture's plan.json names (written by the agent).
const mine = '6f1c1b7e-2f4f-4c55-9d8a-3f1f1e0f9a01'
const running = [
  { id: mine, agent: 'claudeCode', projectDirectory: '/Users/simon/Projects/plant-care', startedAt: '2026-12-17T07:15:00Z' },
  { id: named, agent: 'codex', projectDirectory: '/Users/simon/Projects/Switchboard', startedAt: '2026-12-17T08:40:00Z' },
]
const at = (iso: string) => new Date(iso).toLocaleString('en-US', { month: 'short', day: 'numeric', year: 'numeric', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }) // CP12: local time.
const choiceOf = (t: (typeof running)[number], first = false) =>
  `${t.agent === 'codex' ? 'Codex' : 'Claude Code'} in ${t.projectDirectory.split('/').pop()}, started ${at(t.startedAt)}${first ? ' (The plan names this one)' : ''}`
/** The plan waiting for answers (s3), or for an approval in its planner's terminal (a2); the same plan id. */
const entry = (plannerTerminal: string | null, fixture: unknown = s3): PlanEntry => ({ plan: structuredClone(fixture) as unknown as PlanState, workflow: null, plannerTerminal })

/** The server: plans as `plans()` says on each read, the terminals as `terminals()` says, and the connects recorded. */
function serve(plans: () => unknown, terminals: () => unknown = () => running, connect: () => ReturnType<typeof answer> = () => answer(204, null)) {
  const connects: unknown[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit = {}) => {
    if (url === '/api/plans') return answer(200, plans())
    if (url === '/api/terminals') {
      const list = terminals()
      return list === null ? answer(500, {}) : answer(200, list)
    }
    if (/^\/api\/plans\/[a-z0-9-]+\/planner$/.test(url) && init.method === 'POST') {
      connects.push(JSON.parse(String(init.body)))
      return connect()
    }
    return answer(404, {})
  }))
  return connects
}

function Overview({ view, live }: { view: SessionsView; live: string[] }) {
  const key = live.join('\n')
  useEffect(() => view.onSummary({ needsYou: 0, recentProjects: [], terminals: key === '' ? [] : key.split('\n') }), [view, key])
  useEffect(() => view.onSignedIn('signed-in'), [view])
  return <p>Opening {view.opening?.terminal ?? 'nothing'}</p>
}

async function showCard(live: string[] = running.map((t) => t.id)) {
  const view = render(<PlanTabs sessions={(v) => <Overview view={v} live={live} />} />)
  fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
  const list = await screen.findByRole('list', { name: 'Plans' })
  return { card: within(list).getByRole('article'), view }
}

async function openPanel(card: HTMLElement) {
  fireEvent.click(within(card).getByRole('button', { name: 'Connect its planner' }))
  return within(card).findByRole('radiogroup', { name: "Which terminal is this plan's planner?" })
}

describe('Connect its planner (CP)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    vi.restoreAllMocks()
  })

  test('CP1: a plan whose planner Switchboard does not know offers Connect its planner, never a link to the terminal its plan file names', async () => {
    serve(() => ({ plans: [entry(null)], starting: [] }))
    const { card } = await showCard()

    expect(within(card).getByRole('button', { name: 'Connect its planner' })).toBeDefined()
    expect(within(card).queryByRole('button', { name: 'Open its planner in Sessions' })).toBeNull()
  })

  test('CP1: a card whose plan cannot be read never offers Connect its planner', async () => {
    serve(() => ({ plans: [{ ...entry(null), unreadable: true }], starting: [] }))
    const { card } = await showCard()

    expect(within(card).getByText('Could not be read')).toBeDefined() // Precondition: the card is the unreadable one.
    expect(within(card).queryByRole('button', { name: 'Connect its planner' })).toBeNull()
  })

  test.each([
    ['not known', null, true],
    ['ended', 'a-terminal-that-has-ended', true],
    ['running', mine, false],
  ])('CF3: a finished plan whose planner is %s offers Connect its planner (%s)', async (_, plannerTerminal, offered) => {
    const finished = { ...(building as PlanState), steps: (building as PlanState).steps.map((step) => ({ ...step, status: 'done' as const })) }
    serve(() => ({ plans: [entry(plannerTerminal, finished)], starting: [] }))
    const { card } = await showCard()

    expect(within(card).getByText('Done')).toBeDefined() // Precondition: the card is the finished plan.
    expect(within(card).queryByRole('button', { name: 'Connect its planner' }) !== null).toBe(offered)
  })

  test('CF3: once connected, a finished plan leads to its planner and focus moves there once', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'], shouldAdvanceTime: true })
    try {
      const finished = { ...(building as PlanState), steps: (building as PlanState).steps.map((step) => ({ ...step, status: 'done' as const })) }
      let connected = false
      serve(() => ({ plans: [entry(connected ? mine : null, finished)], starting: [] }), () => running, () => {
        connected = true
        return answer(204, null)
      })
      const { card } = await showCard()
      const group = await openPanel(card)
      fireEvent.click(within(group).getByRole('radio', { name: choiceOf(running[0]) }))
      fireEvent.click(within(card).getByRole('button', { name: 'Connect' }))

      await act(async () => { await vi.advanceTimersByTimeAsync(PlanRefreshMs + 100) })
      const open = await within(card).findByRole('button', { name: 'Open its planner in Sessions' })
      await waitFor(() => expect(document.activeElement).toBe(open))
      expect(within(card).getByText('Done')).toBeDefined()
    } finally {
      vi.useRealTimers()
    }
  })

  test('CP1: a list from an older Switchboard, with no plannerTerminal, offers Connect its planner and no link', async () => {
    const older: Partial<PlanEntry> = entry(null, a2)
    delete older.plannerTerminal
    serve(() => ({ plans: [older], starting: [] }))
    const { card } = await showCard()

    expect(within(card).getByRole('button', { name: 'Connect its planner' })).toBeDefined()
    expect(within(card).queryByRole('button', { name: 'Open its planner in Sessions' })).toBeNull()
  })

  test('CP1: a plannerTerminal that is neither a string nor null makes the list unreadable', async () => {
    serve(() => ({ plans: [{ ...entry(null), plannerTerminal: 7 }], starting: [] }))
    render(<PlanTabs sessions={(v) => <Overview view={v} live={[]} />} />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))

    expect(await screen.findByText('Could not read the plans.')).toBeDefined()
  })

  test('CP1, CP5: a plan whose known planner runs never offers it, and leads to that planner', async () => {
    serve(() => ({ plans: [entry(mine, a2)], starting: [] }))
    const { card } = await showCard()

    expect(within(card).queryByRole('button', { name: 'Connect its planner' })).toBeNull()
    fireEvent.click(within(card).getByRole('button', { name: 'Open its planner in Sessions' }))
    expect(await screen.findByText(`Opening ${mine}`)).toBeDefined() // CP5: the connected one, never the one plan.json names.
  })

  test('CP1, CP8: a plan whose known planner has ended says so and offers Connect its planner again', async () => {
    serve(() => ({ plans: [entry(mine, a2)], starting: [] }))
    const { card } = await showCard([named])

    expect(within(card).getByText('Its planner has ended.')).toBeDefined()
    expect(within(card).getByRole('button', { name: 'Connect its planner' })).toBeDefined()
  })

  test('CP2, CP3, CP12: the panel lists the running agents, the one the plan names first and marked, and chooses none', async () => {
    serve(() => ({ plans: [entry(null)], starting: [] }))
    const { card } = await showCard()

    const group = await openPanel(card)

    const choices = within(group).getAllByRole('radio') as HTMLInputElement[]
    expect(choices.map((c) => c.labels?.[0]?.textContent)).toEqual([choiceOf(running[1], true), choiceOf(running[0])])
    expect(choices.every((c) => !c.checked)).toBe(true)
    expect((within(card).getByRole('button', { name: 'Connect' }) as HTMLButtonElement).disabled).toBe(true)
  })

  test.each([
    ['waits for answers', 'Answer questions', s3],
    ['waits for an approval', 'Open its planner in Sessions', a2],
    ['is being worked on', 'Open its planner in Sessions', building],
  ])('CP4, CP15: Connect sends only the chosen terminal, once however often it is clicked; a plan that %s then focuses %s', async (_, action, fixture) => {
    let known: string | null = null
    const connects = serve(() => ({ plans: [entry(known, fixture)], starting: [] }), () => running, () => {
      known = mine
      return answer(204, null)
    })
    const { card } = await showCard()
    const group = await openPanel(card)
    fireEvent.click(within(group).getByRole('radio', { name: choiceOf(running[0]) }))

    const connect = within(card).getByRole('button', { name: 'Connect' })
    fireEvent.click(connect)
    fireEvent.click(connect)

    await waitFor(() => expect(within(card).queryByRole('radiogroup')).toBeNull())
    expect(connects).toEqual([{ terminal: mine }])
    const main = await within(card).findByRole('button', { name: action })
    await waitFor(() => expect(document.activeElement).toBe(main))
    expect(within(card).queryByRole('button', { name: 'Connect its planner' })).toBeNull()
  })

  test('CP15: focus waits for a read that shows the planner, moves once, and never on a later read', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'], shouldAdvanceTime: true })
    try {
      let reads = 0
      let connected = false
      serve(() => {
        if (connected) reads++
        // Read 1 began before the connect and shows no planner; read 2 and later show it.
        return { plans: [entry(connected && reads > 1 ? mine : null, building)], starting: [] }
      }, () => running, () => {
        connected = true
        return answer(204, null)
      })
      const { card } = await showCard()
      const group = await openPanel(card)
      fireEvent.click(within(group).getByRole('radio', { name: choiceOf(running[0]) }))
      fireEvent.click(within(card).getByRole('button', { name: 'Connect' }))
      await waitFor(() => expect(reads).toBe(1))

      await act(async () => { await vi.advanceTimersByTimeAsync(PlanRefreshMs + 100) })
      const open = await within(card).findByRole('button', { name: 'Open its planner in Sessions' })
      await waitFor(() => expect(document.activeElement).toBe(open))

      const elsewhere = screen.getByRole('tab', { name: /^Plan/ })
      elsewhere.focus()
      await act(async () => { await vi.advanceTimersByTimeAsync(PlanRefreshMs + 100) })
      await waitFor(() => expect(reads).toBeGreaterThanOrEqual(3))
      expect(document.activeElement).toBe(elsewhere)
    } finally {
      vi.useRealTimers()
    }
  })

  test('CP15: on a reconnect, focus waits for the read that shows the new planner, not the old one that ended', async () => {
    let known = mine
    let release = () => {}
    const held = new Promise<void>((resolve) => { release = resolve })
    serve(() => ({ plans: [entry(known, building)], starting: [] }), () => running, () => {
      known = named
      return answer(204, null)
    })
    const served = fetch as unknown as (url: string, init?: RequestInit) => Promise<unknown>
    vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
      if (url === '/api/plans' && known === named) await held // The read after Connect arrives later.
      return served(url, init)
    }))
    const { card } = await showCard([named]) // Its recorded planner, mine, has ended.
    const focus = vi.spyOn(HTMLElement.prototype, 'focus')
    const group = await openPanel(card)
    fireEvent.click(within(group).getByRole('radio', { name: /^Codex in Switchboard/ }))
    focus.mockClear()

    fireEvent.click(within(card).getByRole('button', { name: 'Connect' }))
    await waitFor(() => expect(within(card).queryByRole('radiogroup')).toBeNull())
    await act(async () => { await new Promise((resolve) => setTimeout(resolve, 50)) }) // Renders with the old planner first.
    expect(focus).not.toHaveBeenCalled()
    release()

    const open = await within(card).findByRole('button', { name: 'Open its planner in Sessions' })
    await waitFor(() => expect(document.activeElement).toBe(open))
    expect(focus).toHaveBeenCalledTimes(1)
  })

  test.each([
    ['Archive', 'You can restore the plan later.'],
    ['Delete', 'Its plan files are removed for good. The project folder is not touched.'],
  ])('CP18: %s on a plan with no recorded planner says it cannot end it, never that it will', async (action, kept) => {
    serve(() => ({ plans: [entry(null, building)], starting: [] }))
    const { card } = await showCard()

    fireEvent.click(within(card).getByRole('button', { name: action }))

    const ask = within(card).getByRole('group', { name: `${action} this plan?` })
    expect(ask.textContent).toContain(kept)
    expect(ask.textContent).toContain("Switchboard doesn't know this plan's planner. End it yourself in Sessions first.")
    expect(ask.textContent).not.toContain('planner is ended')
  })

  test.each([undefined, null, mine])('CP18: archived Delete reflects the private planner metadata %s', async (plannerTerminal) => {
    serve(() => ({ plans: [], archived: [{ id: 'old-plan', idea: 'Old plan', plannerTerminal }] }))
    render(<PlanTabs sessions={(v) => <Overview view={v} live={[]} />} />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    fireEvent.click(await screen.findByRole('button', { name: 'Archived (1)' }))
    const list = within(screen.getByRole('list', { name: 'Archived plans' }))
    fireEvent.click(list.getByRole('button', { name: 'Delete' }))
    const text = list.getByRole('group', { name: 'Delete this plan?' }).textContent!
    expect(text.includes("Switchboard doesn't know this plan's planner. End it yourself in Sessions first.")).toBe(plannerTerminal == null)
    expect(text.includes('planner is ended')).toBe(plannerTerminal != null)
  })

  test.each([7, {}, [], false, true])('CP18: malformed archived planner metadata %s makes the list unreadable', async (plannerTerminal) => {
    serve(() => ({ plans: [], archived: [{ id: 'old-plan', idea: 'Old plan', plannerTerminal }] }))
    render(<PlanTabs sessions={(v) => <Overview view={v} live={[]} />} />)
    fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
    expect(await screen.findByText('Could not read the plans.')).toBeDefined()
  })

  test('CP7: a send to a plan whose planner is not known says how to fix it', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => answer(202, {
      sent: 1, notice: 'plannerUnknown', message: "Saved. Switchboard does not know this plan's planner: connect it from the plan's card.",
    })))

    expect(await sendReplies('plant-care', 7, [{ kind: 'answer', target: 'Q-07', text: 'x' }])).toEqual({
      notice: 'plannerUnknown', message: "Saved. Switchboard does not know this plan's planner: connect it from the plan's card.",
    })
  })

  test('CP15: the panel takes focus; Cancel and Escape close it and give focus back to Connect its planner', async () => {
    serve(() => ({ plans: [entry(null)], starting: [] }))
    const { card } = await showCard()

    for (const close of ['Cancel', 'Escape']) {
      const group = await openPanel(card)
      await waitFor(() => expect(document.activeElement).toBe(within(group).getAllByRole('radio')[0]))
      if (close === 'Cancel') fireEvent.click(within(card).getByRole('button', { name: 'Cancel' }))
      else fireEvent.keyDown(document.activeElement as Element, { key: 'Escape' })
      await waitFor(() => expect(within(card).queryByRole('radiogroup')).toBeNull())
      expect(document.activeElement).toBe(within(card).getByRole('button', { name: 'Connect its planner' }))
    }
  })

  test('CP15: a refusal is shown in the panel, which stays open with the choice kept', async () => {
    serve(() => ({ plans: [entry(null)], starting: [] }), () => running,
      () => answer(409, { error: 'That terminal is already the planner of another plan.' }))
    const { card } = await showCard()
    const group = await openPanel(card)
    const choice = within(group).getByRole('radio', { name: choiceOf(running[0]) }) as HTMLInputElement
    fireEvent.click(choice)

    fireEvent.click(within(card).getByRole('button', { name: 'Connect' }))

    expect((await within(card).findByRole('alert')).textContent).toBe('That terminal is already the planner of another plan.')
    expect(within(card).getByRole('radiogroup')).toBeDefined()
    expect(choice.checked).toBe(true)
    expect((within(card).getByRole('button', { name: 'Connect' }) as HTMLButtonElement).disabled).toBe(false)
  })

  test('CP15: a chosen terminal that ends while the panel is open is dropped and the choice cleared', async () => {
    serve(() => ({ plans: [entry(null)], starting: [] }))
    const { card, view } = await showCard()
    const group = await openPanel(card)
    fireEvent.click(within(group).getByRole('radio', { name: choiceOf(running[0]) }))

    await act(async () => {
      view.rerender(<PlanTabs sessions={(v) => <Overview view={v} live={[named]} />} />)
    })

    await waitFor(() => expect(within(group).queryByRole('radio', { name: choiceOf(running[0]) })).toBeNull())
    expect((within(group).getAllByRole('radio') as HTMLInputElement[]).every((c) => !c.checked)).toBe(true)
    expect((within(card).getByRole('button', { name: 'Connect' }) as HTMLButtonElement).disabled).toBe(true)
  })

  test('CP15: while the terminals cannot be read, the panel says so and offers no choice', async () => {
    serve(() => ({ plans: [entry(null)], starting: [] }), () => null)
    const { card } = await showCard()

    fireEvent.click(within(card).getByRole('button', { name: 'Connect its planner' }))

    expect(await within(card).findByText("Switchboard could not read its terminals. Try again.")).toBeDefined()
    expect(within(card).queryByRole('radio')).toBeNull()
    expect((within(card).getByRole('button', { name: 'Connect' }) as HTMLButtonElement).disabled).toBe(true)
  })
})

test('CP15: saving a connection prevents cancel, Escape and changing the terminal', async () => {
  let finish!: (value: ReturnType<typeof answer>) => void
  const pending = new Promise<ReturnType<typeof answer>>((resolve) => { finish = resolve })
  serve(() => ({ plans: [entry(null)], starting: [] }), () => running, () => pending as unknown as ReturnType<typeof answer>)
  const { card } = await showCard()
  await openPanel(card)
  const radio = within(card).getByRole('radio', { name: choiceOf(running[0]) })
  fireEvent.click(radio)
  fireEvent.click(within(card).getByRole('button', { name: 'Connect' }))
  expect(within(card).getByRole('button', { name: 'Cancel' }).hasAttribute('disabled')).toBe(true)
  for (const choice of within(card).getAllByRole('radio')) expect(choice.hasAttribute('disabled')).toBe(true)
  fireEvent.keyDown(radio, { key: 'Escape' })
  expect(within(card).getByRole('radiogroup')).toBeDefined()
  await act(async () => finish(answer(409, { error: 'Try again.' })))
  expect((await within(card).findByRole('alert')).textContent).toBe('Try again.')
  cleanup()
  vi.unstubAllGlobals()
})
