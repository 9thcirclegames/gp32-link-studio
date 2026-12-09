using System.Text.Json.Serialization;

namespace GP32.Link.Core.Settings;

public sealed class UiSettings
{
    [JsonPropertyName(nameof(Version))]
    public int Version { get; set; } = 1;

    [JsonPropertyName(nameof(PcNameWidth))]
    public double? PcNameWidth { get; set; }

    [JsonPropertyName(nameof(PcTypeWidth))]
    public double? PcTypeWidth { get; set; }

    [JsonPropertyName(nameof(PcSizeWidth))]
    public double? PcSizeWidth { get; set; }

    [JsonPropertyName(nameof(PcDateWidth))]
    public double? PcDateWidth { get; set; }

    [JsonPropertyName(nameof(GpNameWidth))]
    public double? GpNameWidth { get; set; }

    [JsonPropertyName(nameof(GpTypeWidth))]
    public double? GpTypeWidth { get; set; }

    [JsonPropertyName(nameof(GpSizeWidth))]
    public double? GpSizeWidth { get; set; }

    [JsonPropertyName(nameof(LogPanelHeight))]
    public double? LogPanelHeight { get; set; }

    [JsonPropertyName(nameof(PcSortColumn))]
    public string? PcSortColumn { get; set; }

    [JsonPropertyName(nameof(PcSortAscending))]
    public bool? PcSortAscending { get; set; }

    [JsonPropertyName(nameof(GpSortColumn))]
    public string? GpSortColumn { get; set; }

    [JsonPropertyName(nameof(GpSortAscending))]
    public bool? GpSortAscending { get; set; }

    [JsonPropertyName(nameof(WindowX))]
    public int? WindowX { get; set; }

    [JsonPropertyName(nameof(WindowY))]
    public int? WindowY { get; set; }

    [JsonPropertyName(nameof(WindowWidth))]
    public double? WindowWidth { get; set; }

    [JsonPropertyName(nameof(WindowHeight))]
    public double? WindowHeight { get; set; }

    [JsonPropertyName(nameof(WindowMaximized))]
    public bool? WindowMaximized { get; set; }
}
