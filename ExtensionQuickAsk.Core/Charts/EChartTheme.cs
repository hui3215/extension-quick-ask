namespace ExtensionQuickAsk.Core.Charts;

public sealed record ModelColorTriad(
    ChartColor Base,
    ChartColor Mid,
    ChartColor Top,
    ChartColor Swatch);

public sealed record EChartTheme(
    bool IsDark,
    ChartColor CardBackground,
    ChartColor CardBorder,
    ChartColor SplitLine,
    ChartColor AxisLine,
    ChartColor TrackBackground,
    ChartColor UncheckedBorder,
    ChartColor TextPrimary,
    ChartColor TextSecondary,
    ChartColor TextMuted,
    ChartColor AccentLine,
    IReadOnlyList<ChartColor> HeatmapLevels,
    IReadOnlyList<ModelColorTriad> ModelTriads,
    IReadOnlyList<ChartColor> SeriesPalette)
{
    public static EChartTheme FluentDark { get; } = new(
        IsDark: true,
        CardBackground: ChartColor.FromHex("#242424"),
        CardBorder: ChartColor.FromHex("#343434"),
        SplitLine: ChartColor.FromHex("#383C42"),
        AxisLine: ChartColor.FromHex("#454A52"),
        TrackBackground: ChartColor.FromHex("#2E2E2E"),
        UncheckedBorder: ChartColor.FromHex("#565C66"),
        TextPrimary: ChartColor.FromHex("#F3F3F3"),
        TextSecondary: ChartColor.FromHex("#A3AAB4"),
        TextMuted: ChartColor.FromHex("#7C8490"),
        AccentLine: ChartColor.FromHex("#68A8FF"),
        HeatmapLevels:
        [
            ChartColor.FromHex("#2A2A2A"),
            ChartColor.FromHex("#2F4562"),
            ChartColor.FromHex("#40648F"),
            ChartColor.FromHex("#5889C7"),
            ChartColor.FromHex("#87BAFA"),
        ],
        ModelTriads:
        [
            new(ChartColor.FromHex("#2B7CE9"), ChartColor.FromHex("#4D9BF8"), ChartColor.FromHex("#8BC4FF"), ChartColor.FromHex("#4D9BF8")),
            new(ChartColor.FromHex("#34A863"), ChartColor.FromHex("#46C277"), ChartColor.FromHex("#8DE5AD"), ChartColor.FromHex("#46C277")),
            new(ChartColor.FromHex("#7A57E8"), ChartColor.FromHex("#9275F4"), ChartColor.FromHex("#BDA8FF"), ChartColor.FromHex("#8E6FF2")),
            new(ChartColor.FromHex("#C87D14"), ChartColor.FromHex("#E59B28"), ChartColor.FromHex("#F7CA6E"), ChartColor.FromHex("#E59B28")),
            new(ChartColor.FromHex("#14968C"), ChartColor.FromHex("#2AC0B3"), ChartColor.FromHex("#7EE6DC"), ChartColor.FromHex("#2AC0B3")),
            new(ChartColor.FromHex("#C94B63"), ChartColor.FromHex("#E46980"), ChartColor.FromHex("#F7A5B4"), ChartColor.FromHex("#E46980")),
            new(ChartColor.FromHex("#4F46E5"), ChartColor.FromHex("#7C74F8"), ChartColor.FromHex("#C4BFFD"), ChartColor.FromHex("#7C74F8")),
            new(ChartColor.FromHex("#64748B"), ChartColor.FromHex("#94A3B8"), ChartColor.FromHex("#CBD5E1"), ChartColor.FromHex("#94A3B8")),
        ],
        SeriesPalette:
        [
            ChartColor.FromHex("#4CC2FF"),
            ChartColor.FromHex("#46C277"),
            ChartColor.FromHex("#9275F4"),
            ChartColor.FromHex("#FFB900"),
            ChartColor.FromHex("#2DD4BF"),
            ChartColor.FromHex("#FF8C69"),
            ChartColor.FromHex("#94A3B8"),
        ]);

    public static EChartTheme FluentLight { get; } = new(
        IsDark: false,
        CardBackground: ChartColor.FromHex("#FCFCFC"),
        CardBorder: ChartColor.FromHex("#E5E7EB"),
        SplitLine: ChartColor.FromHex("#E2E6EC"),
        AxisLine: ChartColor.FromHex("#D0D7DE"),
        TrackBackground: ChartColor.FromHex("#EFF2F6"),
        UncheckedBorder: ChartColor.FromHex("#94A3B8"),
        TextPrimary: ChartColor.FromHex("#1B1F24"),
        TextSecondary: ChartColor.FromHex("#57606A"),
        TextMuted: ChartColor.FromHex("#768390"),
        AccentLine: ChartColor.FromHex("#1B64C8"),
        HeatmapLevels:
        [
            ChartColor.FromHex("#EBEDF0"),
            ChartColor.FromHex("#CFE2FB"),
            ChartColor.FromHex("#8CB9F5"),
            ChartColor.FromHex("#4A8FE7"),
            ChartColor.FromHex("#1B64C8"),
        ],
        ModelTriads:
        [
            new(ChartColor.FromHex("#1A65C8"), ChartColor.FromHex("#2F81F7"), ChartColor.FromHex("#79B8FF"), ChartColor.FromHex("#2F81F7")),
            new(ChartColor.FromHex("#1E8E4E"), ChartColor.FromHex("#2DA44E"), ChartColor.FromHex("#7CE09B"), ChartColor.FromHex("#2DA44E")),
            new(ChartColor.FromHex("#6643D6"), ChartColor.FromHex("#8250DF"), ChartColor.FromHex("#B89BFF"), ChartColor.FromHex("#8250DF")),
            new(ChartColor.FromHex("#B26A00"), ChartColor.FromHex("#D9820B"), ChartColor.FromHex("#F4BE5E"), ChartColor.FromHex("#D9820B")),
            new(ChartColor.FromHex("#0F7A72"), ChartColor.FromHex("#17A398"), ChartColor.FromHex("#6CD4CB"), ChartColor.FromHex("#17A398")),
            new(ChartColor.FromHex("#B83550"), ChartColor.FromHex("#D84B67"), ChartColor.FromHex("#F193A6"), ChartColor.FromHex("#D84B67")),
            new(ChartColor.FromHex("#4338CA"), ChartColor.FromHex("#6366F1"), ChartColor.FromHex("#A5B4FC"), ChartColor.FromHex("#6366F1")),
            new(ChartColor.FromHex("#475569"), ChartColor.FromHex("#64748B"), ChartColor.FromHex("#94A3B8"), ChartColor.FromHex("#64748B")),
        ],
        SeriesPalette:
        [
            ChartColor.FromHex("#0078D4"),
            ChartColor.FromHex("#10893E"),
            ChartColor.FromHex("#8250DF"),
            ChartColor.FromHex("#C17A00"),
            ChartColor.FromHex("#008272"),
            ChartColor.FromHex("#D13438"),
            ChartColor.FromHex("#64748B"),
        ]);

    public static EChartTheme Resolve(bool isDark) => isDark ? FluentDark : FluentLight;
}
