import AccountBalanceIcon from '@mui/icons-material/AccountBalance'
import Box from '@mui/material/Box'
import Paper from '@mui/material/Paper'
import Stack from '@mui/material/Stack'
import Typography from '@mui/material/Typography'
import type { FormEvent, ReactNode } from 'react'

interface AuthCardProps {
  title: string
  onSubmit: () => void
  children: ReactNode
}

export default function AuthCard({ title, onSubmit, children }: AuthCardProps) {
  function handleSubmit(event: FormEvent) {
    event.preventDefault()
    onSubmit()
  }

  return (
    <Box sx={{ display: 'grid', placeItems: 'center', minHeight: '100vh', p: 2 }}>
      <Paper variant="outlined" sx={{ p: 4, width: '100%', maxWidth: 420 }}>
        <Stack component="form" noValidate spacing={2.5} onSubmit={handleSubmit}>
          <Stack direction="row" spacing={1} sx={{ alignItems: 'center', color: 'primary.main' }}>
            <AccountBalanceIcon />
            <Typography variant="h6">Finora Bank</Typography>
          </Stack>
          <Typography variant="h5" component="h1">
            {title}
          </Typography>
          {children}
        </Stack>
      </Paper>
    </Box>
  )
}
