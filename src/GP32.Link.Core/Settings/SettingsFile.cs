using System.Text.Json;

namespace GP32.Link.Core.Settings;

public static class SettingsFile
{
    private const int MaximumFileSize = 64 * 1024;
    private const int MaximumWindowCoordinate = 100_000;

    public static UiSettings Load(string path)
    {
        var defaults = new UiSettings();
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
                return defaults;

            using var document = JsonDocument.Parse(bytes.AsMemory(0, length));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return defaults;

            return new UiSettings
            {
                Version = ReadVersion(root, defaults.Version),
                PcNameWidth = ReadWidth(root, nameof(UiSettings.PcNameWidth), ColumnLimits.MinNameWidth, ColumnLimits.MaxNameWidth),
                PcTypeWidth = ReadWidth(root, nameof(UiSettings.PcTypeWidth), ColumnLimits.MinTypeWidth, ColumnLimits.MaxTypeWidth),
                PcSizeWidth = ReadWidth(root, nameof(UiSettings.PcSizeWidth), ColumnLimits.MinSizeWidth, ColumnLimits.MaxSizeWidth),
                PcDateWidth = ReadWidth(root, nameof(UiSettings.PcDateWidth), ColumnLimits.MinDateWidth, ColumnLimits.MaxDateWidth),
                GpNameWidth = ReadWidth(root, nameof(UiSettings.GpNameWidth), ColumnLimits.MinNameWidth, ColumnLimits.MaxNameWidth),
                GpTypeWidth = ReadWidth(root, nameof(UiSettings.GpTypeWidth), ColumnLimits.MinTypeWidth, ColumnLimits.MaxTypeWidth),
                GpSizeWidth = ReadWidth(root, nameof(UiSettings.GpSizeWidth), ColumnLimits.MinSizeWidth, ColumnLimits.MaxSizeWidth),
                LogPanelHeight = ReadWidth(root, nameof(UiSettings.LogPanelHeight), ColumnLimits.MinLogPanelHeight, ColumnLimits.MaxLogPanelHeight),
                PcSortColumn = ReadSortColumn(root, nameof(UiSettings.PcSortColumn)),
                PcSortAscending = ReadBoolean(root, nameof(UiSettings.PcSortAscending)),
                GpSortColumn = ReadSortColumn(root, nameof(UiSettings.GpSortColumn)),
                GpSortAscending = ReadBoolean(root, nameof(UiSettings.GpSortAscending)),
                WindowX = ReadWindowCoordinate(root, nameof(UiSettings.WindowX)),
                WindowY = ReadWindowCoordinate(root, nameof(UiSettings.WindowY)),
                WindowWidth = ReadWidth(root, nameof(UiSettings.WindowWidth), WindowLimits.MinWidthDip, WindowLimits.MaxDip),
                WindowHeight = ReadWidth(root, nameof(UiSettings.WindowHeight), WindowLimits.MinHeightDip, WindowLimits.MaxDip),
                WindowMaximized = ReadBoolean(root, nameof(UiSettings.WindowMaximized))
            };
        }
        catch
        {
            return defaults;
        }
    }

    public static bool Save(string path, UiSettings settings)
    {
        string? temporaryPath = null;
        try
        {
            ArgumentNullException.ThrowIfNull(settings);
            var destinationPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(destinationPath)!;
            Directory.CreateDirectory(directory);
            temporaryPath = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");

            var toSave = new UiSettings
            {
                Version = 1,
                PcNameWidth = settings.PcNameWidth,
                PcTypeWidth = settings.PcTypeWidth,
                PcSizeWidth = settings.PcSizeWidth,
                PcDateWidth = settings.PcDateWidth,
                GpNameWidth = settings.GpNameWidth,
                GpTypeWidth = settings.GpTypeWidth,
                GpSizeWidth = settings.GpSizeWidth,
                LogPanelHeight = settings.LogPanelHeight,
                PcSortColumn = settings.PcSortColumn,
                PcSortAscending = settings.PcSortAscending,
                GpSortColumn = settings.GpSortColumn,
                GpSortAscending = settings.GpSortAscending,
                WindowX = settings.WindowX,
                WindowY = settings.WindowY,
                WindowWidth = settings.WindowWidth,
                WindowHeight = settings.WindowHeight,
                WindowMaximized = settings.WindowMaximized
            };
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(toSave));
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

    private static int ReadVersion(JsonElement root, int fallback) =>
        root.TryGetProperty(nameof(UiSettings.Version), out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out var version)
            ? version
            : fallback;

    private static int? ReadWindowCoordinate(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt32(out var coordinate)
            || coordinate is < -MaximumWindowCoordinate or > MaximumWindowCoordinate)
            return null;

        return coordinate;
    }

    private static double? ReadWidth(JsonElement root, string name, double minimum, double maximum)
    {
        if (!root.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.Number
            || !value.TryGetDouble(out var width)
            || !double.IsFinite(width)
            || width <= 0)
            return null;

        return Math.Clamp(width, minimum, maximum);
    }

    private static bool? ReadBoolean(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value)
            || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return null;

        return value.GetBoolean();
    }

    private static string? ReadSortColumn(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            return null;

        return value.GetString()?.ToUpperInvariant() switch
        {
            "NAME" => "Name",
            "TYPE" => "Type",
            "SIZE" => "Size",
            "DATE" => "Date",
            _ => null
        };
    }
}
