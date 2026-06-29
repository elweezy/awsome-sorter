using AwesomeSorter.Core;

if (args.Length == 1 && args[0] is "--help" or "-h")
{
    PrintUsage();
    return 0;
}

if (args.Length < 2)
{
    PrintUsage();
    return 2;
}

try
{
    string outputPath = args[0];
    long targetBytes = ParseSize(args[1]);
    int uniqueStrings = 10_000;
    int? seed = null;

    for (int i = 2; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--unique-strings":
                uniqueStrings = int.Parse(RequireValue(args, ref i, "--unique-strings"));
                break;
            case "--seed":
                seed = int.Parse(RequireValue(args, ref i, "--seed"));
                break;
            case "--help":
            case "-h":
                PrintUsage();
                return 0;
            default:
                throw new ArgumentException($"Unknown argument: {args[i]}");
        }
    }

    await new TestFileGenerator().GenerateAsync(
        outputPath,
        new TestFileGeneratorOptions(targetBytes, uniqueStrings, seed),
        ConsoleCancel.Token);

    return 0;
}
catch (Exception ex) when (ex is not OperationCanceledException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

static string RequireValue(string[] args, ref int index, string option)
{
    if (index + 1 >= args.Length)
    {
        throw new ArgumentException($"{option} requires a value.");
    }

    index++;
    return args[index];
}

static long ParseSize(string value)
{
    string trimmed = value.Trim();
    long multiplier = 1;
    if (trimmed.EndsWith("kb", StringComparison.OrdinalIgnoreCase))
    {
        multiplier = 1024;
        trimmed = trimmed[..^2];
    }
    else if (trimmed.EndsWith("mb", StringComparison.OrdinalIgnoreCase))
    {
        multiplier = 1024 * 1024;
        trimmed = trimmed[..^2];
    }
    else if (trimmed.EndsWith("gb", StringComparison.OrdinalIgnoreCase))
    {
        multiplier = 1024L * 1024 * 1024;
        trimmed = trimmed[..^2];
    }

    return long.Parse(trimmed) * multiplier;
}

static void PrintUsage()
{
    Console.Error.WriteLine("Usage: AwesomeSorter.Generator <output-file> <target-size-bytes|kb|mb|gb> [--unique-strings N] [--seed N] [--help|-h]");
}

internal static class ConsoleCancel
{
    private static readonly CancellationTokenSource Source = new();

    static ConsoleCancel()
    {
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            Source.Cancel();
        };
    }

    public static CancellationToken Token => Source.Token;
}
