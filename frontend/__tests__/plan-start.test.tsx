import { afterEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { PlanTabs, PlanRefreshMs } from '../app/_plan/PlanTabs'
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
  test('PIF1 an expired session removes the example and its Tab completion seed', async () => {
    vi.useFakeTimers({shouldAdvanceTime:true})
    try {
      const fetcher = vi.fn().mockResolvedValue(answer(200, {plans:[existing],folderExample:'/home/me/Projects/'}))
      vi.stubGlobal('fetch', fetcher)
      const form = await openForm()
      expect(form.textContent).toContain('/home/me/Projects/')
      fetcher.mockResolvedValue(answer(401, {}))
      await act(() => vi.advanceTimersByTimeAsync(PlanRefreshMs))
      expect(form.textContent).not.toContain('/home/me/Projects/')
      const input = within(form).getByRole('textbox', {name:'Folder'})
      input.focus()
      expect(fireEvent.keyDown(input, {key:'Tab', code:'Tab'})).toBe(true)
      expect(input).toHaveProperty('value','')
    } finally { vi.useRealTimers() }
  })
  test.each([['Folder', '/Users/me/Projects/'], ['Create it in', '/home/me/Projects/']])('PIF1 PIF2 PIF3 keyboard completion in %s', async (name, example) => {
    const folders = [example + 'alpha', example + 'beta']
    const fetcher = vi.fn(async (url: string) => url === '/api/plans'
      ? answer(200, {plans:[existing], folderExample:example}) : answer(200, {folders}))
    vi.stubGlobal('fetch', fetcher)
    const form = await openForm()
    if (name !== 'Folder') {
      fireEvent.click(screen.getByLabelText('New project'))
      expect(form.textContent).toContain('plant-care')
      expect(form.textContent).toContain('owner/name')
    }
    expect(form.querySelector('[placeholder]')).toBeNull()
    const input = screen.getByRole('textbox', {name, description:/Tab.*Escape/i})
    expect(document.getElementById(input.getAttribute('aria-describedby')!)?.textContent).toContain(example)
    expect(input).toHaveProperty('value', '')
    expect(form.textContent).toContain(example)
    input.focus()
    const key = (code:string) => fireEvent.keyDown(input, {key:code, code})
    key('Tab')
    await screen.findByText(folders[0])
    expect(input).toHaveProperty('value', example)
    expect(fetcher.mock.calls.at(-1)?.[0]).toBe('/api/folders?path=' + encodeURIComponent(example))
    expect(key('Enter')).toBe(false)
    expect(input).toHaveProperty('value', example)
    expect(screen.getByText(folders[0])).toBeDefined()
    key('Escape')
    key('Escape')
    expect(screen.queryByText(folders[0])).toBeNull()
    expect(document.activeElement).toBe(input)
    expect(input).toHaveProperty('value', example)
    expect(key('Tab')).toBe(true)
    type(input, example + 'a')
    key('Tab')
    await screen.findByText(folders[0])
    key('ArrowDown')
    key('ArrowDown')
    key('ArrowUp')
    const code = name === 'Folder' ? 'Enter' : 'NumpadEnter'
    expect(fireEvent.keyDown(input, {key:'Enter', code})).toBe(false)
    expect(input).toHaveProperty('value', folders[0] + '/')
    expect(screen.queryByText(folders[0])).toBeNull()
    expect(fireEvent.keyDown(input, {key:'Tab', code:'Tab', shiftKey:true})).toBe(true)
    expect(form.isConnected).toBe(true)
  })

  test.each(['unchanged','Escape','outside','edit','switch','blur','close'])('PIF3 PIF4 delayed completion after %s', async action => {
    const pending: (() => void)[] = []
    const lookup = vi.fn(() => new Promise(resolve => {
      pending.push(() => resolve(answer(200, {folders:['/home/a','/home/b']})))
    }))
    vi.stubGlobal('fetch', (url:string) => url === '/api/plans' ? answer(200, {plans:[existing]}) : lookup())
    await openForm()
    const input = screen.getByRole('textbox', {name:'Folder'})
    input.focus()
    type(input, '/home/')
    for (let i=0;i<2;i++) fireEvent.keyDown(input, {key:'Tab', code:'Tab'})
    expect(lookup).toHaveBeenCalledTimes(1)
    expect(fireEvent.keyDown(input, {key:'Enter',code:'NumpadEnter'})).toBe(false)
    if (action === 'Escape') fireEvent.keyDown(input, {key:'Escape',code:'Escape'})
    if (action === 'outside') fireEvent.pointerDown(document.body)
    if (action === 'blur') { input.blur(); input.focus() }
    if (action === 'close') fireEvent.click(screen.getByText('Cancel'))
    if (action === 'edit') { type(input, '/home/c'); type(input, '/home/') }
    if (action === 'switch') {
      fireEvent.click(screen.getByLabelText('New project'))
      fireEvent.click(screen.getByLabelText('Existing folder'))
    }
    await act(async () => pending[0]())
    if (action === 'unchanged') {
      expect(screen.getByText('/home/a')).toBeDefined()
      fireEvent.pointerDown(document.body)
    }
    expect(screen.queryByText('/home/a')).toBeNull()
  })

  test.each([200,500])('PIF1 PIF2 without an example manual completion handles %i', async status => {
    vi.stubGlobal('fetch', (url:string) => url === '/api/plans' ? answer(200,{plans:[existing]}) : answer(status,{folders:[]}))
    await openForm()
    const input = screen.getByRole('textbox', {name:'Folder'})
    input.focus()
    expect(fireEvent.keyDown(input,{key:'Tab',code:'Tab'})).toBe(true)
    type(input,'/home/no-match')
    fireEvent.keyDown(input,{key:'Tab',code:'Tab'})
    await screen.findByText(status === 200 ? /No folder matches/ : /Could not read/)
    expect(input).toHaveProperty('value','/home/no-match')
    type(input,'/home/edit')
    expect(input).toHaveProperty('value','/home/edit')
  })
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('the form asks for the idea, the repository and the planner; Claude Code is the planner', async () => {
    serve()
    const form = await openForm()

    expect(within(form).getByRole('textbox', { name: 'Your idea' })).toBeDefined()
    expect(within(form).getByRole('radio', { name: 'Existing folder' })).toHaveProperty('checked', true)
    expect(within(form).getByRole('radio', { name: 'New project' })).toHaveProperty('checked', false)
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

  // #197, B1 (Simon): a new project is a folder; naming its GitHub repository is optional and empty by default.
  test.each([
    ['without a GitHub repository', '', null],
    ['with its GitHub repository named', 'simonholmes001/plant-care', 'simonholmes001/plant-care'],
    ['with a GitHub repository whose name starts with a dot', 'acme/.github', 'acme/.github'],
  ])('a new project is a folder created where Simon chooses, shown before Start, %s', async (_, github, name) => {
    const fetchMock = serve()
    const form = await openForm()

    type(within(form).getByRole('textbox', { name: 'Your idea' }), 'A plant care app.')
    fireEvent.click(within(form).getByRole('radio', { name: 'New project' }))
    expect(within(form).queryByRole('textbox', { name: 'Folder' })).toBeNull()
    type(within(form).getByRole('textbox', { name: 'Create it in' }), '/Users/simon/Projects/')
    type(within(form).getByRole('textbox', { name: 'Folder name' }), 'plant-care')
    expect(within(form).getByRole('textbox', { name: 'GitHub repository (optional)' })).toHaveProperty('value', '')
    type(within(form).getByRole('textbox', { name: 'GitHub repository (optional)' }), github)
    // The folder to be made is shown before anything is created (#170).
    expect(within(form).getByText('/Users/simon/Projects/plant-care').closest('p')?.textContent)
      .toBe('Switchboard creates /Users/simon/Projects/plant-care and starts the planner there.')
    fireEvent.click(within(form).getByRole('button', { name: 'Start' }))

    await waitFor(() => expect(posts(fetchMock)).toHaveLength(1))
    expect(JSON.parse(posts(fetchMock)[0][1]?.body as string).repository)
      .toEqual({ path: '/Users/simon/Projects/plant-care', name, isNew: true })
  })

  test('the folder a new project is created in completes with Tab, like the existing folder', async () => {
    const fetchMock = serve()
    fetchMock.mockImplementation(async (url: string, init?: RequestInit) => {
      if (url.startsWith('/api/folders?')) return answer(200, { folders: ['/Users/simon/Projects'] })
      if (url !== '/api/plans') return answer(404, {})
      return (init?.method ?? 'GET') === 'POST' ? answer(201, existing) : answer(200, { plans: [existing] })
    })
    const form = await openForm()
    fireEvent.click(within(form).getByRole('radio', { name: 'New project' }))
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
    // #197 rules: the form refuses what Switchboard refuses, in the same words where it has them.
    ['a new project with no folder name', 'Folder name', '', "Name the new project's folder, without /."],
    ['a folder name that is a path', 'Folder name', 'games/two', "Name the new project's folder, without /."],
    ['a folder name that is a dot folder', 'Folder name', '..', "Name the new project's folder, without /."],
    ['a folder name starting with -', 'Folder name', '-rf', 'Choose a folder name that does not start with -.'],
    ['a folder name past 255 bytes', 'Folder name', 'é'.repeat(128), 'Choose a shorter folder name: at most 255 bytes.'],
    ['a GitHub repository without its owner', 'GitHub repository (optional)', 'plant-care', "Name the GitHub repository as owner/name, for example tinyrobotcompany/plant-care, or leave it empty."],
    ['a GitHub repository named as a dot folder', 'GitHub repository (optional)', 'acme/..', "Name the GitHub repository as owner/name, for example tinyrobotcompany/plant-care, or leave it empty."],
    ['a GitHub owner starting with -', 'GitHub repository (optional)', '-R/plant-care', "Name the GitHub repository as owner/name, for example tinyrobotcompany/plant-care, or leave it empty."],
    ['a GitHub name starting with -', 'GitHub repository (optional)', 'acme/--help', "Name the GitHub repository as owner/name, for example tinyrobotcompany/plant-care, or leave it empty."],
    ['a new project whose folder would be past 1,024 characters', 'Create it in', '/' + 'p'.repeat(1020), 'Choose a folder with a shorter path: at most 1,024 characters.'],
    ['a new project with no folder to create it in', 'Create it in', '', 'Type the full path of the folder to create it in, starting with /.'],
    ['a new project in a relative folder', 'Create it in', 'Projects', 'Type the full path of the folder to create it in, starting with /.'],
  ])('%s is refused before anything is posted', async (_, field, value, message) => {
    const fetchMock = serve()
    const form = await openForm()

    type(within(form).getByRole('textbox', { name: 'Your idea' }), 'A plant care app.')
    if (field !== 'Folder') {
      fireEvent.click(within(form).getByRole('radio', { name: 'New project' }))
      type(within(form).getByRole('textbox', { name: 'Create it in' }), '/Users/simon/Projects')
      type(within(form).getByRole('textbox', { name: 'Folder name' }), 'plant-care')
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
