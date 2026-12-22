import Alert from '@mui/material/Alert'
import Box from '@mui/material/Box'
import Button from '@mui/material/Button'
import Paper from '@mui/material/Paper'
import Stack from '@mui/material/Stack'
import TextField from '@mui/material/TextField'
import Typography from '@mui/material/Typography'
import { QRCodeSVG } from 'qrcode.react'
import { useState, type FormEvent } from 'react'
import { errorMessage, useDisableMfaMutation, useEnableMfaMutation, useSetupMfaMutation } from '../../api/bankApi'
import { useAppDispatch, useAppSelector } from '../../app/store'
import { profileLoaded } from './authSlice'
import { signOut } from './session'

export default function SecurityPage() {
  const dispatch = useAppDispatch()
  const profile = useAppSelector((state) => state.auth.profile)
  const [code, setCode] = useState('')
  const [setup, setupState] = useSetupMfaMutation()
  const [enable, enableState] = useEnableMfaMutation()
  const [disable, disableState] = useDisableMfaMutation()

  const enrolment = setupState.data
  const recoveryCodes = enableState.data?.recoveryCodes
  const error = setupState.error ?? enableState.error ?? disableState.error

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (!code.trim()) {
      return
    }

    try {
      if (profile?.mfaEnabled) {
        await disable({ code: code.trim() }).unwrap()
        dispatch(profileLoaded({ ...profile, mfaEnabled: false }))
        setupState.reset()
        enableState.reset()
      } else {
        await enable({ code: code.trim() }).unwrap()
      }
      setCode('')
    } catch {
      // The error is shown from the mutation state.
    }
  }

  const codeForm = (action: string) => (
    <Stack component="form" direction="row" spacing={1} onSubmit={(event) => void submit(event)} noValidate>
      <TextField
        label="6-digit code"
        size="small"
        autoComplete="one-time-code"
        value={code}
        onChange={(event) => setCode(event.target.value)}
        slotProps={{ htmlInput: { inputMode: 'numeric', maxLength: 7 } }}
      />
      <Button type="submit" variant="contained" disabled={enableState.isLoading || disableState.isLoading}>
        {action}
      </Button>
    </Stack>
  )

  return (
    <Paper variant="outlined" sx={{ p: 3 }}>
      <Stack spacing={2} sx={{ alignItems: 'flex-start' }}>
        <Typography variant="h5" component="h1">
          Two-step verification
        </Typography>
        {error && <Alert severity="error">{errorMessage(error)}</Alert>}

        {recoveryCodes ? (
          <>
            <Alert severity="success">
              Two-step verification is on. Save these recovery codes now; they are shown only once and each works once.
            </Alert>
            <Box component="ul" sx={{ fontFamily: 'monospace', columns: 2, columnGap: 6, m: 0 }}>
              {recoveryCodes.map((recoveryCode) => (
                <li key={recoveryCode}>{recoveryCode}</li>
              ))}
            </Box>
            <Typography variant="body2">For your safety, sign in again using your authenticator app.</Typography>
            <Button variant="contained" onClick={() => void dispatch(signOut())}>
              I saved the codes, sign in again
            </Button>
          </>
        ) : profile?.mfaEnabled ? (
          <>
            <Alert severity="success">Two-step verification is on for your profile.</Alert>
            <Typography variant="body2">To turn it off, enter a current code from your authenticator app.</Typography>
            {codeForm('Turn off')}
          </>
        ) : enrolment ? (
          <>
            <Typography variant="body2">
              Scan this with an authenticator app, or type the key in by hand. Then enter the code the app shows.
            </Typography>
            <QRCodeSVG value={enrolment.otpAuthUri} size={180} marginSize={2} title="Authenticator QR code" />
            <Typography sx={{ fontFamily: 'monospace', wordBreak: 'break-all' }}>{enrolment.sharedKey}</Typography>
            {codeForm('Turn on')}
          </>
        ) : (
          <>
            <Typography variant="body2">
              Add a second step at sign-in: a code from an authenticator app on your phone.
            </Typography>
            <Button variant="contained" disabled={setupState.isLoading} onClick={() => void setup()}>
              Set up
            </Button>
          </>
        )}
      </Stack>
    </Paper>
  )
}
