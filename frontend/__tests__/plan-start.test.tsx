import { afterEach, describe, expect, test, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { PlanTabs } from '../app/_plan/PlanTabs'
import { SignedIn } from './support/signedIn'
import type { PlanEntry, PlanState } from '../app/_plan/api'
// A contract fixture plan (docs/contracts/plan-state.md), valid against plan-state.schema.json.
import building from '../../test/fixtures/plan/good/switchboard-build/plan.json'

const existing: PlanEntry = { plan: building as PlanState, workflow: null }
const answer = (status: number, body: unknown) => ({ ok: status >= 200 && status < 300, status, json: () => Promise.resolve(body) })

/** Switchboard listing one plan and answering POST /api/plans as `start` says. */
function serve(start: () => ReturnType<typeof answer> | Promise<ReturnType<typeof answer>> = () => answer(201, existing)) {
  const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
    if (url !== '/api/plans') return answer(404, {})
    return (init?.method ?? 'GET') === 'POST' ? start() : answer(200, { plans: [existing] })
  })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

const posts = (fetchMock: ReturnType<typeof serve>) => fetchMock.mock.calls.filter(([, init]) => init?.method === 'POST')
const lists = (fetchMock: ReturnType<typeof serve>) => fetchMock.mock.calls.filter(([, init]) => (init?.method ?? 'GET') === 'GET')

async function openForm() {
  render(<PlanTabs sessions={(view) => <SignedIn view={view} />} />)
  fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
  await screen.findByText('example/switchboard')
  fireEvent.click(screen.getByRole('button', { name: 'New plan' }))
  return screen.getByRole('form', { name: 'Start a plan' })
}

const type = (field: HTMLElement, value: string) => fireEvent.change(field, { target: { value } })

describe('starting a plan from the Plan tab (PIX-01)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('the form asks for the idea, the repository and the planner; Claude Code is the planner', async () => {
    serve()
    const form = await openForm()

    expect(within(form).getByRole('textbox', { name: 'Your idea' })).toBeDefined()
    expect(within(form).getByRole('radio', { name: 'Existing folder' })).toHaveProperty('checked', true)
    expect(within(form).getByRole('radio', { name: 'New repository' })).toHaveProperty('checked', false)
    expect(within(form).getByRole('radio', { name: 'Claude Code' })).toHaveProperty('checked', true)
    // The Codex planner comes later (PRD D-02), so it is shown but cannot be chosen yet.
    expect(within(form).getByRole('radio', { name: /Codex/ })).toHaveProperty('disabled', true)
    // The folders of the plans already listed can be picked.
    fireEvent.click(within(form).getByRole('button', { name: '/Users/example/demo-project' }))
    expect(within(form).getByRole('textbox', { name: 'Folder' })).toHaveProperty('value', '/Users/example/demo-project')
  })

  test('Start posts the idea, an existing folder and the planner, then lists the plans again', async () => {
    const fetchMock = serve()
    const form = await openForm()

    type(within(form).getByRole('textbox', { name: 'Your idea' }), '  An offline mode for Voxa.  ')
    type(within(form).getByRole('textbox', { name: 'Folder' }), '/Users/simon/Projects/Voxa/')
    fireEvent.click(within(form).getByRole('button', { name: 'Start' }))

    await waitFor(() => expect(screen.queryByRole('form', { name: 'Start a plan' })).toBeNull())
    const [[url, init]] = posts(fetchMock)
    expect(url).toBe('/api/plans')
    expect(init?.credentials).toBe('same-origin')
    expect(JSON.parse(init?.body as string)).toEqual({
      idea: 'An offline mode for Voxa.',
      repository: { path: '/Users/simon/Projects/Voxa', name: null, isNew: false },
      agent: 'claudeCode',
    })
    expect(lists(fetchMock).length).toBeGreaterThanOrEqual(2)
  })

  test('a new repository is named owner/name and created in a folder Simon chooses, shown before Start', async () => {
    const fetchMock = serve()
    const form = await openForm()

    type(within(form).getByRole('textbox', { name: 'Your idea' }), 'A plant care app.')
    fireEvent.click(within(form).getByRole('radio', { name: 'New repository' }))
    expect(within(form).queryByRole('textbox', { name: 'Folder' })).toBeNull()
    type(within(form).getByRole('textbox', { name: 'Create it in' }), '/Users/simon/Projects/')
    type(within(form).getByRole('textbox', { name: 'Repository name' }), 'simonholmes001/plant-care')
    // The folder to be made is shown before anything is created (#170).
    expect(within(form).getByText('/Users/simon/Projects/plant-care').closest('p')?.textContent)
      .toBe('Switchboard creates /Users/simon/Projects/plant-care and starts the planner there.')
    fireEvent.click(within(form).getByRole('button', { name: 'Start' }))

    await waitFor(() => expect(posts(fetchMock)).toHaveLength(1))
    expect(JSON.parse(posts(fetchMock)[0][1]?.body as string).repository)
      .toEqual({ path: '/Users/simon/Projects/plant-care', name: 'simonholmes001/plant-care', isNew: true })
  })

  test('the folder a new repository is created in completes with Tab, like the existing folder', async () => {
    const fetchMock = serve()
    fetchMock.mockImplementation(async (url: string, init?: RequestInit) => {
      if (url.startsWith('/api/folders?')) return answer(200, { folders: ['/Users/simon/Projects'] })
      if (url !== '/api/plans') return answer(404, {})
      return (init?.method ?? 'GET') === 'POST' ? answer(201, existing) : answer(200, { plans: [existing] })
    })
    const form = await openForm()
    fireEvent.click(within(form).getByRole('radio', { name: 'New repository' }))
    const parent = within(form).getByRole('textbox', { name: 'Create it in' })
    type(parent, '/Users/simon/Proj')
    parent.focus()

    fireEvent.keyDown(parent, { key: 'Tab', code: 'Tab' })

    await waitFor(() => expect(parent).toHaveProperty('value', '/Users/simon/Projects/'))
  })

  test.each([
    ['an empty idea', '', 'Type your idea first.'],
    ['an idea of blanks only', '   \n ', 'Type your idea first.'],
    ['an idea over 4,000 characters', 'x'.repeat(4001), 'Keep the idea to 4,000 characters; it has 4,001.'],
  ])('%s is refused before anything is posted', async (_, idea, message) => {
    const fetchMock = serve()
    const form = await openForm()

    type(within(form).getByRole('textbox', { name: 'Your idea' }), idea)
    type(within(form).getByRole('textbox', { name: 'Folder' }), '/Users/simon/Projects/Voxa')
    fireEvent.click(within(form).getByRole('button', { name: 'Start' }))

    const idea_ = within(form).getByRole('textbox', { name: 'Your idea' })
    expect(within(form).getByText(message)).toBeDefined()
    expect(idea_.getAttribute('aria-invalid')).toBe('true')
    expect(document.getElementById(idea_.getAttribute('aria-describedby')!.split(' ')[0])?.textContent).toBe(message)
    expect(posts(fetchMock)).toHaveLength(0)
  })

  test('an idea of exactly 4,000 characters is accepted', async () => {
    const fetchMock = serve()
    const form = await openForm()

    type(within(form).getByRole('textbox', { name: 'Your idea' }), 'x'.repeat(4000))
    type(within(form).getByRole('textbox', { name: 'Folder' }), '/Users/simon/Projects/Voxa')
    fireEvent.click(within(form).getByRole('button', { name: 'Start' }))

    await waitFor(() => expect(posts(fetchMock)).toHaveLength(1))
  })

  test.each([
    ['no folder', 'Folder', '', 'Type the full path of the folder, starting with /.'],
    ['a relative folder', 'Folder', 'Projects/Voxa', 'Type the full path of the folder, starting with /.'],
    ['a new repository without its owner', 'Repository name', 'plant-care', 'Name the new repository as owner/name.'],
    ['a new repository named as a dot folder', 'Repository name', 'acme/..', 'Name the new repository as owner/name.'],
    ['a new repository whose folder would be past 1,024 characters', 'Create it in', '/' + 'p'.repeat(1020), 'Choose a folder with a shorter path: at most 1,024 characters.'],
    ['a new repository with no folder to create it in', 'Create it in', '', 'Type the full path of the folder to create it in, starting with /.'],
    ['a new repository in a relative folder', 'Create it in', 'Projects', 'Type the full path of the folder to create it in, starting with /.'],
  ])('%s is refused before anything is posted', async (_, field, value, message) => {
    const fetchMock = serve()
    const form = await openForm()

    type(within(form).getByRole('textbox', { name: 'Your idea' }), 'A plant care app.')
    if (field !== 'Folder') {
      fireEvent.click(within(form).getByRole('radio', { name: 'New repository' }))
      type(within(form).getByRole('textbox', { name: 'Create it in' }), '/Users/simon/Projects')
      type(within(form).getByRole('textbox', { name: 'Repository name' }), 'simonholmes001/plant-care')
    }
    type(within(form).getByRole('textbox', { name: field }), value)
    fireEvent.click(within(form).getByRole('button', { name: 'Start' }))

    expect(within(form).getByText(message)).toBeDefined()
    expect(within(form).getByRole('textbox', { name: field }).getAttribute('aria-invalid')).toBe('true')
    expect(posts(fetchMock)).toHaveLength(0)
  })

  test('a refusal from Switchboard is shown next to the form, which keeps what was typed', async () => {
    serve(() => answer(400, { error: 'The folder /Users/simon/Projects/Nope does not exist.' }))
    const form = await openForm()

    type(within(form).getByRole('textbox', { name: 'Your idea' }), 'A plant care app.')
    type(within(form).getByRole('textbox', { name: 'Folder' }), '/Users/simon/Projects/Nope')
    fireEvent.click(within(form).getByRole('button', { name: 'Start' }))

    expect((await within(form).findByRole('alert')).textContent).toBe('The folder /Users/simon/Projects/Nope does not exist.')
    expect(within(form).getByRole('textbox', { name: 'Your idea' })).toHaveProperty('value', 'A plant care app.')
    expect(within(form).getByRole('button', { name: 'Start' })).toHaveProperty('disabled', false)
  })

  test('a refusal without a reason, or no answer at all, still says what happened', async () => {
    let reply: () => Promise<ReturnType<typeof answer>> = () => Promise.resolve({ ok: false, status: 503, json: () => Promise.reject(new Error('no JSON')) })
    serve(() => reply())
    const form = await openForm()
    type(within(form).getByRole('textbox', { name: 'Your idea' }), 'A plant care app.')
    type(within(form).getByRole('textbox', { name: 'Folder' }), '/Users/simon/Projects/Voxa')

    fireEvent.click(within(form).getByRole('button', { name: 'Start' }))
    expect((await within(form).findByRole('alert')).textContent).toBe('Switchboard is busy. Wait a moment, then try again.')

    reply = () => Promise.reject(new TypeError('Failed to fetch'))
    fireEvent.click(within(form).getByRole('button', { name: 'Start' }))
    await waitFor(() => expect(within(form).getByRole('alert').textContent).toBe('Could not reach Switchboard.'))
  })

  test('Start acts once: it is disabled while the plan is being started', async () => {
    let finish: (value: ReturnType<typeof answer>) => void = () => {}
    const fetchMock = serve(() => new Promise((resolve) => { finish = resolve }))
    const form = await openForm()
    type(within(form).getByRole('textbox', { name: 'Your idea' }), 'A plant care app.')
    type(within(form).getByRole('textbox', { name: 'Folder' }), '/Users/simon/Projects/Voxa')

    fireEvent.click(within(form).getByRole('button', { name: 'Start' }))
    fireEvent.click(within(form).getByRole('button', { name: 'Starting…' }))

    expect(within(form).getByRole('button', { name: 'Starting…' })).toHaveProperty('disabled', true)
    expect(posts(fetchMock)).toHaveLength(1)
    finish(answer(201, existing))
    await waitFor(() => expect(screen.queryByRole('form', { name: 'Start a plan' })).toBeNull())
  })

  test('Cancel closes the form without posting', async () => {
    const fetchMock = serve()
    await openForm()

    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }))

    expect(screen.queryByRole('form', { name: 'Start a plan' })).toBeNull()
    expect(posts(fetchMock)).toHaveLength(0)
  })

  test('Start acts once even when the form is sent twice before Switchboard answers (PIX-09)', async () => {
    let finish: (value: ReturnType<typeof answer>) => void = () => {}
    const fetchMock = serve(() => new Promise((resolve) => { finish = resolve }))
    const form = await openForm()
    type(within(form).getByRole('textbox', { name: 'Your idea' }), 'A plant care app.')
    type(within(form).getByRole('textbox', { name: 'Folder' }), '/Users/simon/Projects/Voxa')

    fireEvent.submit(form)
    fireEvent.submit(form)

    expect(posts(fetchMock)).toHaveLength(1)
    finish(answer(201, existing))
    await waitFor(() => expect(screen.queryByRole('form', { name: 'Start a plan' })).toBeNull())
  })

  test('a plan started with an answer that has no body still counts as started, so it is not started twice', async () => {
    serve(() => ({ ok: true, status: 201, json: () => Promise.reject(new SyntaxError('Unexpected end of JSON input')) }))
    const form = await openForm()
    type(within(form).getByRole('textbox', { name: 'Your idea' }), 'A plant care app.')
    type(within(form).getByRole('textbox', { name: 'Folder' }), '/Users/simon/Projects/Voxa')

    fireEvent.click(within(form).getByRole('button', { name: 'Start' }))

    await waitFor(() => expect(screen.queryByRole('form', { name: 'Start a plan' })).toBeNull())
  })

  test('a Start the server never answers is given up, and the form says to look in Sessions before trying again', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    try {
      serve(() => new Promise(() => {}))
      vi.stubGlobal('fetch', vi.fn((url: string, init?: RequestInit) => {
        if ((init?.method ?? 'GET') === 'GET') return Promise.resolve(answer(200, { plans: [existing] }))
        return new Promise((_resolve, reject) => init?.signal?.addEventListener('abort', () => reject(new DOMException('aborted', 'AbortError'))))
      }))
      const form = await openForm()
      type(within(form).getByRole('textbox', { name: 'Your idea' }), 'A plant care app.')
      type(within(form).getByRole('textbox', { name: 'Folder' }), '/Users/simon/Projects/Voxa')
      fireEvent.click(within(form).getByRole('button', { name: 'Start' }))

      await vi.advanceTimersByTimeAsync(30_000)

      await waitFor(() => expect(within(form).getByRole('alert').textContent).toBe('Switchboard did not answer. The plan may still be starting: look in Sessions for its planner before starting again.'))
      expect(within(form).getByRole('button', { name: 'Cancel' })).toHaveProperty('disabled', false)
    } finally {
      vi.useRealTimers()
    }
  })

  test('a refusal whose reason never arrives is given up too, so the form can be closed', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    try {
      vi.stubGlobal('fetch', vi.fn((_url: string, init?: RequestInit) => {
        if ((init?.method ?? 'GET') === 'GET') return Promise.resolve(answer(200, { plans: [existing] }))
        const stalled = new Promise((_resolve, reject) => init?.signal?.addEventListener('abort', () => reject(new DOMException('aborted', 'AbortError'))))
        return Promise.resolve({ ok: false, status: 500, json: () => stalled })
      }))
      const form = await openForm()
      type(within(form).getByRole('textbox', { name: 'Your idea' }), 'A plant care app.')
      type(within(form).getByRole('textbox', { name: 'Folder' }), '/Users/simon/Projects/Voxa')
      fireEvent.click(within(form).getByRole('button', { name: 'Start' }))

      await vi.advanceTimersByTimeAsync(30_000)

      await waitFor(() => expect(within(form).getByRole('alert').textContent).toBe('Switchboard did not answer. The plan may still be starting: look in Sessions for its planner before starting again.'))
    } finally {
      vi.useRealTimers()
    }
  })
})
