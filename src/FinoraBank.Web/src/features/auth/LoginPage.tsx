import Alert from '@mui/material/Alert'
import Button from '@mui/material/Button'
import Link from '@mui/material/Link'
import TextField from '@mui/material/TextField'
import Typography from '@mui/material/Typography'
import { useState } from 'react'
import { Link as RouterLink } from 'react-router'
import { errorMessage } from '../../api/bankApi'
import { useAppDispatch } from '../../app/store'
import AuthCard from '../../components/AuthCard'
import { signIn, signInWithCode } from './session'
import { validateEmail } from './validation'

export default function LoginPage() {
  const dispatch = useAppDispatch()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [submitted, setSubmitted] = useState(false)
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<string | null>(null)
  const [mfaToken, setMfaToken] = useState<string | null>(null)
  const [code, setCode] = useState('')

  const emailError = validateEmail(email)
  const passwordError = password ? null : 'Enter your password'

  async function submit() {
    setSubmitted(true)
    setFailure(null)
    if (emailError || passwordError) {
      return
    }

    setBusy(true)
    try {
      const challenge = await dispatch(signIn(email.trim(), password))
      if (challenge) {
        setMfaToken(challenge)
        setPassword('')
        setSubmitted(false)
        setBusy(false)
      }
    } catch (error) {
      setFailure(errorMessage(error, 'Could not sign in. Please try again.'))
      setBusy(false)
    }
  }

  async function verify() {
    setSubmitted(true)
    setFailure(null)
    if (!code.trim()) {
      return
    }

    setBusy(true)
    try {
      await dispatch(signInWithCode(mfaToken!, code.trim()))
    } catch (error) {
      setFailure(errorMessage(error, 'Could not verify the code.'))
      setBusy(false)
    }
  }

  if (mfaToken) {
    return (
      <AuthCard title="Two-step verification" onSubmit={() => void verify()}>
        {failure && <Alert severity="error">{failure}</Alert>}
        <Typography variant="body2">Enter the 6-digit code from your authenticator app, or a recovery code.</Typography>
        <TextField
          label="Verification code"
          autoComplete="one-time-code"
          autoFocus
          value={code}
          onChange={(event) => setCode(event.target.value)}
          error={submitted && !code.trim()}
        />
        <Button type="submit" variant="contained" size="large" disabled={busy}>
          Verify
        </Button>
        <Button
          onClick={() => {
            setMfaToken(null)
            setCode('')
            setFailure(null)
            setSubmitted(false)
            setBusy(false)
          }}
        >
          Start again
        </Button>
      </AuthCard>
    )
  }

  return (
    <AuthCard title="Sign in" onSubmit={() => void submit()}>
      {failure && <Alert severity="error">{failure}</Alert>}
      <TextField
        label="Email"
        type="email"
        autoComplete="username"
        autoFocus
        value={email}
        onChange={(event) => setEmail(event.target.value)}
        error={submitted && !!emailError}
        helperText={submitted ? emailError : undefined}
      />
      <TextField
        label="Password"
        type="password"
        autoComplete="current-password"
        value={password}
        onChange={(event) => setPassword(event.target.value)}
        error={submitted && !!passwordError}
        helperText={submitted ? passwordError : undefined}
      />
      <Button type="submit" variant="contained" size="large" disabled={busy}>
        {busy ? 'Signing in…' : 'Sign in'}
      </Button>
      <Typography variant="body2">
        New to Finora Bank?{' '}
        <Link component={RouterLink} to="/register">
          Open an online banking profile
        </Link>
      </Typography>
    </AuthCard>
  )
}
