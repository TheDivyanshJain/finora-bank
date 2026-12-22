import { createTheme } from '@mui/material/styles'

export const theme = createTheme({
  palette: {
    primary: { main: '#0B5D51' },
    secondary: { main: '#C8922A' },
    background: { default: '#F4F7F6' },
  },
  shape: { borderRadius: 10 },
  typography: {
    fontFamily: '"Segoe UI", Roboto, Helvetica, Arial, sans-serif',
    h4: { fontWeight: 600 },
    h5: { fontWeight: 600 },
    button: { textTransform: 'none', fontWeight: 600 },
  },
})

const rupees = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR' })

export const formatMoney = (amount: number) => rupees.format(amount)

export const formatDateTime = (isoUtc: string) =>
  new Date(isoUtc.endsWith('Z') ? isoUtc : `${isoUtc}Z`).toLocaleString('en-IN', {
    dateStyle: 'medium',
    timeStyle: 'short',
  })
