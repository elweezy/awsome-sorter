namespace AwesomeSorter.Core;

public sealed class RecordParser
{
    public SortRecord Parse(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        int dotIndex = line.IndexOf(". ", StringComparison.Ordinal);
        if (dotIndex <= 0)
        {
            return new SortRecord(line, 0, null);
        }

        ReadOnlySpan<char> numberSpan = line.AsSpan(0, dotIndex);
        foreach (char c in numberSpan)
        {
            if (!char.IsAsciiDigit(c))
            {
                return new SortRecord(line, 0, null);
            }
        }

        if (!ulong.TryParse(numberSpan, out ulong number))
        {
            return new SortRecord(line, 0, null);
        }

        return new SortRecord(line, dotIndex + 2, number);
    }
}
