import type { Metadata } from 'next'
import TerminalView from './TerminalView'

export const metadata: Metadata = { title: 'Terminal · Switchboard' }

export default function Page() {
  return <TerminalView />
}
