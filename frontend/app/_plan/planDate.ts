const dateParts = { month: 'short', day: 'numeric', year: 'numeric' } as const
const calendar = new Intl.DateTimeFormat('en-US', { ...dateParts, timeZone: 'UTC' })
const local = new Intl.DateTimeFormat('en-US', {
  ...dateParts, hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
})

/** A fact's calendar day has no time zone. Only timestamps move to the viewer's local time. */
export function planDate(value: string) {
  const instant = Date.parse(value)
  if (!Number.isFinite(instant)) return value
  return (/^\d{4}-\d{2}-\d{2}$/.test(value) ? calendar : local).format(instant)
}
