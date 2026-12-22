export const passwordRules = [
  { label: 'At least 10 characters', test: (value: string) => value.length >= 10 },
  { label: 'An uppercase letter', test: (value: string) => /[A-Z]/.test(value) },
  { label: 'A lowercase letter', test: (value: string) => /[a-z]/.test(value) },
  { label: 'A number', test: (value: string) => /\d/.test(value) },
  { label: 'A symbol', test: (value: string) => /[^A-Za-z0-9]/.test(value) },
]

export function validateEmail(value: string): string | null {
  return /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value.trim()) ? null : 'Enter a valid email address'
}

export function validatePassword(value: string): string | null {
  return passwordRules.every((rule) => rule.test(value)) ? null : 'Password does not meet all the rules below'
}

export function validateFullName(value: string): string | null {
  return value.trim().length >= 2 ? null : 'Enter your full name'
}

export function validateAccountNumber(value: string): string | null {
  return /^\d{12}$/.test(value.trim()) ? null : 'Enter the 12-digit account number'
}

export const maxDeposit = 1_000_000

export function validateAmount(value: string): string | null {
  if (!/^\d+(\.\d{1,2})?$/.test(value.trim())) {
    return 'Enter an amount in rupees with at most two decimals'
  }
  const amount = Number(value)
  if (amount <= 0) {
    return 'Amount must be more than zero'
  }
  if (amount > maxDeposit) {
    return 'Amount cannot be more than ₹10,00,000'
  }
  return null
}
