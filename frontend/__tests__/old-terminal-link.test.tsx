import { afterEach, describe, expect, test, vi } from 'vitest'
import { cleanup, render, screen } from '@testing-library/react'
import OldTerminalPage from '../app/terminal/page'

describe('an old terminal link', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  test('goes to the overview, where every agent is in the sidebar', () => {
    const replace = vi.fn()
    vi.stubGlobal('location', { ...window.location, replace })

    render(<OldTerminalPage />)

    expect(replace).toHaveBeenCalledWith('/')
    expect(screen.getByRole('link', { name: 'the overview' }).getAttribute('href')).toBe('/')
  })
})
