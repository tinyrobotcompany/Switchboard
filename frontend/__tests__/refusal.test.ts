import { describe, expect, test } from 'vitest'
import { refusalText } from '../app/_overview/refusal'

// #170: Switchboard's refusals are plain sentences that say what to do, never a bare status number such as "(405)".
describe('a refusal Switchboard gave no reason for', () => {
  const statuses = [400, 401, 403, 404, 405, 409, 413, 429, 500, 501, 502, 503, 504, 418]
  const actions = ['start the plan', 'read the plans', 'start the agent', 'stop the agent', 'stop the shell']

  test.each(statuses.flatMap((status) => actions.map((action) => [status, action] as const)))(
    '%i while trying to %s is a plain sentence with no status number', (status, action) => {
      const text = refusalText(status, action)
      expect(text).not.toMatch(/\d/)
      expect(text).toMatch(/^[A-Z].*\.$/)
    })

  test('a route this Switchboard does not have says to update and restart it', () => {
    for (const status of [404, 405]) {
      expect(refusalText(status, 'start the plan')).toBe('This Switchboard cannot start the plan yet. Update Switchboard, restart it, then reload this page.')
    }
  })

  test('a page Switchboard no longer accepts says to reload it', () => {
    for (const status of [401, 403]) {
      expect(refusalText(status, 'start the agent')).toBe('Switchboard no longer accepts this page. Reload it, then try again.')
    }
  })

  test('a busy Switchboard says to wait', () => {
    for (const status of [429, 503]) expect(refusalText(status, 'stop the shell')).toBe('Switchboard is busy. Wait a moment, then try again.')
  })

  test('any other failure says what could not be done and where to look', () => {
    expect(refusalText(500, 'read the plans')).toBe("Switchboard could not read the plans. Try again; if it keeps failing, check Switchboard's log.")
  })
})
