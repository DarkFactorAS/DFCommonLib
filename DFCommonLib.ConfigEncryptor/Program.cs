using DFCommonLib.Utils;
using System.Text.Json;
using DFCommonLib.ConfigEncryptor;

if (args.Length < 2)
{
    PrintUsage();
    return 1;
}

var encryptionKey = args[0];

if (string.IsNullOrWhiteSpace(encryptionKey))
{
    Console.Error.WriteLine("Encryption key is required.");
    return 1;
}

if (args[1] is "--file" or "-f")
{
    if (args.Length < 3)
    {
        Console.Error.WriteLine("File mode requires a file path argument.");
        PrintUsage();
        return 1;
    }

    var filePath = args[2];
    var trailingArgs = args.Skip(3).ToArray();
    var writeOutputFile = false;
    string? outputFilePathArg = null;
    for (var index = 0; index < trailingArgs.Length; index++)
    {
        var arg = trailingArgs[index];
        if (arg is "--out" or "-o")
        {
            writeOutputFile = true;

            if (index + 1 < trailingArgs.Length &&
                !trailingArgs[index + 1].StartsWith("-", StringComparison.Ordinal))
            {
                outputFilePathArg = trailingArgs[index + 1];
                index++;
            }

            continue;
        }

        Console.Error.WriteLine($"Unknown argument for file mode: {arg}");
        PrintUsage();
        return 1;
    }

    if (!File.Exists(filePath))
    {
        Console.Error.WriteLine($"Config file not found: {filePath}");
        return 1;
    }

    try
    {
        var fileContent = File.ReadAllText(filePath);
        var encryptedContent = ConfigFileEncryptor.EncryptJson(fileContent, encryptionKey);
        if (writeOutputFile)
        {
            var encryptedFilePath = string.IsNullOrWhiteSpace(outputFilePathArg)
                ? BuildEncryptedFilePath(filePath)
                : outputFilePathArg;
            File.WriteAllText(encryptedFilePath, encryptedContent + Environment.NewLine);
            Console.WriteLine($"Encrypted configuration values written to '{encryptedFilePath}'.");
        }

        if ( !writeOutputFile)
        {
            Console.WriteLine(encryptedContent);
        }
        return 0;
    }
    catch (JsonException ex)
    {
        Console.Error.WriteLine($"Invalid JSON in config file: {ex.Message}");
        return 1;
    }
    catch (ArgumentException ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        return 1;
    }
    catch (InvalidOperationException ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        return 1;
    }
}

var input = string.Join(" ", args.Skip(1));
if (string.IsNullOrWhiteSpace(input))
{
    Console.Error.WriteLine("Value to encrypt is required.");
    PrintUsage();
    return 1;
}

try
{
    Console.WriteLine(DFCrypt.Encrypt(input, encryptionKey));
    return 0;
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    return 1;
}

static void PrintUsage()
{
    Console.WriteLine("Usage:");
    Console.WriteLine("  dotnet run --project DFCommonLib.ConfigEncryptor -- <encryptionKey> <value>");
    Console.WriteLine("  dotnet run --project DFCommonLib.ConfigEncryptor -- <encryptionKey> --file <configFilePath> [--out [outputFilePath]]");
}

static string BuildEncryptedFilePath(string inputFilePath)
{
    var directory = Path.GetDirectoryName(inputFilePath) ?? string.Empty;
    var fileName = Path.GetFileName(inputFilePath);
    return Path.Combine(directory, $"encrypted-{fileName}");
}
