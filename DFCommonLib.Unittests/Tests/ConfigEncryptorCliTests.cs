using System.Diagnostics;
using System.Text.Json.Nodes;
using DFCommonLib.Utils;

namespace DFCommonLib.Unittests;

public class ConfigEncryptorCliTests
{
    private const string KeyEnv = "DFCOMMONLIB_ENCRYPTIONKEY";
    private const string MixedCaseKeyEnv = "DFCommonLib_EncryptionKey";
    private const string Key = "cli-test-key-do-not-use";
    private const string Secret = "super-secret-password-123";
    private const string ConfigJson = "{\"AppName\":\"TestApp\",\"Db\":{\"Password\":\"" + Secret + "\"}}";

    private string _dir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "dfcommonlib-encryptor-cli-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private static void AssertNoLeak(ProcessResult result)
    {
        foreach (var text in new[] { result.StandardOutput, result.StandardError })
        {
            Assert.That(text, Does.Not.Contain(Key));
            Assert.That(text, Does.Not.Contain(Secret));
        }
    }

    [Test]
    public void EnvKey_InPlaceEncryption_OverwritesFile()
    {
        var path = Path.Combine(_dir, "appsettings.json");
        File.WriteAllText(path, ConfigJson);

        var result = RunConfigEncryptor(new Dictionary<string, string?> { [KeyEnv] = Key }, "--file", path, "--out", path);

        Assert.That(result.ExitCode, Is.EqualTo(0), $"stderr: {result.StandardError}");
        Assert.That(result.StandardOutput.Trim(), Is.EqualTo($"Encrypted configuration values written to '{path}'."));
        AssertNoLeak(result);

        var root = (JsonObject)JsonNode.Parse(File.ReadAllText(path))!;
        Assert.That(root["IsConfigEncrypted"]?.GetValue<bool>(), Is.True);
        Assert.That(root["AppName"]?.GetValue<string>(), Is.EqualTo("TestApp"));
        var encrypted = root["Db"]!["Password"]!.GetValue<string>();
        Assert.That(encrypted, Is.Not.EqualTo(Secret));
        Assert.That(DFCrypt.Decrypt(encrypted, Key), Is.EqualTo(Secret));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void FileMode_WithoutEnvKey_FailsAndLeavesFileUnchanged(string? envValue)
    {
        var path = Path.Combine(_dir, "appsettings.json");
        File.WriteAllText(path, ConfigJson);

        var env = new Dictionary<string, string?> { [KeyEnv] = envValue };
        var result = RunConfigEncryptor(env, "--file", path, "--out", path);

        Assert.That(result.ExitCode, Is.EqualTo(1));
        Assert.That(result.StandardError, Does.Contain(KeyEnv));
        Assert.That(File.ReadAllText(path), Is.EqualTo(ConfigJson));
    }

    [Test]
    public void LegacyForm_KeyFileOut_Works()
    {
        var input = Path.Combine(_dir, "in.json");
        var output = Path.Combine(_dir, "out.json");
        File.WriteAllText(input, ConfigJson);

        var result = RunConfigEncryptor(null, Key, "--file", input, "--out", output);

        Assert.That(result.ExitCode, Is.EqualTo(0), $"stderr: {result.StandardError}");
        Assert.That(File.ReadAllText(input), Is.EqualTo(ConfigJson));
        var root = (JsonObject)JsonNode.Parse(File.ReadAllText(output))!;
        Assert.That(root["IsConfigEncrypted"]?.GetValue<bool>(), Is.True);
        Assert.That(DFCrypt.Decrypt(root["Db"]!["Password"]!.GetValue<string>(), Key), Is.EqualTo(Secret));
    }

    [Test]
    public void LegacyForm_KeyValue_PrintsDecryptableValue()
    {
        var result = RunConfigEncryptor(null, Key, Secret);

        Assert.That(result.ExitCode, Is.EqualTo(0), $"stderr: {result.StandardError}");
        Assert.That(DFCrypt.Decrypt(result.StandardOutput.Trim(), Key), Is.EqualTo(Secret));
    }

    [Test]
    public void AlreadyEncryptedFile_FailsAndLeavesFileUnchanged()
    {
        var path = Path.Combine(_dir, "appsettings.json");
        var content = "{\"IsConfigEncrypted\":true,\"Db\":{\"Password\":\"" + DFCrypt.Encrypt(Secret, Key) + "\"}}";
        File.WriteAllText(path, content);

        var result = RunConfigEncryptor(new Dictionary<string, string?> { [KeyEnv] = Key }, "--file", path, "--out", path);

        Assert.That(result.ExitCode, Is.EqualTo(1));
        Assert.That(File.ReadAllText(path), Is.EqualTo(content));
        AssertNoLeak(result);
    }

    private static ProcessResult RunConfigEncryptor(IDictionary<string, string?>? environment, params string[] arguments)
    {
        var solutionRoot = GetSolutionRoot();
        var projectPath = Path.Combine(solutionRoot, "DFCommonLib.ConfigEncryptor", "DFCommonLib.ConfigEncryptor.csproj");

        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            WorkingDirectory = solutionRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        startInfo.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";

        // Never inherit the key from the CI environment.
        startInfo.Environment.Remove(KeyEnv);
        startInfo.Environment.Remove(MixedCaseKeyEnv);
        if (environment != null)
        {
            foreach (var (name, value) in environment)
            {
                if (value == null)
                {
                    startInfo.Environment.Remove(name);
                }
                else
                {
                    startInfo.Environment[name] = value;
                }
            }
        }

        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("--project");
        startInfo.ArgumentList.Add(projectPath);
        startInfo.ArgumentList.Add("--");

        foreach (var arg in arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo);
        Assert.That(process, Is.Not.Null, "Failed to start dotnet process.");

        var standardOutput = process!.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();

        if (!process.WaitForExit(120000) || !Task.WaitAll(new Task[] { standardOutput, standardError }, 30000))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("ConfigEncryptor process timed out.");
        }

        return new ProcessResult(process.ExitCode, standardOutput.Result, standardError.Result);
    }

    private static string GetSolutionRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DFCommonLib.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        Assert.Fail("Could not locate solution root containing DFCommonLib.sln.");
        return string.Empty;
    }

    private readonly record struct ProcessResult(int ExitCode, string StandardOutput, string StandardError);
}
