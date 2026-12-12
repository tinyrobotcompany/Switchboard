'use client'

import { useId, useState } from 'react'
import { usePopover } from '../_popover/usePopover'
import { useAlertSettings } from './alerts'
import { playChime } from './chime'

/**
 * The Alerts button of the page header and its panel (Simon, 2026-12-12): a system notification and a soft chime when
 * an agent needs Simon, both off until he turns them on. The browser is asked for notifications only then.
 */
export default function AlertsMenu() {
  const { open, toggle, button, panel } = usePopover()
  const [settings, change] = useAlertSettings()
  const [refused, setRefused] = useState(false)
  const id = useId()
  const supported = open && typeof Notification !== 'undefined'

  const toggleNotify = async (on: boolean) => {
    if (!on) return change({ notify: false })
    const answer = Notification.permission === 'granted' ? 'granted' : await Notification.requestPermission()
    setRefused(answer !== 'granted')
    change({ notify: answer === 'granted' })
  }

  const on = settings.notify || settings.sound
  return (
    <div className="relative">
      <button
        ref={button}
        type="button"
        aria-expanded={open}
        aria-controls={id}
        onClick={toggle}
        className="flex items-center gap-1.5 rounded border border-line px-2.5 py-1 text-[13px] text-muted hover:border-accent hover:text-text"
      >
        <span className={`size-1.5 rounded-full ${on ? 'bg-ok' : 'bg-line'}`} aria-hidden="true" />
        Alerts
      </button>
      {open && (
        <div
          ref={panel}
          id={id}
          role="dialog"
          aria-label="Alerts"
          tabIndex={-1}
          className="absolute right-0 top-full z-20 mt-2 w-80 space-y-3 rounded-lg border border-line bg-surface p-4 text-[13px] shadow-xl"
        >
          <p className="m-0 font-semibold">When an agent needs you</p>
          <div className="flex items-start gap-2">
            <input type="checkbox" className="mt-0.5 accent-[var(--accent)]" checked={settings.notify} disabled={!supported}
              id={`${id}-notify-box`} aria-describedby={`${id}-notify`}
              onChange={(event) => void toggleNotify(event.target.checked)} />
            <span>
              <label htmlFor={`${id}-notify-box`}>Desktop notifications</label>
              <span id={`${id}-notify`} className="block text-muted">Shows its question; click it to open the agent.</span>
            </span>
          </div>
          {!supported && <p className="m-0 text-attn">This browser cannot show notifications for Switchboard.</p>}
          {supported && refused && (
            <p role="alert" className="m-0 text-attn">
              The browser blocks notifications for Switchboard. Allow them in its site settings, then turn this on again.
            </p>
          )}
          <div className="flex items-start gap-2">
            <input type="checkbox" className="mt-0.5 accent-[var(--accent)]" checked={settings.sound}
              id={`${id}-sound-box`} aria-describedby={`${id}-sound`}
              onChange={(event) => {
                change({ sound: event.target.checked })
                if (event.target.checked) playChime() // So Simon hears what it will be.
              }} />
            <span>
              <label htmlFor={`${id}-sound-box`}>Sound</label>
              <span id={`${id}-sound`} className="block text-muted">A soft chime.</span>
            </span>
          </div>
          <p className="m-0 text-muted">
            Only for agents you are not looking at. The tab title always counts them, for example “(2) Switchboard”.
          </p>
        </div>
      )}
    </div>
  )
}
