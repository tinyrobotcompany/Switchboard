import { describe, expect, test } from 'vitest'
import { countsOf, givenOf, repliesOf, type Draft, type DraftAnswer } from '../app/_plan/answers'
import type { PlanQuestion } from '../app/_plan/api'

// F8 (local review rounds 1 and 2, 2026-12-17): what the form counts and lights is exactly what Send sends.
const gave: [string, DraftAnswer | undefined][] = [
  ['nothing', undefined],
  ['an empty answer', { kind: 'answer', text: '  ' }],
  ['an answer', { kind: 'answer', text: 'Web' }],
  ['not applicable without a reason', { kind: 'notApplicable', text: '' }],
  ['not applicable with a reason', { kind: 'notApplicable', text: 'No backend' }],
  ['later', { kind: 'later' }],
]
const statuses = ['open', 'later'] as const
const kindToGiven = { answer: 'answered', notApplicable: 'notApplicable', later: 'later' } as const

describe('the counts are the replies Send sends (F8)', () => {
  for (const status of statuses) {
    test.each(gave)(`a question the plan holds as ${status}, given %s`, (_, given) => {
      const question = { id: 'Q-01', text: 'Which platforms?', status } as unknown as PlanQuestion
      const draft: Draft = given ? { 'Q-01': given } : {}
      const replies = repliesOf([question], draft)
      const counts = countsOf([question], draft)

      expect(givenOf(question, draft)).toBe(replies.length === 0 ? 'open' : kindToGiven[replies[0].kind as keyof typeof kindToGiven])
      expect(counts.answered + counts.notApplicable + counts.later).toBe(replies.length)
    })
  }
})
