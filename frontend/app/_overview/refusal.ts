/**
 * What to tell Simon when Switchboard refused a request without saying why (#170): a plain sentence saying what to do,
 * never a bare status number. `action` completes "could not …", for example "start the plan".
 */
export function refusalText(status: number, action: string): string {
  if (status === 404 || status === 405) return `This Switchboard cannot ${action} yet. Update Switchboard, restart it, then reload this page.`
  if (status === 401 || status === 403) return 'Switchboard no longer accepts this page. Reload it, then try again.'
  if (status === 429 || status === 503) return 'Switchboard is busy. Wait a moment, then try again.'
  return `Switchboard could not ${action}. Try again; if it keeps failing, check Switchboard's log.`
}
