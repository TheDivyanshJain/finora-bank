import Alert from '@mui/material/Alert'
import Button from '@mui/material/Button'
import Dialog from '@mui/material/Dialog'
import DialogActions from '@mui/material/DialogActions'
import DialogContent from '@mui/material/DialogContent'
import DialogTitle from '@mui/material/DialogTitle'
import Stack from '@mui/material/Stack'
import TextField from '@mui/material/TextField'
import { useState, type FormEvent } from 'react'
import { errorMessage, useDepositMutation } from '../../api/bankApi'
import { validateAmount } from '../auth/validation'

interface DepositDialogProps {
  accountId: string
  onClose: () => void
}

// Mounted only while open, so each visit starts clean with its own idempotency key.
export default function DepositDialog({ accountId, onClose }: DepositDialogProps) {
  const [amount, setAmount] = useState('')
  const [description, setDescription] = useState('')
  const [submitted, setSubmitted] = useState(false)
  // One key for the whole dialog: pressing the button twice, or retrying after a timeout, credits once.
  const [idempotencyKey] = useState(() => crypto.randomUUID())
  const [deposit, { isLoading, error }] = useDepositMutation()

  const amountError = validateAmount(amount)

  async function submit(event: FormEvent) {
    event.preventDefault()
    setSubmitted(true)
    if (amountError) {
      return
    }

    try {
      await deposit({
        accountId,
        amount: Number(amount),
        description: description.trim() || undefined,
        idempotencyKey,
      }).unwrap()
      onClose()
    } catch {
      // The error is shown from the mutation state.
    }
  }

  return (
    <Dialog open onClose={onClose} fullWidth maxWidth="xs">
      <form noValidate onSubmit={(event) => void submit(event)}>
        <DialogTitle>Deposit money</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            {error && <Alert severity="error">{errorMessage(error)}</Alert>}
            <TextField
              label="Amount (₹)"
              autoFocus
              value={amount}
              onChange={(event) => setAmount(event.target.value)}
              error={submitted && !!amountError}
              helperText={submitted ? amountError : undefined}
              slotProps={{ htmlInput: { inputMode: 'decimal' } }}
            />
            <TextField
              label="Description (optional)"
              value={description}
              onChange={(event) => setDescription(event.target.value)}
              slotProps={{ htmlInput: { maxLength: 200 } }}
            />
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" variant="contained" disabled={isLoading}>
            Deposit
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}
