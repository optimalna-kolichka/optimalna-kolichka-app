namespace Basket.Domain.Matching;

/// <summary>Баркод GTIN/EAN-13 (FR-09).</summary>
public static class Gtin
{
    /// <summary>13 цифри с вярна контролна цифра, без вътрешните префикси 020–029, 040–049 и 200–299.</summary>
    public static bool IsValid(string code)
    {
        // Само нули минават контролната цифра, но са празен код: еднакъв баркод би събрал несвързани продукти.
        if (code.Length != 13 || !code.All(char.IsAsciiDigit) || code.All(c => c == '0'))
            return false;
        if (code[0] == '2' || code.StartsWith("02", StringComparison.Ordinal) || code.StartsWith("04", StringComparison.Ordinal))
            return false;

        // GS1: тежести 1, 3, 1, 3, …; с контролната цифра сборът се дели на 10.
        return code.Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum() % 10 == 0;
    }
}
