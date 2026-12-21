namespace ExtensionQuickAsk.Core.Localization;

public enum AppLanguagePreference
{
    Auto = 0,
    ZhCn = 1,
    EnUs = 2,
}

public enum AppLanguage
{
    ZhCn = 0,
    EnUs = 1,
}

public static class AppLanguageMetadata
{
    public const string AutoValue = "auto";
    public const string ZhCnValue = "zh-CN";
    public const string EnUsValue = "en-US";

    public static AppLanguagePreference ParsePreference(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return AppLanguagePreference.Auto;
        }

        var normalized = raw.Trim().Replace('_', '-').ToLowerInvariant();
        if (normalized is "auto" or "system" or "default")
        {
            return AppLanguagePreference.Auto;
        }

        if (normalized == "zh" || normalized.StartsWith("zh-", StringComparison.Ordinal))
        {
            return AppLanguagePreference.ZhCn;
        }

        if (normalized == "en" || normalized.StartsWith("en-", StringComparison.Ordinal))
        {
            return AppLanguagePreference.EnUs;
        }

        return AppLanguagePreference.Auto;
    }

    public static string ToSettingValue(AppLanguagePreference preference) => preference switch
    {
        AppLanguagePreference.ZhCn => ZhCnValue,
        AppLanguagePreference.EnUs => EnUsValue,
        _ => AutoValue,
    };

    public static string ToLanguageTag(AppLanguage language) => language switch
    {
        AppLanguage.ZhCn => ZhCnValue,
        _ => EnUsValue,
    };
}
