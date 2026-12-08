import { afterEach, describe, expect, test } from 'vitest'
import { cleanup, render, screen } from '@testing-library/react'
import { Markdown } from '../app/_overview/Markdown'

// Issue #101: agent messages are shown as markdown (PR #98). A message is someone else's text, so it must never run
// as code: raw HTML stays text, and links that would run script lose their target.

describe('a message shown as markdown', () => {
  afterEach(cleanup)

  test('raw HTML in a message is shown as its text, never rendered as elements', () => {
    const { container } = render(<Markdown text={'Before <script>window.hacked = true</script> <img src=x onerror="window.hacked = true"> after'} />)

    expect(container.querySelector('script')).toBeNull()
    expect(container.querySelector('img')).toBeNull()
    expect(container.querySelector('[onerror]')).toBeNull()
    expect((window as unknown as { hacked?: boolean }).hacked).toBeUndefined()
    expect(container.textContent).toContain('<script>window.hacked = true</script>') // Visible as written.
    expect(container.textContent).toContain('<img src=x onerror="window.hacked = true">')
  })

  test.each([
    ['javascript:alert(1)'],
    ['JavaScript:alert(1)'],
    ['vbscript:msgbox(1)'],
    ['data:text/html,<script>alert(1)</script>'],
  ])('a %s link keeps its text but loses its target', (target) => {
    render(<Markdown text={`[click me](${target})`} />)

    const link = screen.getByText('click me').closest('a')
    expect(link).not.toBeNull() // Still shown as a link…
    expect(link?.getAttribute('href')).toBe('') // …that goes nowhere.
  })

  test('an ordinary link still works and opens in a new tab', () => {
    render(<Markdown text="[docs](https://example.com/docs)" />)

    const link = screen.getByRole('link', { name: 'docs' })
    expect([link.getAttribute('href'), link.getAttribute('target'), link.getAttribute('rel')]).toEqual(['https://example.com/docs', '_blank', 'noopener noreferrer'])
  })
})
