import { useEffect } from 'react'
import { useAppDispatch } from '../../app/store'
import { signOut } from './session'

export const idleLimitMs = 5 * 60 * 1000

const activityEvents = ['pointerdown', 'keydown', 'scroll', 'pointermove'] as const

// Ends the session after five minutes without any activity, as net banking sites do.
export function useIdleSignOut(limitMs = idleLimitMs) {
  const dispatch = useAppDispatch()

  useEffect(() => {
    let timer = window.setTimeout(expire, limitMs)

    function expire() {
      void dispatch(signOut())
    }

    function restart() {
      window.clearTimeout(timer)
      timer = window.setTimeout(expire, limitMs)
    }

    activityEvents.forEach((name) => window.addEventListener(name, restart, { passive: true }))
    return () => {
      window.clearTimeout(timer)
      activityEvents.forEach((name) => window.removeEventListener(name, restart))
    }
  }, [dispatch, limitMs])
}
