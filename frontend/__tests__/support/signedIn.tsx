import { useEffect } from 'react'
import type { SessionsView } from '../../app/_plan/PlanTabs'

/** A stand-in for the session overview once it has signed in: Plan reads its list only after that. */
export function SignedIn({ view, children = 'Session overview' }: { view: SessionsView; children?: React.ReactNode }) {
  useEffect(() => view.onSignedIn('signed-in'), [view])
  return <p data-hidden={String(view.hidden)}>{children}</p>
}
