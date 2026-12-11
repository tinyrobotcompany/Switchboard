import { afterEach, describe, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { OverviewView } from '../app/_overview/SessionOverview'
import { buildOverview } from '../app/_overview/overview'

// Simon, 2026-12-10: Tab in the project folder of New agent must complete the folder, as in a shell.
function openDialog(folders: Record<string, string[]>) {
  const fetchMock = vi.fn((url: string) => {
    const typed = decodeURIComponent(new URL(url, 'http://127.0.0.1').searchParams.get('path') ?? '')
    return Promise.resolve({ ok: true, status: 200, json: () => Promise.resolve({ folders: folders[typed] ?? [] }) })
  })
  vi.stubGlobal('fetch', fetchMock)
  render(<OverviewView overview={buildOverview([], new Date())} status="live" />)
  fireEvent.click(screen.getByRole('button', { name: 'New agent' }))
  const dialog = screen.getByRole('dialog', { name: 'New agent' })
  const field = within(dialog).getByRole('textbox', { name: 'Project folder' }) as HTMLInputElement
  const type = (text: string) => fireEvent.change(field, { target: { value: text } })
  const tab = () => fireEvent.keyDown(field, { key: 'Tab' })
  return { dialog, field, type, tab, fetchMock }
}

describe('Tab completes the project folder', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('one match completes the folder and adds a slash, to go on typing', async () => {
    const { field, type, tab } = openDialog({ '/Users/simon/Projects/Wea': ['/Users/simon/Projects/Weather_Station'] })
    type('/Users/simon/Projects/Wea')

    tab()

    await waitFor(() => expect(field.value).toBe('/Users/simon/Projects/Weather_Station/'))
    expect(document.activeElement).toBe(field) // Still typing in the folder.
  })

  test('several matches complete their shared part and are listed to choose from', async () => {
    const { dialog, field, type, tab } = openDialog({
      '/Users/simon/Projects/s': ['/Users/simon/Projects/skills', '/Users/simon/Projects/skills-validation'],
    })
    type('/Users/simon/Projects/s')

    tab()

    await waitFor(() => expect(field.value).toBe('/Users/simon/Projects/skills'))
    const matches = within(dialog).getByRole('list', { name: 'Matching folders' })
    fireEvent.click(within(matches).getByRole('button', { name: '/Users/simon/Projects/skills-validation' }))
    expect(field.value).toBe('/Users/simon/Projects/skills-validation/')
  })

  test('the pop-up opens with the folder field active, ready to type in', () => {
    const { field } = openDialog({})

    expect(document.activeElement).toBe(field)
  })

  // Simon, 2026-12-11: Tab must never jump out of the folder field to the list below it.
  test('with nothing to complete, Tab stays in the field, keeps the text and says so', async () => {
    const { dialog, field, type, tab } = openDialog({})
    type('/Users/simon/Nothing')

    expect(tab()).toBe(false) // The browser does not move focus.

    expect(await within(dialog).findByText('No folder matches.')).toBeDefined()
    expect(document.activeElement).toBe(field)
    expect(field.value).toBe('/Users/simon/Nothing')
  })

  test('an empty field stays put on Tab without asking; Shift+Tab still goes back as usual', () => {
    const { field, fetchMock } = openDialog({})

    expect(fireEvent.keyDown(field, { key: 'Tab' })).toBe(false)
    expect(document.activeElement).toBe(field)
    fireEvent.change(field, { target: { value: '/Users/simon/x' } })
    expect(fireEvent.keyDown(field, { key: 'Tab', shiftKey: true })).toBe(true)
    expect(fetchMock).not.toHaveBeenCalled()
  })

  test('when Switchboard refuses the request, Tab stays and says why', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 401, json: () => Promise.resolve({}) }))
    render(<OverviewView overview={buildOverview([], new Date())} status="live" />)
    fireEvent.click(screen.getByRole('button', { name: 'New agent' }))
    const field = screen.getByRole('textbox', { name: 'Project folder' }) as HTMLInputElement
    fireEvent.change(field, { target: { value: '/Users/simon/Projects/Wea' } })

    fireEvent.keyDown(field, { key: 'Tab' })

    expect(await screen.findByText('Could not read the folders. If Switchboard restarted, use the tab it opened.')).toBeDefined()
    expect(document.activeElement).toBe(field)
  })

  test('a completed folder starts without its end slash', async () => {
    const { dialog, field, type, tab, fetchMock } = openDialog({ '/Users/simon/Projects/Wea': ['/Users/simon/Projects/Weather_Station'] })
    type('/Users/simon/Projects/Wea')
    tab()
    await waitFor(() => expect(field.value).toBe('/Users/simon/Projects/Weather_Station/'))

    fireEvent.click(within(dialog).getByRole('button', { name: 'Start' }))

    await waitFor(() => expect(fetchMock.mock.calls.some(([url]) => url === '/api/terminals')).toBe(true))
    const post = fetchMock.mock.calls.find(([url]) => url === '/api/terminals') as unknown as [string, RequestInit]
    expect(JSON.parse(post[1].body as string)).toEqual({ agent: 'claudeCode', projectDirectory: '/Users/simon/Projects/Weather_Station' })
  })

  test('typing on before the completion arrives keeps what was typed (Codex review of #136)', async () => {
    let answer: (folders: string[]) => void = () => {}
    vi.stubGlobal('fetch', vi.fn(() => new Promise((resolve) => {
      answer = (folders) => resolve({ ok: true, status: 200, json: () => Promise.resolve({ folders }) })
    })))
    render(<OverviewView overview={buildOverview([], new Date())} status="live" />)
    fireEvent.click(screen.getByRole('button', { name: 'New agent' }))
    const field = screen.getByRole('textbox', { name: 'Project folder' }) as HTMLInputElement
    field.focus()
    fireEvent.change(field, { target: { value: '/Users/simon/Projects/Wea' } })
    fireEvent.keyDown(field, { key: 'Tab' })

    fireEvent.change(field, { target: { value: '/Users/simon/Projects/Voxa' } })
    answer(['/Users/simon/Projects/Weather_Station'])

    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(field.value).toBe('/Users/simon/Projects/Voxa')
    expect(document.activeElement).toBe(field)
  })

  // A request that never answers must not leave Tab doing nothing without a word (Codex review of #136).
  function openWithStalledServer() {
    const fetchMock = vi.fn((_url: string, init?: RequestInit) => new Promise((_resolve, reject) => {
      init?.signal?.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError')))
    }))
    vi.stubGlobal('fetch', fetchMock)
    render(<OverviewView overview={buildOverview([], new Date())} status="live" />)
    fireEvent.click(screen.getByRole('button', { name: 'New agent' }))
    const field = screen.getByRole('textbox', { name: 'Project folder' }) as HTMLInputElement
    fireEvent.change(field, { target: { value: '/Users/simon/Projects/Wea' } })
    return { field, fetchMock }
  }

  test('a server that does not answer within two seconds: Tab stays and says it could not read the folders', async () => {
    vi.useFakeTimers()
    try {
      const { field } = openWithStalledServer()
      fireEvent.keyDown(field, { key: 'Tab' })

      await act(() => vi.advanceTimersByTimeAsync(2000))

      expect(screen.getByText('Could not read the folders. If Switchboard restarted, use the tab it opened.')).toBeDefined()
      expect(document.activeElement).toBe(field)
      expect(field.value).toBe('/Users/simon/Projects/Wea')
    } finally {
      vi.useRealTimers()
    }
  })

  test('a second Tab while the first still waits stays in the field and asks nothing more', () => {
    const { field, fetchMock } = openWithStalledServer()
    fireEvent.keyDown(field, { key: 'Tab' })

    expect(fireEvent.keyDown(field, { key: 'Tab' })).toBe(false)
    expect(fetchMock).toHaveBeenCalledTimes(1)
  })
})
