using AwesomeSorter.Core;
using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;

namespace AwesomeSorter.Tests;

public sealed class SortRecordComparerTests
{
    private static readonly RecordParser Parser = new();
    private static readonly SortRecordComparer Comparer = new();

    [Fact]
    public void Compare_orders_by_string_then_number()
    {
        string[] input =
        [
            "415. Apple",
            "30432. Something something something",
            "1. Apple",
            "32. Cherry is the best",
            "2. Banana is yellow",
            "Plain",
            "Plain"
        ];

        string[] sorted = input
            .Select(Parser.Parse)
            .Order(Comparer)
            .Select(record => record.OriginalLine)
            .ToArray();

        sorted.Should().Equal(
            "1. Apple",
            "415. Apple",
            "2. Banana is yellow",
            "32. Cherry is the best",
            "Plain",
            "Plain",
            "30432. Something something something");
    }

    [Fact]
    public void Compare_places_plain_string_before_numbered_record_with_same_string()
    {
        SortRecord plain = Parser.Parse("Apple");
        SortRecord numbered = Parser.Parse("1. Apple");

        Comparer.Compare(plain, numbered).Should().BeNegative();
    }

    [Property(MaxTest = 200)]
    public bool Compare_is_antisymmetric(NonNull<string> left, NonNull<string> right)
    {
        SortRecord x = Parser.Parse(left.Get);
        SortRecord y = Parser.Parse(right.Get);

        return Math.Sign(Comparer.Compare(x, y)) == -Math.Sign(Comparer.Compare(y, x));
    }

    [Property(MaxTest = 200)]
    public bool Sorting_records_produces_non_decreasing_pairs(string[] lines)
    {
        SortRecord[] sorted = lines.Select(line => Parser.Parse(line ?? string.Empty)).Order(Comparer).ToArray();

        bool ordered = sorted.Zip(sorted.Skip(1), (left, right) => Comparer.Compare(left, right) <= 0).All(value => value);

        return ordered;
    }
}
