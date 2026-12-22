import CheckCircleIcon from '@mui/icons-material/CheckCircle'
import RadioButtonUncheckedIcon from '@mui/icons-material/RadioButtonUnchecked'
import Alert from '@mui/material/Alert'
import Button from '@mui/material/Button'
import Link from '@mui/material/Link'
import Stack from '@mui/material/Stack'
import TextField from '@mui/material/TextField'
import Typography from '@mui/material/Typography'
import { useState } from 'react'
import { Link as RouterLink } from 'react-router'
import { bankApi, errorMessage } from '../../api/bankApi'
import { useAppDispatch } from '../../app/store'
import AuthCard from '../../components/AuthCard'
import { signIn } from './session'
import { passwordRules, validateEmail, validateFullName, validatePassword } from './validation'

export default function RegisterPage() {
  const dispatch = useAppDispatch()
  const [fullName, setFullName] = useState('')
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const [submitted, setSubmitted] = useState(false)
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<string | null>(null)

  const errors = {
    fullName: validateFullName(fullName),
    email: validateEmail(email),
    password: validatePassword(password),
    confirm: confirm === password ? null : 'Passwords do not match',
  }

  async function submit() {
    setSubmitted(true)
    setFailure(null)
    if (Object.values(errors).some(Boolean)) {
      return
    }

    setBusy(true)
    try {
      await dispatch(
        bankApi.endpoints.register.initiate({ email: email.trim(), password, fullName: fullName.trim() }),
      ).unwrap()
      await dispatch(signIn(email.trim(), password))
    } catch (error) {
      setFailure(errorMessage(error, 'Could not create the profile. Please try again.'))
      setBusy(false)
    }
  }

  return (
    <AuthCard title="Create your profile" onSubmit={() => void submit()}>
      {failure && <Alert severity="error">{failure}</Alert>}
      <TextField
        label="Full name"
        autoComplete="name"
        autoFocus
        value={fullName}
        onChange={(event) => setFullName(event.target.value)}
        error={submitted && !!errors.fullName}
        helperText={submitted ? errors.fullName : undefined}
      />
      <TextField
        label="Email"
        type="email"
        autoComplete="username"
        value={email}
        onChange={(event) => setEmail(event.target.value)}
        error={submitted && !!errors.email}
        helperText={submitted ? errors.email : undefined}
      />
      <TextField
        label="Password"
        type="password"
        autoComplete="new-password"
        value={password}
        onChange={(event) => setPassword(event.target.value)}
        error={submitted && !!errors.password}
        helperText={submitted ? errors.password : undefined}
      />
      <Stack component="ul" spacing={0.25} sx={{ listStyle: 'none', p: 0, m: 0 }} aria-label="Password rules">
        {passwordRules.map((rule) => {
          const met = rule.test(password)
          return (
            <Stack
              key={rule.label}
              component="li"
              direction="row"
              spacing={1}
              sx={{ alignItems: 'center', color: met ? 'success.main' : 'text.secondary' }}
            >
              {met ? <CheckCircleIcon fontSize="small" /> : <RadioButtonUncheckedIcon fontSize="small" />}
              <Typography variant="body2">{rule.label}</Typography>
            </Stack>
          )
        })}
      </Stack>
      <TextField
        label="Confirm password"
        type="password"
        autoComplete="new-password"
        value={confirm}
        onChange={(event) => setConfirm(event.target.value)}
        error={submitted && !!errors.confirm}
        helperText={submitted ? errors.confirm : undefined}
      />
      <Button type="submit" variant="contained" size="large" disabled={busy}>
        {busy ? 'Creating profile…' : 'Create profile'}
      </Button>
      <Typography variant="body2">
        Already registered?{' '}
        <Link component={RouterLink} to="/login">
          Sign in
        </Link>
      </Typography>
    </AuthCard>
  )
}
