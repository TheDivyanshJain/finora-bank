import { configureStore } from '@reduxjs/toolkit'
import { useDispatch, useSelector } from 'react-redux'
import { bankApi } from '../api/bankApi'
import authReducer from '../features/auth/authSlice'

export function createStore() {
  return configureStore({
    reducer: {
      auth: authReducer,
      [bankApi.reducerPath]: bankApi.reducer,
    },
    middleware: (getDefault) => getDefault().concat(bankApi.middleware),
  })
}

export const store = createStore()

export type RootState = ReturnType<typeof store.getState>
export type AppDispatch = typeof store.dispatch

export const useAppDispatch = useDispatch.withTypes<AppDispatch>()
export const useAppSelector = useSelector.withTypes<RootState>()
