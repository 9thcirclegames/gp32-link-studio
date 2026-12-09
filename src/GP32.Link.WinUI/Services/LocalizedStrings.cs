using System.ComponentModel;
using System.Globalization;
using GP32.Link.Core;
using GP32.Link.Core.Localization;
using GP32.Link.Core.Settings;

namespace GP32.Link.WinUI.Services;

/// <summary>Localized text service for code and XAML bindings.</summary>
public sealed class LocalizedStrings : INotifyPropertyChanged
{
    public static LocalizedStrings Instance { get; } = new();

    private IReadOnlyDictionary<string, string> _map;
    private string _language;

    public event PropertyChangedEventHandler? PropertyChanged;

    private LocalizedStrings()
    {
        _language = LoadLanguage();
        _map = BuildMap(_language);
    }

    public string Language
    {
        get => _language;
        set
        {
            if (_language == value)
                return;

            _language = value;
            _ = LanguageSetting.Save(AppPaths.Default.LanguageFile, value);
            _map = BuildMap(value);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Culture)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        }
    }

    public CultureInfo Culture => UiFormat.LanguageCulture(
        LanguageSetting.Resolve(_language, CultureInfo.CurrentUICulture.Name));

    public string this[string key] => _map.GetValueOrDefault(key, key);

    public static string Fmt(string key, params object?[] args) =>
        Format(Instance[key], args, Instance.Culture);

    private static string Format(string text, object?[] args, CultureInfo culture)
    {
        var formattedArgs = args.Select(argument => argument switch
        {
            UiMessage message => Format(Instance[message.Key], message.Args, culture),
            string value => UiMessageSanitizer.SanitizeText(value),
            _ => argument,
        }).ToArray();
        return string.Format(culture, text, formattedArgs);
    }

    private static string LoadLanguage() =>
        LanguageSetting.Load(AppPaths.Default.LanguageFile) ?? "system";

    private static IReadOnlyDictionary<string, string> BuildMap(string preference) =>
        LanguageSetting.Resolve(preference, CultureInfo.CurrentUICulture.Name) == "it"
            ? UiText.Italian
            : UiText.English;
}
