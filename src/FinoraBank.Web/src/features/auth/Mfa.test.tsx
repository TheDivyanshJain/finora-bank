import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { Provider } from 'react-redux'
import { MemoryRouter } from 'react-router'
import { createStore } from '../../app/store'
import LoginPage from './LoginPage'

function json(status: number, body: unknown) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

afterEach(() => {
  vi.unstubAllGlobals()
})

describe('two-step sign-in', () => {
  it('asks for a code and signs in only after it is accepted', async () => {
    const profile = { userId: 'u1', email: 'asha@example.com', fullName: 'Asha Rao', roles: ['Customer'], mfaEnabled: true }
    const sent: unknown[] = []
    vi.stubGlobal(
      'fetch',
      vi.fn(async (request: Request) => {
        if (request.url.endsWith('/auth/login')) {
          return json(200, { mfaRequired: true, mfaToken: 'step-1' })
        }
        if (request.url.endsWith('/auth/login/mfa')) {
          sent.push(await request.json())
          return json(200, { mfaRequired: false, accessToken: 'token-2' })
        }
        return json(200, profile)
      }),
    )
    const store = createStore()
    render(
      <Provider store={store}>
        <MemoryRouter>
          <LoginPage />
        </MemoryRouter>
      </Provider>,
    )

    await userEvent.type(screen.getByLabelText('Email'), 'asha@example.com')
    await userEvent.type(screen.getByLabelText('Password'), 'Str0ng!Passw0rd')
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }))

    expect(await screen.findByText('Two-step verification')).toBeInTheDocument()
    expect(store.getState().auth.accessToken).toBeNull()

    await userEvent.type(screen.getByLabelText('Verification code'), '123456')
    await userEvent.click(screen.getByRole('button', { name: 'Verify' }))

    await waitFor(() => expect(store.getState().auth.status).toBe('signedIn'))
    expect(sent).toEqual([{ mfaToken: 'step-1', code: '123456' }])
    expect(store.getState().auth.accessToken).toBe('token-2')
  })
})
