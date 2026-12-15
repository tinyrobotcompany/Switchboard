'use client'

import { Component, type ReactNode } from 'react'

/**
 * Keeps anything the Plan tab cannot render inside the Plan tab: a plan list of an unexpected shape shows a message
 * here and never unmounts the Sessions tab and its terminals beside it.
 */
export class PlanBoundary extends Component<{ children: ReactNode; resetKey: unknown }, { failed: boolean }> {
  state = { failed: false }

  static getDerivedStateFromError() {
    return { failed: true }
  }

  componentDidUpdate(previous: { resetKey: unknown }) {
    // A newer list gets its chance to show.
    if (this.state.failed && previous.resetKey !== this.props.resetKey) this.setState({ failed: false })
  }

  render() {
    if (!this.state.failed) return this.props.children
    return (
      <p role="alert" className="m-8 rounded-xl border border-attn bg-attn-tint px-5 py-4 text-attn">
        The plans could not be shown: Switchboard sent them in a form this page does not know.
      </p>
    )
  }
}
