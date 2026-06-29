namespace AwesomeSorter.Core;

public sealed class SortRecordComparer : IComparer<SortRecord>
{
    public int Compare(SortRecord x, SortRecord y)
    {
        int stringComparison = x.StringPartSpan.CompareTo(y.StringPartSpan, StringComparison.Ordinal);
        if (stringComparison != 0)
        {
            return stringComparison;
        }

        return CompareNullableNumber(x.Number, y.Number);
    }

    private static int CompareNullableNumber(ulong? x, ulong? y)
    {
        if (x == y)
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        return x.Value.CompareTo(y.Value);
    }
}
