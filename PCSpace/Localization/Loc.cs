using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Data;
using System.Windows.Markup;

namespace PCSpace.Localization;

/// <summary>Ukrainian / English strings with live switching (XAML: {l:T Key}).</summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("uk-UA");
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? LanguageChanged;

    public string Lang { get; private set; } = "en";
    public bool IsUk => Lang == "uk";
    public static CultureInfo Culture => Instance.IsUk ? Uk : En;

    public string this[string key] => T(key);

    public static string T(string key)
    {
        var d = Instance.IsUk ? Strings.UkDict : Strings.EnDict;
        if (d.TryGetValue(key, out var v)) return v;
        return Strings.EnDict.TryGetValue(key, out var e) ? e : key;
    }

    /// <summary>Formats a string. {0|one|many} (en) or {0|one|few|many} (uk) picks the noun form for argument 0.</summary>
    public static string F(string key, params object[] args) =>
        string.Format(Culture, PluralRx.Replace(T(key), m => Plural(args[int.Parse(m.Groups[1].Value)], m.Groups[2].Value.Split('|'))), args);

    private static readonly Regex PluralRx = new(@"\{(\d+)\|([^}]*)\}", RegexOptions.Compiled);

    private static string Plural(object arg, string[] forms)
    {
        // Counts arrive already formatted ("6 210"): only the digits matter
        string digits = string.Concat((Convert.ToString(arg, CultureInfo.InvariantCulture) ?? "").Where(char.IsDigit));
        long.TryParse(digits, out long n);
        if (forms.Length < 3) return n == 1 ? forms[0] : forms[^1];
        long d = n % 10, h = n % 100;
        return d == 1 && h != 11 ? forms[0] : d is >= 2 and <= 4 && (h < 12 || h > 14) ? forms[1] : forms[2];
    }

    public void SetLanguage(string lang)
    {
        Lang = lang == "uk" ? "uk" : "en";
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Lang)));
        LanguageChanged?.Invoke();
    }
}

[MarkupExtensionReturnType(typeof(object))]
public sealed class TExtension : MarkupExtension
{
    public TExtension() { }
    public TExtension(string key) { Key = key; }

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay };
        return binding.ProvideValue(serviceProvider);
    }
}
