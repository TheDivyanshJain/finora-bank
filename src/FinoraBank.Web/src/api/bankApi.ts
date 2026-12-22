import {
  createApi,
  fetchBaseQuery,
  type BaseQueryFn,
  type FetchArgs,
  type FetchBaseQueryError,
} from '@reduxjs/toolkit/query/react'
import type { RootState } from '../app/store'
import { sessionEnded, tokenReceived, type Profile } from '../features/auth/authSlice'

export interface TokenResponse {
  accessToken: string
  expiresAtUtc: string
}

export interface LoginResponse {
  mfaRequired?: boolean
  mfaToken?: string | null
  accessToken?: string | null
  expiresAtUtc?: string | null
}

export type AccountType = 'Savings' | 'Current'
export type AccountStatus = 'Active' | 'Frozen' | 'Closed'

export interface AccountSummary {
  id: string
  accountNumber: string
  type: AccountType
  status: AccountStatus
  balance: number
  currency: string
}

export interface AccountDetail extends AccountSummary {
  createdAtUtc: string
}

export interface StatementLine {
  id: number
  type: 'Credit' | 'Debit'
  amount: number
  balanceAfter: number
  description: string
  reference: string
  createdAtUtc: string
}

export interface StatementPage {
  items: StatementLine[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
}

export interface TransferView {
  id: string
  status: 'Pending' | 'Completed' | 'Failed'
  fromAccountId: string
  toAccountNumber: string
  amount: number
  description: string
  failureReason: string | null
  createdAtUtc: string
  completedAtUtc: string | null
}

export interface TransferInput {
  fromAccountId: string
  toAccountNumber: string
  amount: number
  description?: string
  idempotencyKey: string
}

const rawBaseQuery = fetchBaseQuery({
  baseUrl: `${window.location.origin}/api/v1`,
  credentials: 'same-origin',
  prepareHeaders: (headers, { getState }) => {
    const token = (getState() as RootState).auth.accessToken
    if (token) {
      headers.set('Authorization', `Bearer ${token}`)
    }
    return headers
  },
})

const noRefreshFor = ['/auth/login', '/auth/login/mfa', '/auth/register', '/auth/refresh', '/auth/logout']

// Shared by every request that fails with 401 at the same moment, so the refresh cookie is rotated once.
let refreshing: Promise<boolean> | null = null

const baseQueryWithRefresh: BaseQueryFn<string | FetchArgs, unknown, FetchBaseQueryError> = async (
  args,
  api,
  extraOptions,
) => {
  let result = await rawBaseQuery(args, api, extraOptions)
  const url = typeof args === 'string' ? args : args.url

  if (result.error?.status === 401 && !noRefreshFor.includes(url)) {
    refreshing ??= (async () => {
      const refreshed = await rawBaseQuery({ url: '/auth/refresh', method: 'POST' }, api, extraOptions)
      if (refreshed.data) {
        api.dispatch(tokenReceived((refreshed.data as TokenResponse).accessToken))
        return true
      }
      api.dispatch(sessionEnded())
      return false
    })().finally(() => {
      refreshing = null
    })

    if (await refreshing) {
      result = await rawBaseQuery(args, api, extraOptions)
    }
  }

  return result
}

export const bankApi = createApi({
  reducerPath: 'bankApi',
  baseQuery: baseQueryWithRefresh,
  tagTypes: ['Accounts', 'Statement'],
  endpoints: (build) => ({
    register: build.mutation<{ userId: string }, { email: string; password: string; fullName: string }>({
      query: (body) => ({ url: '/auth/register', method: 'POST', body }),
    }),
    loginMfa: build.mutation<LoginResponse, { mfaToken: string; code: string }>({
      query: (body) => ({ url: '/auth/login/mfa', method: 'POST', body }),
    }),
    setupMfa: build.mutation<{ sharedKey: string; otpAuthUri: string }, void>({
      query: () => ({ url: '/auth/mfa/setup', method: 'POST' }),
    }),
    enableMfa: build.mutation<{ recoveryCodes: string[] }, { code: string }>({
      query: (body) => ({ url: '/auth/mfa/enable', method: 'POST', body }),
    }),
    disableMfa: build.mutation<void, { code: string }>({
      query: (body) => ({ url: '/auth/mfa/disable', method: 'POST', body }),
    }),
    login: build.mutation<LoginResponse, { email: string; password: string }>({
      query: (body) => ({ url: '/auth/login', method: 'POST', body }),
    }),
    refresh: build.mutation<TokenResponse, void>({
      query: () => ({ url: '/auth/refresh', method: 'POST' }),
    }),
    logout: build.mutation<void, void>({
      query: () => ({ url: '/auth/logout', method: 'POST' }),
    }),
    getProfile: build.query<Profile, void>({
      query: () => '/auth/me',
    }),
    getAccounts: build.query<AccountSummary[], void>({
      query: () => '/accounts',
      providesTags: ['Accounts'],
    }),
    getAccount: build.query<AccountDetail, string>({
      query: (id) => `/accounts/${id}`,
      providesTags: ['Accounts'],
    }),
    openAccount: build.mutation<AccountDetail, { type: AccountType }>({
      query: (body) => ({ url: '/accounts', method: 'POST', body }),
      invalidatesTags: ['Accounts'],
    }),
    deposit: build.mutation<
      StatementLine,
      { accountId: string; amount: number; description?: string; idempotencyKey: string }
    >({
      query: ({ accountId, idempotencyKey, ...body }) => ({
        url: `/accounts/${accountId}/deposits`,
        method: 'POST',
        body,
        headers: { 'Idempotency-Key': idempotencyKey },
      }),
      invalidatesTags: ['Accounts', 'Statement'],
    }),
    getStatement: build.query<StatementPage, { accountId: string; page: number; pageSize: number }>({
      query: ({ accountId, page, pageSize }) => ({
        url: `/accounts/${accountId}/transactions`,
        params: { page, pageSize },
      }),
      providesTags: ['Statement'],
    }),
    createTransfer: build.mutation<TransferView, TransferInput>({
      query: ({ idempotencyKey, ...body }) => ({
        url: '/transfers',
        method: 'POST',
        body,
        headers: { 'Idempotency-Key': idempotencyKey },
      }),
    }),
    getTransfer: build.query<TransferView, string>({
      query: (id) => `/transfers/${id}`,
    }),
  }),
})

export const {
  useCreateTransferMutation,
  useSetupMfaMutation,
  useEnableMfaMutation,
  useDisableMfaMutation,
  useGetTransferQuery,
  useGetAccountsQuery,
  useGetAccountQuery,
  useOpenAccountMutation,
  useDepositMutation,
  useGetStatementQuery,
} = bankApi

interface ProblemDetails {
  title?: string
  detail?: string
  errors?: Record<string, string[]>
}

export function errorMessage(error: unknown, fallback = 'Something went wrong. Please try again.'): string {
  if (typeof error !== 'object' || error === null || !('status' in error)) {
    return fallback
  }

  const { status, data } = error as { status: number | string; data?: ProblemDetails }
  if (status === 429) {
    return 'Too many attempts. Please wait a minute and try again.'
  }
  if (status === 'FETCH_ERROR') {
    return 'The bank service cannot be reached right now.'
  }

  const fieldErrors = data?.errors ? Object.values(data.errors).flat() : []
  if (fieldErrors.length > 0) {
    return fieldErrors.join(' ')
  }
  return data?.detail ?? data?.title ?? fallback
}
