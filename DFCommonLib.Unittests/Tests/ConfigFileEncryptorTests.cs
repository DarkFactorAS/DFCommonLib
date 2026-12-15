using System.Text.Json;
using System.Text.Json.Nodes;
using DFCommonLib.ConfigEncryptor;
using DFCommonLib.Utils;

namespace DFCommonLib.Unittests;

public class ConfigFileEncryptorTests
{
    private const string EncryptionKey = "test-key-for-unit-tests-do-not-use";

    private static JsonObject Encrypt(string json) =>
        (JsonObject)JsonNode.Parse(ConfigFileEncryptor.EncryptJson(json, EncryptionKey))!;

    [Test]
    public void EncryptsNestedAndArrayStringsAndRoundTrips()
    {
        var root = Encrypt("""
        {"Db":{"Server":"srv","Deep":{"Pw":"secret"}},
         "Names":["a","b"],
         "Items":[{"Url":"http://x"}],
         "Blank":" "}
        """);

        Assert.That(DFCrypt.Decrypt(root["Db"]!["Server"]!.GetValue<string>(), EncryptionKey), Is.EqualTo("srv"));
        Assert.That(DFCrypt.Decrypt(root["Db"]!["Deep"]!["Pw"]!.GetValue<string>(), EncryptionKey), Is.EqualTo("secret"));
        Assert.That(DFCrypt.Decrypt(root["Names"]![0]!.GetValue<string>(), EncryptionKey), Is.EqualTo("a"));
        Assert.That(DFCrypt.Decrypt(root["Names"]![1]!.GetValue<string>(), EncryptionKey), Is.EqualTo("b"));
        Assert.That(DFCrypt.Decrypt(root["Items"]![0]!["Url"]!.GetValue<string>(), EncryptionKey), Is.EqualTo("http://x"));
        Assert.That(root["Blank"]!.GetValue<string>(), Is.EqualTo(" "));
    }

    [Test]
    public void LeavesReservedKeysUnchanged()
    {
        var root = Encrypt("""{"AppName":"A","appversion":"1.0","EncryptionKey":"k"}""");
        Assert.That(root["AppName"]!.GetValue<string>(), Is.EqualTo("A"));
        Assert.That(root["appversion"]!.GetValue<string>(), Is.EqualTo("1.0"));
        Assert.That(root["EncryptionKey"]!.GetValue<string>(), Is.EqualTo("k"));
    }

    [Test]
    public void LeavesNumbersBooleansAndNullsUnchanged()
    {
        var root = Encrypt("""{"N":42,"F":1.5,"T":true,"B":false,"Z":null}""");
        Assert.That(root["N"]!.GetValue<int>(), Is.EqualTo(42));
        Assert.That(root["F"]!.GetValue<double>(), Is.EqualTo(1.5));
        Assert.That(root["T"]!.GetValue<bool>(), Is.True);
        Assert.That(root["B"]!.GetValue<bool>(), Is.False);
        Assert.That(root["Z"], Is.Null);
    }

    [Test]
    public void SetsIsConfigEncrypted()
    {
        var root = Encrypt("""{"A":"b"}""");
        Assert.That(root["IsConfigEncrypted"]!.GetValue<bool>(), Is.True);
    }

    [TestCase("")]
    [TestCase("   ")]
    public void EmptyKeyThrows(string key)
    {
        Assert.Throws<ArgumentException>(() => ConfigFileEncryptor.EncryptJson("{}", key));
    }

    [Test]
    public void InvalidJsonThrows()
    {
        Assert.Catch<JsonException>(() => ConfigFileEncryptor.EncryptJson("{not json", EncryptionKey));
    }

    [Test]
    public void ArrayRootThrows()
    {
        Assert.Throws<ArgumentException>(() => ConfigFileEncryptor.EncryptJson("[\"a\"]", EncryptionKey));
    }

    [Test]
    public void AlreadyEncryptedThrows()
    {
        Assert.Throws<InvalidOperationException>(() =>
            ConfigFileEncryptor.EncryptJson("""{"IsConfigEncrypted":true,"A":"b"}""", EncryptionKey));
    }
}
