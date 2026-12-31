using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using optimizerDuck.Resources.Languages;

namespace optimizerDuck.Services.Configuration;

/// <summary>Language change event data.</summary>
public sealed class LanguageChangedEventArgs(CultureInfo newCulture) : EventArgs
{
    /// <summary>New language that was applied.</summary>
    public CultureInfo NewCulture { get; } = newCulture;
}

/// <summary>App language manager. Singleton that updates UI when language changes.</summary>
public class Loc : INotifyPropertyChanged
{
    private readonly ConcurrentDictionary<
        string,
        ConcurrentDictionary<string, string>
    > _cultureCaches = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Single instance used everywhere (Loc.Instance["Key"]). </summary>
    public static Loc Instance { get; } = new();

    /// <summary>Current UI language.</summary>
    public static CultureInfo CurrentCulture =>
        Translations.Culture ?? CultureInfo.CurrentUICulture;

    public XmlLanguage Language => XmlLanguage.GetLanguage(CurrentCulture.IetfLanguageTag);

    /// <summary>True if current language is right-to-left (Arabic, Hebrew).</summary>
    public bool IsRtl => CurrentCulture.TextInfo.IsRightToLeft;

    /// <summary>Layout direction for current language (LeftToRight or RightToLeft).</summary>
    public FlowDirection Direction => IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    private string? Lookup(string key)
    {
        var culture = CurrentCulture;
        var cache = _cultureCaches.GetOrAdd(culture.Name, static _ => new ConcurrentDictionary<
            string,
            string
        >(StringComparer.Ordinal));
        if (cache.TryGetValue(key, out var cached))
            return cached;

        var text = Translations.ResourceManager.GetString(key, culture);
        if (text != null)
            cache.TryAdd(key, text);
        return text;
    }

    /// <summary>Returns the key itself when the translation is missing.</summary>
    public string this[string key] => Lookup(key) ?? key;

    /// <summary>Returns whether a non-empty neutral resource string exists for <paramref name="key" />.</summary>
    public bool HasKey(string key) =>
        !string.IsNullOrEmpty(
            Translations.ResourceManager.GetString(key, CultureInfo.InvariantCulture)
        );

    /// <summary>Attempts to resolve <paramref name="key" /> in the active UI culture.</summary>
    public bool TryGet(string key, out string value)
    {
        value = Lookup(key) ?? string.Empty;
        return value.Length > 0;
    }

    /// <summary>Always English, even when UI language changes. Use for logs.</summary>
    public static InvariantStrings Invariant { get; } = new();

    /// <summary>English-only text (neutral resources). Not affected by ChangeCulture.</summary>
    public sealed class InvariantStrings
    {
        /// <summary>Get English text for key.</summary>
        public string this[string key] =>
            Translations.ResourceManager.GetString(key, CultureInfo.InvariantCulture) ?? key;

        /// <summary>Get English text with formatting (string.Format).</summary>
        public string this[string key, params object?[] args] => string.Format(this[key], args);
    }

    /// <summary>Get text with formatting, e.g. Loc.Instance["Key", value].</summary>
    public string this[string key, params object?[] args] => string.Format(this[key], args);

    /// <summary>Occurs when language changes. ViewModels refresh cached text here.</summary>
    public event EventHandler<LanguageChangedEventArgs>? LanguageChanged;

    /// <summary>
    ///     Subscribe without keeping object alive. Use for ViewModels that can be closed.
    /// </summary>
    public static void AddWeakLanguageChangedHandler(
        EventHandler<LanguageChangedEventArgs> handler
    ) =>
        WeakEventManager<Loc, LanguageChangedEventArgs>.AddHandler(
            Instance,
            nameof(LanguageChanged),
            handler
        );

    /// <summary>Change UI language and refresh all text and layout.</summary>
    public void ChangeCulture(CultureInfo culture)
    {
        Translations.Culture = culture;
        OnPropertyChanged(nameof(Language));
        OnPropertyChanged(nameof(IsRtl));
        OnPropertyChanged(nameof(Direction));
        OnPropertyChanged("Item[]");
        // Pathless bindings in multi-argument {ext:Loc} also need the all-properties notification.
        OnPropertyChanged(string.Empty);
        LanguageChanged?.Invoke(this, new LanguageChangedEventArgs(culture));
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    protected virtual void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
