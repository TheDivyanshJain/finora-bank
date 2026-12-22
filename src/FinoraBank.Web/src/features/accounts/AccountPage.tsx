import ArrowBackIcon from '@mui/icons-material/ArrowBack'
import VisibilityIcon from '@mui/icons-material/Visibility'
import VisibilityOffIcon from '@mui/icons-material/VisibilityOff'
import Alert from '@mui/material/Alert'
import Button from '@mui/material/Button'
import IconButton from '@mui/material/IconButton'
import Paper from '@mui/material/Paper'
import Stack from '@mui/material/Stack'
import Table from '@mui/material/Table'
import TableBody from '@mui/material/TableBody'
import TableCell from '@mui/material/TableCell'
import TableContainer from '@mui/material/TableContainer'
import TableHead from '@mui/material/TableHead'
import TablePagination from '@mui/material/TablePagination'
import TableRow from '@mui/material/TableRow'
import Typography from '@mui/material/Typography'
import { useState } from 'react'
import { Link as RouterLink, useParams } from 'react-router'
import { useGetAccountQuery, useGetStatementQuery } from '../../api/bankApi'
import CenteredSpinner from '../../components/CenteredSpinner'
import { formatDateTime, formatMoney } from '../../theme'
import DepositDialog from './DepositDialog'
import TransferDialog from './TransferDialog'

const mask = (accountNumber: string) => 'X'.repeat(accountNumber.length - 4) + accountNumber.slice(-4)

export default function AccountPage() {
  const { accountId = '' } = useParams()
  const [page, setPage] = useState(0)
  const [pageSize, setPageSize] = useState(10)
  const [showNumber, setShowNumber] = useState(false)
  const [depositing, setDepositing] = useState(false)
  const [transferring, setTransferring] = useState(false)

  const account = useGetAccountQuery(accountId)
  const statement = useGetStatementQuery({ accountId, page: page + 1, pageSize })

  if (account.isLoading) {
    return <CenteredSpinner label="Loading account" />
  }

  if (!account.data) {
    return (
      <Stack spacing={2}>
        <Alert severity="error">This account could not be found.</Alert>
        <Button component={RouterLink} to="/" startIcon={<ArrowBackIcon />} sx={{ alignSelf: 'flex-start' }}>
          Back to accounts
        </Button>
      </Stack>
    )
  }

  const { data } = account

  return (
    <Stack spacing={3}>
      <Button component={RouterLink} to="/" startIcon={<ArrowBackIcon />} sx={{ alignSelf: 'flex-start' }}>
        Back to accounts
      </Button>

      <Paper variant="outlined" sx={{ p: 3 }}>
        <Stack direction={{ xs: 'column', sm: 'row' }} sx={{ justifyContent: 'space-between', gap: 2 }}>
          <div>
            <Typography variant="overline" color="text.secondary">
              {data.type} account · {data.status}
            </Typography>
            <Typography variant="h4" component="h1">
              {formatMoney(data.balance)}
            </Typography>
            <Stack direction="row" spacing={0.5} sx={{ alignItems: 'center' }}>
              <Typography color="text.secondary" sx={{ fontFamily: 'monospace' }}>
                {showNumber ? data.accountNumber : mask(data.accountNumber)}
              </Typography>
              <IconButton
                size="small"
                aria-label={showNumber ? 'Hide account number' : 'Show account number'}
                onClick={() => setShowNumber((shown) => !shown)}
              >
                {showNumber ? <VisibilityOffIcon fontSize="small" /> : <VisibilityIcon fontSize="small" />}
              </IconButton>
            </Stack>
          </div>
          <Stack direction="row" spacing={1} sx={{ alignSelf: { sm: 'center' } }}>
            <Button variant="outlined" disabled={data.status !== 'Active'} onClick={() => setDepositing(true)}>
              Deposit
            </Button>
            <Button
              variant="contained"
              disabled={data.status !== 'Active' || data.balance <= 0}
              onClick={() => setTransferring(true)}
            >
              Transfer
            </Button>
          </Stack>
        </Stack>
      </Paper>

      <Paper variant="outlined">
        <Typography variant="h6" component="h2" sx={{ p: 2, pb: 1 }}>
          Statement
        </Typography>
        {statement.error && (
          <Alert severity="error" sx={{ mx: 2, mb: 2 }}>
            Could not load the statement.
          </Alert>
        )}
        <TableContainer>
          <Table size="small">
            <TableHead>
              <TableRow>
                <TableCell>Date</TableCell>
                <TableCell>Description</TableCell>
                <TableCell align="right">Amount</TableCell>
                <TableCell align="right">Balance</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {statement.data?.items.map((line) => (
                <TableRow key={line.id}>
                  <TableCell sx={{ whiteSpace: 'nowrap' }}>{formatDateTime(line.createdAtUtc)}</TableCell>
                  <TableCell>{line.description}</TableCell>
                  <TableCell
                    align="right"
                    sx={{ color: line.type === 'Credit' ? 'success.main' : 'error.main', whiteSpace: 'nowrap' }}
                  >
                    {line.type === 'Credit' ? '+' : '−'}
                    {formatMoney(line.amount)}
                  </TableCell>
                  <TableCell align="right" sx={{ whiteSpace: 'nowrap' }}>
                    {formatMoney(line.balanceAfter)}
                  </TableCell>
                </TableRow>
              ))}
              {statement.data?.totalCount === 0 && (
                <TableRow>
                  <TableCell colSpan={4} align="center" sx={{ py: 4, color: 'text.secondary' }}>
                    No transactions yet
                  </TableCell>
                </TableRow>
              )}
            </TableBody>
          </Table>
        </TableContainer>
        <TablePagination
          component="div"
          count={statement.data?.totalCount ?? 0}
          page={page}
          rowsPerPage={pageSize}
          rowsPerPageOptions={[5, 10, 25]}
          onPageChange={(_, next) => setPage(next)}
          onRowsPerPageChange={(event) => {
            setPageSize(Number(event.target.value))
            setPage(0)
          }}
        />
      </Paper>

      {transferring && (
        <TransferDialog
          accountId={accountId}
          balance={data.balance}
          onClose={() => {
            setTransferring(false)
            setPage(0)
          }}
        />
      )}

      {depositing && (
        <DepositDialog
          accountId={accountId}
          onClose={() => {
            setDepositing(false)
            setPage(0)
          }}
        />
      )}
    </Stack>
  )
}
