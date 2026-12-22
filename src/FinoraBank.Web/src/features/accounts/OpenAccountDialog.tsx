import Alert from '@mui/material/Alert'
import Button from '@mui/material/Button'
import Dialog from '@mui/material/Dialog'
import DialogActions from '@mui/material/DialogActions'
import DialogContent from '@mui/material/DialogContent'
import DialogTitle from '@mui/material/DialogTitle'
import Stack from '@mui/material/Stack'
import ToggleButton from '@mui/material/ToggleButton'
import ToggleButtonGroup from '@mui/material/ToggleButtonGroup'
import Typography from '@mui/material/Typography'
import { useState } from 'react'
import { errorMessage, useOpenAccountMutation, type AccountType } from '../../api/bankApi'

export default function OpenAccountDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const [type, setType] = useState<AccountType>('Savings')
  const [openAccount, { isLoading, error, reset }] = useOpenAccountMutation()

  function close() {
    reset()
    onClose()
  }

  async function confirm() {
    try {
      await openAccount({ type }).unwrap()
      close()
    } catch {
      // The error is shown from the mutation state.
    }
  }

  return (
    <Dialog open={open} onClose={close} fullWidth maxWidth="xs">
      <DialogTitle>Open a new account</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {error && <Alert severity="error">{errorMessage(error)}</Alert>}
          <Typography variant="body2" color="text.secondary">
            Choose the kind of account. It opens with a zero balance.
          </Typography>
          <ToggleButtonGroup
            exclusive
            fullWidth
            color="primary"
            value={type}
            onChange={(_, value: AccountType | null) => value && setType(value)}
            aria-label="Account type"
          >
            <ToggleButton value="Savings">Savings</ToggleButton>
            <ToggleButton value="Current">Current</ToggleButton>
          </ToggleButtonGroup>
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={close}>Cancel</Button>
        <Button variant="contained" disabled={isLoading} onClick={() => void confirm()}>
          Open account
        </Button>
      </DialogActions>
    </Dialog>
  )
}
