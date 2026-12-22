import Box from '@mui/material/Box'
import CircularProgress from '@mui/material/CircularProgress'

export default function CenteredSpinner({ label }: { label: string }) {
  return (
    <Box sx={{ display: 'grid', placeItems: 'center', minHeight: '60vh' }}>
      <CircularProgress aria-label={label} />
    </Box>
  )
}
