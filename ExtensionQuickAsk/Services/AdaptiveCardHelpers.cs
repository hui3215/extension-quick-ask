using System.Text.Json;

namespace ExtensionQuickAsk.Services;

internal static class AdaptiveCardHelpers
{
    public static string EscapeJsonString(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        // JsonEncodedText produces safe JSON string contents without surrounding quotes
        return JsonEncodedText.Encode(value).ToString();
    }
}
