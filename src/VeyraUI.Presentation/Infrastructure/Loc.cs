using System.ComponentModel;
using System.Globalization;

namespace VeyraUI.Presentation;

/// <summary>
/// UI text in Turkish and English. XAML binds to the indexer (<c>{Binding [Key], Source={x:Static p:Loc.Instance}}</c>);
/// changing the language re-evaluates every binding at once. Missing keys show the key itself (and a test fails).
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();
    public event PropertyChangedEventHandler? PropertyChanged;

    private string _language = "en";
    public string Language => _language;

    /// <summary>"tr", "en" or "auto" (follows the Windows display language).</summary>
    public void SetLanguage(string setting)
    {
        var l = setting is "tr" or "en" ? setting : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en";
        if (l == _language) return;
        _language = l;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
    }

    public string this[string key] => Lookup(key, _language);
    public bool Has(string key) => Strings.En.ContainsKey(key);

    public string Format(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, this[key], args);

    private static string Lookup(string key, string lang)
    {
        var table = lang == "tr" ? Strings.Tr : Strings.En;
        return table.TryGetValue(key, out var v) ? v : Strings.En.TryGetValue(key, out var e) ? e : key;
    }

    public static string Text(string key) => Instance[key];
    public static string Fmt(string key, params object[] args) => Instance.Format(key, args);
}
