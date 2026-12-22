import { createSlice, type PayloadAction } from '@reduxjs/toolkit'

export interface Profile {
  userId: string
  email: string
  fullName: string
  roles: string[]
  mfaEnabled?: boolean
}

export type SessionStatus = 'checking' | 'signedIn' | 'signedOut'

export interface AuthState {
  // The access token lives only in memory; the refresh token is an httpOnly cookie the script never sees.
  accessToken: string | null
  profile: Profile | null
  status: SessionStatus
}

const initialState: AuthState = { accessToken: null, profile: null, status: 'checking' }

const authSlice = createSlice({
  name: 'auth',
  initialState,
  reducers: {
    tokenReceived(state, action: PayloadAction<string>) {
      state.accessToken = action.payload
    },
    profileLoaded(state, action: PayloadAction<Profile>) {
      state.profile = action.payload
      state.status = 'signedIn'
    },
    sessionEnded(state) {
      state.accessToken = null
      state.profile = null
      state.status = 'signedOut'
    },
  },
})

export const { tokenReceived, profileLoaded, sessionEnded } = authSlice.actions
export default authSlice.reducer
