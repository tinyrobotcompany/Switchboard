import { afterEach, expect, test, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { useEffect } from 'react'
import { PlanTabs, type SessionsView } from '../app/_plan/PlanTabs'
import type { PlanEntry, PlanState, WorkflowSummary } from '../app/_plan/api'
import waitingForA1 from '../../test/fixtures/plan/good/plant-care-a1/plan.json'
import standard from '../../test/fixtures/plan/workflows/standard-1.json'

// APU2 (Simon, 2026-12-17): a review view that fails to render shows its own error and never takes down the Plan tab.
// The read is replaced so a review the page's own checks would refuse still reaches the view, as a future shape might.
vi.mock('../app/_plan/api', async (original) => ({
  ...(await original<typeof import('../app/_plan/api')>()),
  readStackReview: vi.fn(async () => ({ output: { id: 'stack-review', title: 'Plant care — stack review' }, revision: 31, review: { standard: { file: 'f', section: 's', readAt: '2026-12-14' }, layers: null, facts: [], standardChanges: [] } })),
}))

const workflow: WorkflowSummary = {
  name: standard.name,
  version: standard.version,
  steps: standard.steps.map(({ id, name }) => ({ id, name })),
  approvals: standard.approvals.map(({ id, step, what }) => ({ id, step, what })),
}
const entry: PlanEntry = { plan: structuredClone(waitingForA1) as unknown as PlanState, workflow, sent: [] }

function Overview({ view }: { view: SessionsView }) {
  useEffect(() => view.onSignedIn('signed-in'), [view])
  return null
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

test('a review that breaks the view shows its own error with Back to plans, and the Plan tab stays (APU2)', async () => {
  vi.stubGlobal('fetch', vi.fn(async () => ({ ok: true, status: 200, json: () => Promise.resolve({ plans: [entry], starting: [] }) })))
  vi.spyOn(console, 'error').mockImplementation(() => {}) // React reports the caught render error.
  render(<PlanTabs sessions={(view) => <Overview view={view} />} />)
  fireEvent.click(screen.getByRole('tab', { name: /^Plan/ }))
  const list = await screen.findByRole('list', { name: 'Plans' })
  fireEvent.click(within(list).getByRole('button', { name: 'Review A1' }))

  expect(await screen.findByText('The plans could not be shown: Switchboard sent them in a form this page does not know.')).toBeDefined()
  expect(screen.getByRole('heading', { name: 'Plans' })).toBeDefined()
  expect(screen.getByRole('tab', { name: /^Plan/ })).toBeDefined()
  fireEvent.click(screen.getByRole('button', { name: 'Back to plans' }))
  expect(await screen.findByRole('list', { name: 'Plans' })).toBeDefined()
})
