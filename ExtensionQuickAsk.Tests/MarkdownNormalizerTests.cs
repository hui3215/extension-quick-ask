using ExtensionQuickAsk.Core.Rendering;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class MarkdownNormalizerTests
{
    [Fact]
    public void Normalize_UnifiesMathDelimiters_AndConvertsSimpleInlineMathToUnicode()
    {
        const string input = """
            设学习率 \(\alpha = 10^{-3}\)，误差 \(|e_i| \le \epsilon\)，比例 \(\frac{a}{b}\)，且 \(x^2 + y^2 = r^2\)。

            \[
            E = mc^2
            \]
            """;

        var result = MarkdownNormalizer.Normalize(input);
        Assert.Contains("α = 10⁻³", result.NormalizedMarkdown, StringComparison.Ordinal);
        Assert.Contains("|eᵢ| ≤ ε", result.NormalizedMarkdown, StringComparison.Ordinal);
        Assert.Contains("a⁄b", result.NormalizedMarkdown, StringComparison.Ordinal);
        Assert.Contains("x² + y² = r²", result.NormalizedMarkdown, StringComparison.Ordinal);
        Assert.Contains("$$\nE = mc^2\n$$", result.NormalizedMarkdown, StringComparison.Ordinal);
        Assert.True(result.Stats.MathDelimitersConverted >= 5);
        Assert.True(result.Stats.InlineMathConverted >= 4);
    }

    [Fact]
    public void Normalize_DoesNotCorruptCurrencyOrComplexLaTeXOrCodeBlocks()
    {
        const string input = """
            Price ranges from $100 to $200 today.

            ```latex
            \(\alpha + \beta\) <kbd>Ctrl</kbd>
            ```

            Keep inline `\(\alpha\) <br/>` untouched.
            """;

        var result = MarkdownNormalizer.Normalize(input);
        Assert.Contains("$100 to $200", result.NormalizedMarkdown, StringComparison.Ordinal);
        Assert.Contains(@"\(\alpha + \beta\) <kbd>Ctrl</kbd>", result.NormalizedMarkdown, StringComparison.Ordinal);
        Assert.Contains(@"`\(\alpha\) <br/>`", result.NormalizedMarkdown, StringComparison.Ordinal);
    }

    [Fact]
    public void Normalize_DowngradesHtmlTags_DifferentiatingProseAndPipeTables()
    {
        const string input = """
            Press <kbd>Ctrl</kbd> + <kbd>K</kbd>. Water is H<sub>2</sub>O, area is m<sup>2</sup>.<br/>Next line.

            | Col1 | Col2 |
            |---|---|
            | Line1<br/>Line2 | OK |

            <details>
            <summary>Expand Info</summary>
            Hidden details body.
            </details>
            """;

        var result = MarkdownNormalizer.Normalize(input);
        Assert.Contains("`Ctrl` + `K`", result.NormalizedMarkdown, StringComparison.Ordinal);
        Assert.Contains("H₂O", result.NormalizedMarkdown, StringComparison.Ordinal);
        Assert.Contains("m²", result.NormalizedMarkdown, StringComparison.Ordinal);
        Assert.Contains("| Line1 / Line2 | OK |", result.NormalizedMarkdown, StringComparison.Ordinal);
        Assert.Contains("**Expand Info**\n\nHidden details body.", result.NormalizedMarkdown, StringComparison.Ordinal);
        Assert.True(result.Stats.HtmlTagsDowngraded >= 6);
    }

    [Fact]
    public void Normalize_JoinsCjkSoftLineBreaksWithoutSpace_AndLatinWithSpace()
    {
        const string input = """
            第一行中文内容
            紧接第二行中文
            followed by English
            continuation line.

            Paragraph two stays separate.
            """;

        var result = MarkdownNormalizer.Normalize(input);
        Assert.Contains("第一行中文内容紧接第二行中文 followed by English continuation line.", result.NormalizedMarkdown, StringComparison.Ordinal);
        Assert.Contains("\n\nParagraph two stays separate.", result.NormalizedMarkdown, StringComparison.Ordinal);
        Assert.Equal(3, result.Stats.SoftBreaksJoined);
    }

    [Fact]
    public void Normalize_NormalizesMixedNestedListIndentation()
    {
        const string input = """
            - Root
               - Level 1 (3 spaces)
                     - Level 2 (9 spaces)
               - Back to level 1
            """;

        var result = MarkdownNormalizer.Normalize(input);
        var lines = result.NormalizedMarkdown.Split('\n');
        Assert.Equal("- Root", lines[0]);
        Assert.Equal("  - Level 1 (3 spaces)", lines[1]);
        Assert.Equal("    - Level 2 (9 spaces)", lines[2]);
        Assert.Equal("  - Back to level 1", lines[3]);
        Assert.True(result.Stats.ListLinesNormalized >= 3);
    }
}
