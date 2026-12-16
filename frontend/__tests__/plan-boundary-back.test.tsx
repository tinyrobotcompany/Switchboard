import { afterEach, expect, test, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { PlanBoundary } from '../app/_plan/PlanBoundary'

// R12 (second review, 2026-12-16): if the answer form cannot be shown, Simon is never stuck: the panel leads back.
afterEach(cleanup)

function Broken(): never {
  throw new Error('a plan of unexpected shape')
}

test('a part of the Plan tab that cannot be shown says so and leads back to the plans', () => {
  vi.spyOn(console, 'error').mockImplementation(() => {})
  const back = vi.fn()
  render(<PlanBoundary resetKey={1} onBack={back}><Broken /></PlanBoundary>)

  expect(screen.getByRole('alert').textContent).toContain('could not be shown')
  fireEvent.click(screen.getByRole('button', { name: 'Back to plans' }))

  expect(back).toHaveBeenCalledOnce()
})

test('the plan list itself has no way back to offer, so no button', () => {
  vi.spyOn(console, 'error').mockImplementation(() => {})
  render(<PlanBoundary resetKey={1}><Broken /></PlanBoundary>)

  expect(screen.queryByRole('button')).toBeNull()
})
