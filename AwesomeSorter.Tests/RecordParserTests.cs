using AwesomeSorter.Core;
using FluentAssertions;

namespace AwesomeSorter.Tests;

public sealed class RecordParserTests
{
    private readonly RecordParser _parser = new();

    [Theory]
    [InlineData("415. Apple", "Apple", 415)]
    [InlineData("1. Apple. Banana", "Apple. Banana", 1)]
    [InlineData("00042. Leading zero", "Leading zero", 42)]
    public void Parse_extracts_number_and_string_from_numbered_lines(string line, string expectedString, ulong expectedNumber)
    {
        SortRecord record = _parser.Parse(line);

        record.OriginalLine.Should().Be(line);
        record.StringPart.Should().Be(expectedString);
        record.Number.Should().Be(expectedNumber);
    }

    [Theory]
    [InlineData("")]
    [InlineData("No number prefix")]
    [InlineData("12.No required space")]
    [InlineData("12 . Bad prefix")]
    [InlineData("-12. Negative numbers are plain strings")]
    public void Parse_treats_non_matching_lines_as_plain_strings(string line)
    {
        SortRecord record = _parser.Parse(line);

        record.OriginalLine.Should().Be(line);
        record.StringPart.Should().Be(line);
        record.Number.Should().BeNull();
    }

    [Fact]
    public void Parse_supports_numbers_larger_than_int32()
    {
        SortRecord record = _parser.Parse("4294967296. Big");

        record.StringPart.Should().Be("Big");
        record.Number.Should().Be(4294967296UL);
    }
}
