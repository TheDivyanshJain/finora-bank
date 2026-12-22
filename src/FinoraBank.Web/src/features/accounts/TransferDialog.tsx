import Alert from '@mui/material/Alert'
import Button from '@mui/material/Button'
import CircularProgress from '@mui/material/CircularProgress'
import Dialog from '@mui/material/Dialog'
import DialogActions from '@mui/material/DialogActions'
import DialogContent from '@mui/material/DialogContent'
import DialogTitle from '@mui/material/DialogTitle'
import Stack from '@mui/material/Stack'
import TextField from '@mui/material/TextField'
import Typography from '@mui/material/Typography'
import { skipToken } from '@reduxjs/toolkit/query'
import { useEffect, useState, type FormEvent } from 'react'
import { bankApi, errorMessage, useCreateTransferMutation, useGetTransferQuery } from '../../api/bankApi'
import { useAppDispatch } from '../../app/store'
import { formatMoney } from '../../theme'
import { validateAccountNumber, validateAmount } from '../auth/validation'

interface TransferDialogProps {
  accountId: string
  balance: number
  onClose: () => void
}

// Mounted only while open, so each visit starts clean with its own idempotency key.
export default function TransferDialog({ accountId, balance, onClose }: TransferDialogProps) {
  const dispatch = useAppDispatch()
  const [toAccountNumber, setToAccountNumber] = useState('')
  const [amount, setAmount] = useState('')
  const [description, setDescription] = useState('')
  const [submitted, setSubmitted] = useState(false)
  const [idempotencyKey] = useState(() => crypto.randomUUID())
  const [createTransfer, created] = useCreateTransferMutation()

  // The server answers 202 at once; the money moves when the queued message is processed, so the status is polled.
  const transferId = created.data?.id
  const [settled, setSettled] = useState(false)
  const tracked = useGetTransferQuery(transferId ?? skipToken, { pollingInterval: settled ? 0 : 1000 })
  const transfer = tracked.data ?? created.data
  const finished = !!transfer && transfer.status !== 'Pending'

  useEffect(() => {
    if (finished) {
      setSettled(true)
      dispatch(bankApi.util.invalidateTags(['Accounts', 'Statement']))
    }
  }, [finished, dispatch])

  const numberError = validateAccountNumber(toAccountNumber)
  const amountError =
    validateAmount(amount) ?? (Number(amount) > balance ? 'Amount is more than the available balance' : null)

  async function submit(event: FormEvent) {
    event.preventDefault()
    setSubmitted(true)
    if (numberError || amountError) {
      return
    }

    try {
      await createTransfer({
        fromAccountId: accountId,
        toAccountNumber: toAccountNumber.trim(),
        amount: Number(amount),
        description: description.trim() || undefined,
        idempotencyKey,
      }).unwrap()
    } catch {
      // The error is shown from the mutation state.
    }
  }

  if (transfer) {
    return (
      <Dialog open onClose={finished ? onClose : undefined} fullWidth maxWidth="xs">
        <DialogTitle>Transfer money</DialogTitle>
        <DialogContent>
          {transfer.status === 'Pending' && (
            <Stack direction="row" spacing={2} sx={{ alignItems: 'center', py: 1 }} role="status">
              <CircularProgress size={24} />
              <Typography>
                Sending {formatMoney(transfer.amount)} to {transfer.toAccountNumber}…
              </Typography>
            </Stack>
          )}
          {transfer.status === 'Completed' && (
            <Alert severity="success">
              Transfer completed. {formatMoney(transfer.amount)} was sent to {transfer.toAccountNumber}.
            </Alert>
          )}
          {transfer.status === 'Failed' && (
            <Alert severity="error">
              Transfer failed. {transfer.failureReason ?? 'No money was moved.'}
            </Alert>
          )}
        </DialogContent>
        <DialogActions>
          <Button variant="contained" disabled={!finished} onClick={onClose}>
            Done
          </Button>
        </DialogActions>
      </Dialog>
    )
  }

  return (
    <Dialog open onClose={onClose} fullWidth maxWidth="xs">
      <form noValidate onSubmit={(event) => void submit(event)}>
        <DialogTitle>Transfer money</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            {created.error && <Alert severity="error">{errorMessage(created.error)}</Alert>}
            <Typography variant="body2" color="text.secondary">
              Available balance {formatMoney(balance)}
            </Typography>
            <TextField
              label="Beneficiary account number"
              autoFocus
              value={toAccountNumber}
              onChange={(event) => setToAccountNumber(event.target.value)}
              error={submitted && !!numberError}
              helperText={submitted ? numberError : undefined}
              slotProps={{ htmlInput: { inputMode: 'numeric', maxLength: 12 } }}
            />
            <TextField
              label="Amount (₹)"
              value={amount}
              onChange={(event) => setAmount(event.target.value)}
              error={submitted && !!amountError}
              helperText={submitted ? amountError : undefined}
              slotProps={{ htmlInput: { inputMode: 'decimal' } }}
            />
            <TextField
              label="Remarks (optional)"
              value={description}
              onChange={(event) => setDescription(event.target.value)}
              slotProps={{ htmlInput: { maxLength: 100 } }}
            />
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" variant="contained" disabled={created.isLoading}>
            Transfer
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}
