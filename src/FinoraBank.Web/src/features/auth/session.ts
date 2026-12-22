import { bankApi, type LoginResponse } from '../../api/bankApi'
import type { AppDispatch } from '../../app/store'
import { profileLoaded, sessionEnded, tokenReceived } from './authSlice'

async function loadProfile(dispatch: AppDispatch) {
  const profile = await dispatch(bankApi.endpoints.getProfile.initiate(undefined, { forceRefetch: true })).unwrap()
  dispatch(profileLoaded(profile))
}

// Runs once on page load: the httpOnly refresh cookie, if still valid, restores the session.
export const restoreSession = () => async (dispatch: AppDispatch) => {
  try {
    const tokens = await dispatch(bankApi.endpoints.refresh.initiate()).unwrap()
    dispatch(tokenReceived(tokens.accessToken))
    await loadProfile(dispatch)
  } catch {
    dispatch(sessionEnded())
  }
}

async function finishSignIn(dispatch: AppDispatch, response: LoginResponse) {
  dispatch(tokenReceived(response.accessToken!))
  await loadProfile(dispatch)
}

/** Resolves to a short-lived MFA token when the account needs a second step, otherwise null. */
export const signIn = (email: string, password: string) => async (dispatch: AppDispatch) => {
  const response = await dispatch(bankApi.endpoints.login.initiate({ email, password })).unwrap()
  if (response.mfaRequired) {
    return response.mfaToken!
  }
  await finishSignIn(dispatch, response)
  return null
}

export const signInWithCode = (mfaToken: string, code: string) => async (dispatch: AppDispatch) => {
  const response = await dispatch(bankApi.endpoints.loginMfa.initiate({ mfaToken, code })).unwrap()
  await finishSignIn(dispatch, response)
}

export const signOut = () => async (dispatch: AppDispatch) => {
  try {
    await dispatch(bankApi.endpoints.logout.initiate()).unwrap()
  } finally {
    dispatch(sessionEnded())
    dispatch(bankApi.util.resetApiState())
  }
}
