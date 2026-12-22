namespace FinoraBank.Ledger.Services;

public static class Money
{
    public const decimal MaxPerTransaction = 1_000_000m;

    public static decimal FromPaise(long paise) => paise / 100m;

    public static bool TryToPaise(decimal amount, out long paise)
    {
        paise = 0;
        if (amount <= 0 || amount > MaxPerTransaction || decimal.Round(amount, 2) != amount)
        {
            return false;
        }

        paise = (long)(amount * 100m);
        return true;
    }

    public static string Mask(string accountNumber) =>
        accountNumber.Length <= 4 ? accountNumber : new string('X', accountNumber.Length - 4) + accountNumber[^4..];
}
