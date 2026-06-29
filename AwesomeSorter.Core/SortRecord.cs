namespace AwesomeSorter.Core;

public readonly record struct SortRecord(string OriginalLine, int StringPartStart, ulong? Number)
{
    public string StringPart => OriginalLine[StringPartStart..];

    public ReadOnlySpan<char> StringPartSpan => OriginalLine.AsSpan(StringPartStart);
}
