using System.Text.Json;
using System.Text.Json.Nodes;
using DFCommonLib.Utils;

namespace DFCommonLib.ConfigEncryptor;

public static class ConfigFileEncryptor
{
    private const string EncryptedMarkerKey = "IsConfigEncrypted";

    public static string EncryptJson(string json, string encryptionKey)
    {
        if (string.IsNullOrWhiteSpace(encryptionKey))
        {
            throw new ArgumentException("Encryption key is required.", nameof(encryptionKey));
        }

        var root = JsonNode.Parse(json) as JsonObject
            ?? throw new ArgumentException("Config file must contain a JSON object at the root.");

        var markerKeys = root
            .Where(property => property.Key.Equals(EncryptedMarkerKey, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (markerKeys.Any(property => property.Value is JsonValue flag &&
            flag.TryGetValue<bool>(out var encrypted) && encrypted))
        {
            throw new InvalidOperationException("Config is already encrypted (IsConfigEncrypted=true).");
        }

        foreach (var marker in markerKeys)
        {
            root.Remove(marker.Key);
        }

        EncryptJsonObject(root, encryptionKey);
        root[EncryptedMarkerKey] = true;

        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static void EncryptJsonObject(JsonObject jsonObject, string encryptionKey)
    {
        foreach (var property in jsonObject.ToList())
        {
            if (property.Value is null)
            {
                continue;
            }

            if (property.Value is JsonObject childObject)
            {
                EncryptJsonObject(childObject, encryptionKey);
                continue;
            }

            if (property.Value is JsonArray childArray)
            {
                EncryptJsonArray(childArray, encryptionKey);
                continue;
            }

            if (property.Value is JsonValue jsonValue &&
                !property.Key.Equals("AppName", StringComparison.OrdinalIgnoreCase) &&
                !property.Key.Equals("AppVersion", StringComparison.OrdinalIgnoreCase) &&
                !property.Key.Equals("EncryptionKey", StringComparison.OrdinalIgnoreCase) &&
                jsonValue.TryGetValue<string>(out var stringValue) &&
                !string.IsNullOrWhiteSpace(stringValue))
            {
                jsonObject[property.Key] = DFCrypt.Encrypt(stringValue, encryptionKey);
            }
        }
    }

    private static void EncryptJsonArray(JsonArray jsonArray, string encryptionKey)
    {
        for (var index = 0; index < jsonArray.Count; index++)
        {
            var item = jsonArray[index];
            if (item is null)
            {
                continue;
            }

            if (item is JsonObject childObject)
            {
                EncryptJsonObject(childObject, encryptionKey);
                continue;
            }

            if (item is JsonArray childArray)
            {
                EncryptJsonArray(childArray, encryptionKey);
                continue;
            }

            if (item is JsonValue jsonValue &&
                jsonValue.TryGetValue<string>(out var stringValue) &&
                !string.IsNullOrWhiteSpace(stringValue))
            {
                jsonArray[index] = DFCrypt.Encrypt(stringValue, encryptionKey);
            }
        }
    }
}
