import AddIcon from '@mui/icons-material/Add'
import Alert from '@mui/material/Alert'
import Box from '@mui/material/Box'
import Button from '@mui/material/Button'
import Card from '@mui/material/Card'
import CardActionArea from '@mui/material/CardActionArea'
import CardContent from '@mui/material/CardContent'
import Chip from '@mui/material/Chip'
import Stack from '@mui/material/Stack'
import Typography from '@mui/material/Typography'
import { useState } from 'react'
import { Link as RouterLink } from 'react-router'
import { errorMessage, useGetAccountsQuery } from '../../api/bankApi'
import { useAppSelector } from '../../app/store'
import CenteredSpinner from '../../components/CenteredSpinner'
import { formatMoney } from '../../theme'
import OpenAccountDialog from './OpenAccountDialog'

export default function DashboardPage() {
  const profile = useAppSelector((state) => state.auth.profile)
  const { data: accounts, isLoading, error } = useGetAccountsQuery()
  const [opening, setOpening] = useState(false)

  if (isLoading) {
    return <CenteredSpinner label="Loading accounts" />
  }

  const total = accounts?.reduce((sum, account) => sum + account.balance, 0) ?? 0

  return (
    <Stack spacing={3}>
      <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'flex-start', gap: 2 }}>
        <Box>
          <Typography variant="h4" component="h1">
            Welcome, {profile?.fullName.split(' ')[0]}
          </Typography>
          <Typography color="text.secondary">Total balance {formatMoney(total)}</Typography>
        </Box>
        <Button variant="contained" startIcon={<AddIcon />} onClick={() => setOpening(true)}>
          Open account
        </Button>
      </Stack>

      {error && <Alert severity="error">{errorMessage(error, 'Could not load your accounts.')}</Alert>}

      {accounts?.length === 0 && (
        <Alert severity="info">You have no accounts yet. Open a savings or current account to get started.</Alert>
      )}

      <Box sx={{ display: 'grid', gap: 2, gridTemplateColumns: { xs: '1fr', sm: '1fr 1fr' } }}>
        {accounts?.map((account) => (
          <Card key={account.id} variant="outlined">
            <CardActionArea component={RouterLink} to={`/accounts/${account.id}`}>
              <CardContent>
                <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center' }}>
                  <Typography variant="overline" color="text.secondary">
                    {account.type} account
                  </Typography>
                  <Chip
                    size="small"
                    label={account.status}
                    color={account.status === 'Active' ? 'success' : 'default'}
                    variant="outlined"
                  />
                </Stack>
                <Typography variant="h5" sx={{ my: 0.5 }}>
                  {formatMoney(account.balance)}
                </Typography>
                <Typography variant="body2" color="text.secondary" sx={{ fontFamily: 'monospace' }}>
                  {account.accountNumber}
                </Typography>
              </CardContent>
            </CardActionArea>
          </Card>
        ))}
      </Box>

      <OpenAccountDialog open={opening} onClose={() => setOpening(false)} />
    </Stack>
  )
}
