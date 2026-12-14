
namespace Basket.Infrastructure.Import;

public sealed record ChainIdentity(
    string Name,
    string Eik);

public sealed class ChainResolver
{
    public ChainIdentity Resolve(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException(
                "Chain file name cannot be empty.",
                nameof(fileName));
        }

        var normalizedName = fileName
            .Replace('\\', '/')
            .Split('/')
            .Last();

        var chainName = Path.GetFileNameWithoutExtension(normalizedName);

        var separatorIndex = chainName.LastIndexOf('_');

        if (separatorIndex < 0 || separatorIndex == chainName.Length - 1)
        {
            throw new InvalidDataException(
                $"Invalid chain file name: {fileName}");
        }

        var eik = chainName[(separatorIndex + 1)..];

        if (eik.Length != 9 || !eik.All(char.IsAsciiDigit))
        {
            throw new InvalidDataException(
                $"Invalid EIK in chain file name: {fileName}");
        }

        return new ChainIdentity(chainName, eik);
    }
}
