import AccountBalanceIcon from '@mui/icons-material/AccountBalance'
import AppBar from '@mui/material/AppBar'
import Box from '@mui/material/Box'
import Button from '@mui/material/Button'
import Container from '@mui/material/Container'
import Toolbar from '@mui/material/Toolbar'
import Typography from '@mui/material/Typography'
import { Link as RouterLink, Outlet } from 'react-router'
import { useAppDispatch, useAppSelector } from '../app/store'
import { signOut } from '../features/auth/session'
import { useIdleSignOut } from '../features/auth/useIdleSignOut'

export default function AppLayout() {
  const dispatch = useAppDispatch()
  const profile = useAppSelector((state) => state.auth.profile)
  useIdleSignOut()

  return (
    <Box sx={{ minHeight: '100vh' }}>
      <AppBar position="static" elevation={0}>
        <Toolbar sx={{ gap: 1.5 }}>
          <AccountBalanceIcon />
          <Typography
            variant="h6"
            component={RouterLink}
            to="/"
            sx={{ flexGrow: 1, color: 'inherit', textDecoration: 'none' }}
          >
            Finora Bank
          </Typography>
          <Typography variant="body2" sx={{ display: { xs: 'none', sm: 'block' } }}>
            {profile?.fullName}
          </Typography>
          <Button color="inherit" size="small" component={RouterLink} to="/security">
            Security
          </Button>
          <Button color="inherit" variant="outlined" size="small" onClick={() => void dispatch(signOut())}>
            Sign out
          </Button>
        </Toolbar>
      </AppBar>
      <Container maxWidth="md" sx={{ py: 4 }}>
        <Outlet />
      </Container>
    </Box>
  )
}
