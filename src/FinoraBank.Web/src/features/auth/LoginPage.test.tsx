import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { Provider } from 'react-redux'
import { MemoryRouter } from 'react-router'
import { createStore } from '../../app/store'
import authReducer, { profileLoaded, sessionEnded, tokenReceived } from './authSlice'
import LoginPage from './LoginPage'

function renderLogin() {
  const store = createStore()
  render(
    <Provider store={store}>
      <MemoryRouter>
        <LoginPage />
      </MemoryRouter>
    </Provider>,
  )
  return store
}

function jsonResponse(status: number, body: unknown) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

afterEach(() => {
  vi.unstubAllGlobals()
})

describe('LoginPage', () => {
  it('validates on the client before calling the server', async () => {
    const fetchMock = vi.fn()
    vi.stubGlobal('fetch', fetchMock)
    renderLogin()

    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }))

    expect(screen.getByText('Enter a valid email address')).toBeInTheDocument()
    expect(screen.getByText('Enter your password')).toBeInTheDocument()
    expect(fetchMock).not.toHaveBeenCalled()
  })

  it('shows the server message when sign-in is refused', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => jsonResponse(401, { title: 'Invalid email or password' })))
    renderLogin()

    await userEvent.type(screen.getByLabelText('Email'), 'asha@example.com')
    await userEvent.type(screen.getByLabelText('Password'), 'Wrong!Passw0rd')
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }))

    expect(await screen.findByText('Invalid email or password')).toBeInTheDocument()
  })

  it('keeps the access token in memory and loads the profile after sign-in', async () => {
    const profile = { userId: 'u1', email: 'asha@example.com', fullName: 'Asha Rao', roles: ['Customer'] }
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        const url = input instanceof Request ? input.url : String(input)
        return url.endsWith('/auth/login')
          ? jsonResponse(200, { accessToken: 'token-1', expiresAtUtc: '2030-01-01T00:00:00Z' })
          : jsonResponse(200, profile)
      }),
    )
    const store = renderLogin()

    await userEvent.type(screen.getByLabelText('Email'), 'asha@example.com')
    await userEvent.type(screen.getByLabelText('Password'), 'Str0ng!Passw0rd')
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }))

    await waitFor(() => expect(store.getState().auth.status).toBe('signedIn'))
    expect(store.getState().auth.accessToken).toBe('token-1')
    expect(store.getState().auth.profile).toEqual(profile)
    expect(window.localStorage.length).toBe(0)
    expect(window.sessionStorage.length).toBe(0)
  })
})

describe('authSlice', () => {
  it('clears the token and profile when the session ends', () => {
    let state = authReducer(undefined, tokenReceived('token-1'))
    state = authReducer(state, profileLoaded({ userId: 'u1', email: 'a@example.com', fullName: 'A', roles: [] }))
    expect(state.status).toBe('signedIn')

    state = authReducer(state, sessionEnded())

    expect(state).toEqual({ accessToken: null, profile: null, status: 'signedOut' })
  })
})
