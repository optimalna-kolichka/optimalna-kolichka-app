
using System.Globalization;

namespace Basket.Infrastructure.Import;

public sealed class KzpRowValidator
{
    public KzpRowValidationResult Validate(KzpCsvRow row)
    {
        var errors = new List<string>();

        if (row.Ekatte.Length != 5 ||
            !row.Ekatte.All(char.IsAsciiDigit))
        {
            errors.Add("Invalid Ekatte");
        }

        if (string.IsNullOrWhiteSpace(row.StoreName))
            errors.Add("Missing store name");

        if (string.IsNullOrWhiteSpace(row.ProductName))
            errors.Add("Missing product name");

        if (string.IsNullOrWhiteSpace(row.ProductCode))
            errors.Add("Missing product code");

        if (!short.TryParse(
                row.Category,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var category) ||
            category is < 1 or > 101)
        {
            errors.Add("unknown_category");
        }


        var retailPrice = 0m;

        if (string.IsNullOrWhiteSpace(row.RetailPrice))
        {
            errors.Add("empty_price");
        }
        else if (!TryParsePrice(row.RetailPrice, out retailPrice))
        {
            errors.Add("invalid_price");
        }
        else
        {
            retailPrice = Math.Round(
                retailPrice,
                2,
                MidpointRounding.AwayFromZero);

            if (retailPrice <= 0)
                errors.Add("zero_price");
        }


        if (!TryParsePrice(row.RetailPrice, out retailPrice))
        {
            errors.Add("Invalid retail price");
        }
        else
        {
            retailPrice = Math.Round(
                retailPrice,
                2,
                MidpointRounding.AwayFromZero);

            if (retailPrice <= 0)
                errors.Add("Invalid retail price");
        }

        decimal? promoPrice = null;

        if (!string.IsNullOrWhiteSpace(row.PromoPrice))
        {
            if (!TryParsePrice(row.PromoPrice, out var parsedPromo))
            {
                errors.Add("Invalid promo price");
            }
            else
            {
                parsedPromo = Math.Round(
                    parsedPromo,
                    2,
                    MidpointRounding.AwayFromZero);

                if (parsedPromo < 0)
                    errors.Add("Invalid promo price");
                else if (parsedPromo > 0 &&
                         parsedPromo < retailPrice)
                    promoPrice = parsedPromo;
            }
        }

        return new KzpRowValidationResult(
            errors.Count == 0,
            retailPrice,
            promoPrice,
            errors);
    }



    private static bool TryParsePrice(
        string value,
        out decimal price)
    {
        price = 0m;

        if (string.IsNullOrWhiteSpace(value))
            return false;

        var normalized = value.Trim();

        // Bulgarian CSV decimal separator.
        if (normalized.Contains(',') && !normalized.Contains('.'))
        {
            normalized = normalized.Replace(',', '.');
        }
        // Ambiguous mixed separators are rejected.
        else if (normalized.Contains(',') && normalized.Contains('.'))
        {
            return false;
        }

        return decimal.TryParse(
            normalized,
            NumberStyles.AllowLeadingSign |
            NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out price);
    }

}

public sealed record KzpRowValidationResult(
    bool IsValid,
    decimal RetailPrice,
    decimal? PromoPrice,
    IReadOnlyList<string> Errors);
