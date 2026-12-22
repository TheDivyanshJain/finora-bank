import { lazy, Suspense } from 'react'
import { Navigate, Route, Routes } from 'react-router'
import { useAppSelector } from './app/store'
import AppLayout from './components/AppLayout'
import CenteredSpinner from './components/CenteredSpinner'
import LoginPage from './features/auth/LoginPage'
import RegisterPage from './features/auth/RegisterPage'

const DashboardPage = lazy(() => import('./features/accounts/DashboardPage'))
const AccountPage = lazy(() => import('./features/accounts/AccountPage'))
const SecurityPage = lazy(() => import('./features/auth/SecurityPage'))

export default function App() {
  const status = useAppSelector((state) => state.auth.status)

  if (status === 'checking') {
    return <CenteredSpinner label="Checking your session" />
  }

  const signedIn = status === 'signedIn'

  return (
    <Suspense fallback={<CenteredSpinner label="Loading" />}>
      <Routes>
        <Route path="/login" element={signedIn ? <Navigate to="/" replace /> : <LoginPage />} />
        <Route path="/register" element={signedIn ? <Navigate to="/" replace /> : <RegisterPage />} />
        <Route element={signedIn ? <AppLayout /> : <Navigate to="/login" replace />}>
          <Route index element={<DashboardPage />} />
          <Route path="accounts/:accountId" element={<AccountPage />} />
          <Route path="security" element={<SecurityPage />} />
        </Route>
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </Suspense>
  )
}
