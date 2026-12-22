import { validateAmount, validateEmail, validatePassword } from './validation'

describe('validateEmail', () => {
  it.each(['asha@example.com', ' asha@example.co.in '])('accepts %s', (value) => {
    expect(validateEmail(value)).toBeNull()
  })

  it.each(['', 'asha', 'asha@', 'asha@example', 'a b@example.com'])('rejects "%s"', (value) => {
    expect(validateEmail(value)).not.toBeNull()
  })
})

describe('validatePassword', () => {
  it('accepts a password that meets every rule', () => {
    expect(validatePassword('Str0ng!Passw0rd')).toBeNull()
  })

  it.each(['Sh0rt!A', 'alllowercase123!', 'ALLUPPERCASE123!', 'NoDigitsHere!!', 'NoSymbolHere123'])(
    'rejects %s',
    (value) => {
      expect(validatePassword(value)).not.toBeNull()
    },
  )
})

describe('validateAmount', () => {
  it.each(['1', '0.01', '250.5', '1000000'])('accepts %s', (value) => {
    expect(validateAmount(value)).toBeNull()
  })

  it.each(['', '0', '-5', '10.001', '1000000.01', '1e3', 'abc'])('rejects "%s"', (value) => {
    expect(validateAmount(value)).not.toBeNull()
  })
})
