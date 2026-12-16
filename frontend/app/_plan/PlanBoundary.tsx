'use client'

import { Component, type ReactNode } from 'react'

/**
 * Keeps anything the Plan tab cannot render inside the Plan tab: a plan list of an unexpected shape shows a message
 * here and never unmounts the Sessions tab and its terminals beside it.
 */
export class PlanBoundary extends Component<{ children: ReactNode; resetKey: unknown; onBack?: () => void }, { failed: boolean }> {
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
    const { onBack } = this.props
    return (
      <div className="m-8 flex flex-col items-start gap-3">
        <p role="alert" className="m-0 rounded-xl border border-attn bg-attn-tint px-5 py-4 text-attn">
          The plans could not be shown: Switchboard sent them in a form this page does not know.
        </p>
        {/* Never stuck on the message (R12). */}
        {onBack && <button type="button" onClick={onBack} className="rounded-lg border border-line px-3 py-1.5 text-[13px] text-text">Back to plans</button>}
      </div>
    )
  }
}
