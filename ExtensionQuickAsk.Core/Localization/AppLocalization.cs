using System.Globalization;

namespace ExtensionQuickAsk.Core.Localization;

/// <summary>
/// Pure-managed, Native AOT / Trimming / PublishSingleFile-safe localization manager.
/// Never touches WinRT <c>ResourceLoader.GetForCurrentView()</c> so out-of-process COM MTA
/// background threads and unit tests are guaranteed crash-free.
/// Supports runtime hot-switching between <see cref="AppLanguagePreference.Auto"/>,
/// <see cref="AppLanguagePreference.ZhCn"/>, and <see cref="AppLanguagePreference.EnUs"/>,
/// plus <see cref="AsyncLocal{T}"/> scoped overrides for thread-safe parallel unit tests.
/// </summary>
public static class AppLocalization
{
    private static readonly CultureInfo ZhCnCulture = CultureInfo.GetCultureInfo("zh-CN");
    private static readonly CultureInfo EnUsCulture = CultureInfo.GetCultureInfo("en-US");
    private static readonly AsyncLocal<AppLanguage?> ScopedLanguage = new();
    private static readonly Lock StateLock = new();

    private static int _preference = (int)AppLanguagePreference.Auto;
    private static int _resolvedProcessLanguage = (int)ResolveSystemLanguage();

    public static event Action<AppLanguage>? LanguageChanged;

    public static AppLanguagePreference Preference => (AppLanguagePreference)Volatile.Read(ref _preference);

    public static AppLanguage CurrentLanguage =>
        ScopedLanguage.Value ?? (AppLanguage)Volatile.Read(ref _resolvedProcessLanguage);

    public static bool IsZh => CurrentLanguage == AppLanguage.ZhCn;

    public static bool IsEn => CurrentLanguage == AppLanguage.EnUs;

    public static string CurrentLanguageTag => AppLanguageMetadata.ToLanguageTag(CurrentLanguage);

    public static CultureInfo CurrentCulture => IsZh ? ZhCnCulture : EnUsCulture;

    public static AppLanguage ResolveLanguage(AppLanguagePreference preference, CultureInfo? systemCulture = null) =>
        preference switch
        {
            AppLanguagePreference.ZhCn => AppLanguage.ZhCn,
            AppLanguagePreference.EnUs => AppLanguage.EnUs,
            _ => ResolveSystemLanguage(systemCulture),
        };

    public static AppLanguage ResolveSystemLanguage(CultureInfo? overrideCulture = null)
    {
        var culture = overrideCulture ?? CultureInfo.CurrentUICulture;
        if (culture is null || string.IsNullOrWhiteSpace(culture.TwoLetterISOLanguageName) ||
            string.Equals(culture.Name, string.Empty, StringComparison.Ordinal))
        {
            culture = CultureInfo.InstalledUICulture;
        }

        if (culture is not null &&
            string.Equals(culture.TwoLetterISOLanguageName, "zh", StringComparison.OrdinalIgnoreCase))
        {
            return AppLanguage.ZhCn;
        }

        return AppLanguage.EnUs;
    }

    public static bool SetPreference(string? rawPreference, bool notifyListeners = true) =>
        SetPreference(AppLanguageMetadata.ParsePreference(rawPreference), notifyListeners);

    public static bool SetPreference(AppLanguagePreference preference, bool notifyListeners = true)
    {
        AppLanguage nextResolved;
        bool effectiveChanged;

        lock (StateLock)
        {
            var prevResolved = (AppLanguage)Volatile.Read(ref _resolvedProcessLanguage);
            nextResolved = ResolveLanguage(preference);
            Volatile.Write(ref _preference, (int)preference);
            Volatile.Write(ref _resolvedProcessLanguage, (int)nextResolved);
            effectiveChanged = prevResolved != nextResolved;
        }

        if (effectiveChanged && notifyListeners)
        {
            RaiseLanguageChanged(nextResolved);
        }

        return effectiveChanged;
    }

    public static IDisposable BeginScope(AppLanguage language)
    {
        var previous = ScopedLanguage.Value;
        ScopedLanguage.Value = language;
        return new LanguageScope(previous);
    }

    public static string T(string zh, string en) => IsZh ? zh : en;

    public static string Plural(int count, string zhUnit, string enSingular, string enPlural) =>
        IsZh
            ? string.Create(CultureInfo.InvariantCulture, $"{count} {zhUnit}")
            : string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? enSingular : enPlural)}");

    public static string PluralCompactZh(int count, string zhUnit, string enSingular, string enPlural) =>
        IsZh
            ? string.Create(CultureInfo.InvariantCulture, $"{count}{zhUnit}")
            : string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? enSingular : enPlural)}");

    public static void NotifyLanguageChanged(AppLanguage nextLanguage) => RaiseLanguageChanged(nextLanguage);

    private static void RaiseLanguageChanged(AppLanguage nextLanguage)
    {
        var handlers = LanguageChanged;
        if (handlers is null)
        {
            return;
        }

        foreach (var del in handlers.GetInvocationList())
        {
            try
            {
                ((Action<AppLanguage>)del)(nextLanguage);
            }
            catch
            {
                // Keep broadcasting to remaining subscribers even if one handler fails
            }
        }
    }

    private sealed class LanguageScope(AppLanguage? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ScopedLanguage.Value = previous;
        }
    }
}
