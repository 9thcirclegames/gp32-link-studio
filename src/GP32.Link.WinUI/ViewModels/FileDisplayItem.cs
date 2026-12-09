using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;

namespace GP32.Link.WinUI.ViewModels;

public enum FileSortColumn
{
    Name,
    Type,
    Size,
    Date,
}

public partial class FileDisplayItem : ObservableObject
{
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _type = "";
    [ObservableProperty] private string _sizeText = "";
    [ObservableProperty] private bool _isDirectory;
    [ObservableProperty] private string _fullPath = "";
    [ObservableProperty] private string _dateText = "";
    [ObservableProperty] private ImageSource? _iconSource;
    [ObservableProperty] private long _sizeBytes;
    [ObservableProperty] private bool _isParentEntry;
    [ObservableProperty] private DateTime _date;

    public bool IsFxe => !IsDirectory && Name.EndsWith(".fxe", StringComparison.OrdinalIgnoreCase);

    // AutomationPeers announce ListView rows through this: only the parts that exist
    // (a GP32 entry has no date, and a folder has no size).
    public override string ToString() =>
        string.Join("    ", new[] { Name, SizeText, DateText }.Where(p => !string.IsNullOrWhiteSpace(p)));
}

