using System.Text.Json;
using System.Text.Json.Serialization;

namespace GP32.Link.Core.Settings;

public static class LanguageSetting
{
    private const int MaximumFileSize = 64 * 1024;

    public static string? Load(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var bytes = new byte[MaximumFileSize + 1];
            var length = 0;
            while (length < bytes.Length)
            {
                var read = stream.Read(bytes, length, bytes.Length - length);
                if (read == 0)
                    break;
                length += read;
            }

            if (length > MaximumFileSize)
                return null;

            using var document = JsonDocument.Parse(bytes.AsMemory(0, length));
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("language", out var value)
                || value.ValueKind != JsonValueKind.String)
                return null;

            var language = value.GetString();
            return IsValid(language) ? language : null;
        }
        catch
        {
            return null;
        }
    }

    public static bool Save(string path, string? value)
    {
        string? temporaryPath = null;
        try
        {
            if (!IsValid(value))
                return false;

            var destinationPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(destinationPath)!;
            Directory.CreateDirectory(directory);
            temporaryPath = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(new LanguageDocument { Language = value! }));
            File.Move(temporaryPath, destinationPath, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (temporaryPath is not null)
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch
                {
                }
            }
        }
    }

    public static string Resolve(string? preference, string systemUiLanguage)
    {
        if (preference is "it" or "en")
            return preference;

        return IsItalianSystemLanguage(systemUiLanguage) ? "it" : "en";
    }

    private static bool IsValid(string? value) => value is "system" or "it" or "en";

    private static bool IsItalianSystemLanguage(string? language) =>
        string.Equals(language, "it", StringComparison.OrdinalIgnoreCase)
        || (language?.StartsWith("it-", StringComparison.OrdinalIgnoreCase) ?? false);

    private sealed class LanguageDocument
    {
        [JsonPropertyName("language")]
        public string Language { get; set; } = "system";
    }
}
