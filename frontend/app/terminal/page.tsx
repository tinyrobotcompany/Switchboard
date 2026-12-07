'use client'

import Link from 'next/link'
import { useEffect } from 'react'

/**
 * Terminals used to open on this page, in their own tab. They now open in the overview's sidebar, so a link or tab
 * from before goes there.
 */
export default function OldTerminalPage() {
  useEffect(() => {
    window.location.replace('/')
  }, [])

  return (
    <p className="m-0 p-8 text-muted">
      Terminals now open in the sidebar. Going to <Link href="/" className="text-accent">the overview</Link>…
    </p>
  )
}
