import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { Provider } from 'react-redux'
import { createStore } from '../../app/store'
import { validateAccountNumber } from '../auth/validation'
import TransferDialog from './TransferDialog'

const transfer = {
  id: '7d0b6c1e-0000-4000-8000-000000000001',
  status: 'Pending',
  fromAccountId: 'a1',
  toAccountNumber: 'XXXXXXXX9012',
  amount: 250,
  description: '',
  failureReason: null,
  createdAtUtc: '2030-01-01T00:00:00Z',
  completedAtUtc: null,
}

function json(status: number, body: unknown) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

function renderDialog() {
  render(
    <Provider store={createStore()}>
      <TransferDialog accountId="a1" balance={1000} onClose={() => {}} />
    </Provider>,
  )
}

afterEach(() => {
  vi.unstubAllGlobals()
})

describe('TransferDialog', () => {
  it('checks the account number and the balance before calling the server', async () => {
    const fetchMock = vi.fn()
    vi.stubGlobal('fetch', fetchMock)
    renderDialog()

    await userEvent.type(screen.getByLabelText('Beneficiary account number'), '12345')
    await userEvent.type(screen.getByLabelText('Amount (₹)'), '1000.01')
    await userEvent.click(screen.getByRole('button', { name: 'Transfer' }))

    expect(screen.getByText('Enter the 12-digit account number')).toBeInTheDocument()
    expect(screen.getByText('Amount is more than the available balance')).toBeInTheDocument()
    expect(fetchMock).not.toHaveBeenCalled()
  })

  it('sends one idempotent request, then follows the transfer until it completes', async () => {
    const requests: Request[] = []
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: Request) => {
        requests.push(input)
        return input.method === 'POST' ? json(202, transfer) : json(200, { ...transfer, status: 'Completed' })
      }),
    )
    renderDialog()

    await userEvent.type(screen.getByLabelText('Beneficiary account number'), '123456789012')
    await userEvent.type(screen.getByLabelText('Amount (₹)'), '250')
    await userEvent.click(screen.getByRole('button', { name: 'Transfer' }))

    expect(await screen.findByText(/Transfer completed/)).toBeInTheDocument()
    const posts = requests.filter((request) => request.method === 'POST')
    expect(posts).toHaveLength(1)
    expect(posts[0].headers.get('Idempotency-Key')).toMatch(/^[0-9a-f-]{36}$/)
    expect(screen.getByRole('button', { name: 'Done' })).toBeEnabled()
  })

  it('shows why a transfer failed', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: Request) =>
        input.method === 'POST'
          ? json(202, transfer)
          : json(200, { ...transfer, status: 'Failed', failureReason: 'Insufficient funds' }),
      ),
    )
    renderDialog()

    await userEvent.type(screen.getByLabelText('Beneficiary account number'), '123456789012')
    await userEvent.type(screen.getByLabelText('Amount (₹)'), '250')
    await userEvent.click(screen.getByRole('button', { name: 'Transfer' }))

    expect(await screen.findByText(/Transfer failed. Insufficient funds/)).toBeInTheDocument()
  })
})

describe('validateAccountNumber', () => {
  it('accepts exactly 12 digits', () => {
    expect(validateAccountNumber('123456789012')).toBeNull()
    expect(validateAccountNumber('12345678901')).not.toBeNull()
    expect(validateAccountNumber('12345678901a')).not.toBeNull()
  })
})
