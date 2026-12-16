using DFCommonLib.Utils;
using System.Text.Json;
using DFCommonLib.ConfigEncryptor;

// DFCommonLib_EncryptionKey is the established name (CI workflow, docs). The
// upper-case variant is also accepted; environment variable names are
// case-sensitive on Linux, so both are checked explicitly.
const string KeyEnvironmentVariable = "DFCommonLib_EncryptionKey";
const string KeyEnvironmentVariableUpper = "DFCOMMONLIB_ENCRYPTIONKEY";

if (args.Length == 0)
{
    PrintUsage();
    return 1;
}

if (args[0] is "--file" or "-f")
{
    var envKey = Environment.GetEnvironmentVariable(KeyEnvironmentVariable);
    if (string.IsNullOrWhiteSpace(envKey))
    {
        envKey = Environment.GetEnvironmentVariable(KeyEnvironmentVariableUpper);
    }

    if (string.IsNullOrWhiteSpace(envKey))
    {
        Console.Error.WriteLine($"Encryption key is required. Pass it as the first argument or set {KeyEnvironmentVariable} (or {KeyEnvironmentVariableUpper}).");
        return 1;
    }

    if (args.Length < 2)
    {
        Console.Error.WriteLine("File mode requires a file path argument.");
        PrintUsage();
        return 1;
    }

    return RunFileMode(envKey, args[1], args.Skip(2).ToArray());
}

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

    return RunFileMode(encryptionKey, args[2], args.Skip(3).ToArray());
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

static int RunFileMode(string key, string filePath, string[] trailingArgs)
{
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
        // The whole file is read and encrypted before anything is written, and
        // the output is written to a temporary file that atomically replaces the
        // target, so --out may safely point at the input file (in-place encryption).
        var fileContent = File.ReadAllText(filePath);
        var encryptedContent = ConfigFileEncryptor.EncryptJson(fileContent, key);
        if (writeOutputFile)
        {
            var encryptedFilePath = string.IsNullOrWhiteSpace(outputFilePathArg)
                ? BuildEncryptedFilePath(filePath)
                : outputFilePathArg;
            WriteFileAtomically(encryptedFilePath, encryptedContent + Environment.NewLine);
            Console.WriteLine($"Encrypted configuration values written to '{encryptedFilePath}'.");
        }
        else
        {
            Console.WriteLine(encryptedContent);
        }
        return 0;
    }
    catch (JsonException)
    {
        // Do not echo the exception message: it may reference file content.
        Console.Error.WriteLine("Invalid JSON in config file.");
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

static void PrintUsage()
{
    Console.WriteLine("Usage:");
    Console.WriteLine("  dotnet run --project DFCommonLib.ConfigEncryptor -- --file <configFilePath> [--out [outputFilePath]]   (key read from DFCommonLib_EncryptionKey or DFCOMMONLIB_ENCRYPTIONKEY)");
    Console.WriteLine("  dotnet run --project DFCommonLib.ConfigEncryptor -- <encryptionKey> <value>");
    Console.WriteLine("  dotnet run --project DFCommonLib.ConfigEncryptor -- <encryptionKey> --file <configFilePath> [--out [outputFilePath]]");
}

static void WriteFileAtomically(string targetPath, string content)
{
    // Write to a temporary file in the same directory (same volume) and then
    // move it over the target, so an interruption never leaves the target
    // empty or partially written.
    var fullTargetPath = Path.GetFullPath(targetPath);
    var directory = Path.GetDirectoryName(fullTargetPath) ?? Directory.GetCurrentDirectory();
    var tempPath = Path.Combine(directory, $".{Path.GetFileName(fullTargetPath)}.{Guid.NewGuid():N}.tmp");
    // On Unix the replacement is a new inode, so it would otherwise get the
    // umask's default permissions and could widen e.g. a 0600 secret file.
    // Create the temp file owner-only and then apply the original mode.
    UnixFileMode? existingMode = !OperatingSystem.IsWindows() && File.Exists(fullTargetPath)
        ? File.GetUnixFileMode(fullTargetPath)
        : null;
    try
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (existingMode.HasValue)
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (var stream = new FileStream(tempPath, options))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(content);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        if (existingMode.HasValue && !OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(tempPath, existingMode.Value);
        }

        File.Move(tempPath, fullTargetPath, overwrite: true);
    }
    finally
    {
        if (File.Exists(tempPath))
        {
            File.Delete(tempPath);
        }
    }
}

static string BuildEncryptedFilePath(string inputFilePath)
{
    var directory = Path.GetDirectoryName(inputFilePath) ?? string.Empty;
    var fileName = Path.GetFileName(inputFilePath);
    return Path.Combine(directory, $"encrypted-{fileName}");
}
