namespace Mist.Common.Diagnostics;

internal sealed class RegistryNumbers
{
    private readonly Dictionary<string, int> positions;

    public RegistryNumbers(IReadOnlyList<string> numbers)
    {
        positions = new Dictionary<string, int>(StringComparer.Ordinal);
        for(var position = 0; position < numbers.Count; position++)
        {
            _ = positions.TryAdd(numbers[position], position);
        }
    }

    public int? Find(string code)
    {
        if(positions.TryGetValue(code, out var position))
        {
            return position;
        }

        return null;
    }

    public int? PositionOf(string? number)
    {
        return Find(number ?? "");
    }
}