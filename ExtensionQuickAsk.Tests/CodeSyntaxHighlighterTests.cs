using System.Diagnostics;
using System.Text.Json;
using ExtensionQuickAsk.Core.Services;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class CodeSyntaxHighlighterTests
{
    [Fact]
    public void CSharp_HighlightsXmlDocTagsInterpolationsRawStringsAttributesAndGuards()
    {
        const string code = """"
            /// <summary>计算平方</summary>
            // TODO: 优化大数溢出
            [HttpGet("api/square")]
            public sealed class MathHelper
            {
                public static string Format(int n)
                {
                    var @class = obj.default;
                    var raw = """hello "world" """;
                    return $"Value={{ {n * n} }}\n";
                }
            }
            """";

        var result = CodeSyntaxHighlighter.Highlight(code, "csharp");
        Assert.Equal("csharp", result.ResolvedLanguageId);
        Assert.Equal("C#", result.LanguageLabel);
        Assert.False(result.IsAutoDetected);

        var tokens = result.Tokens;
        AssertLossless(code, tokens);

        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.DocTag && t.Text.Contains("<summary>", StringComparison.Ordinal));
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.DocTag && t.Text == "TODO:");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Attribute && t.Text.Contains("HttpGet", StringComparison.Ordinal));
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "public");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.TypeName && t.Text == "MathHelper");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.BuiltIn && t.Text == "string");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Function && t.Text == "Format");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Subst && t.Text == "{");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.EscapeSequence && t.Text == "{{");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.EscapeSequence && t.Text.Contains("\\n", StringComparison.Ordinal));

        // Verbatim `@class` and member `obj.default` (METHOD_GUARD) must NOT be misclassified as keywords/literals
        Assert.DoesNotContain(tokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "@class");
        Assert.DoesNotContain(tokens, t => t.Kind == CodeTokenKind.Number && t.Text == "default");
    }

    [Fact]
    public void JavaScriptAndTypeScript_HandleRegExpContextArrowFuncsJsDocJsxAndMethodGuard()
    {
        const string tsCode = """
            /** @param name user name */
            const validate = async (name: string): Promise<boolean> => {
                const ratio = total / count / 2;
                const re = /^[a-z]+$/gi;
                const msg = `Hi ${name.trim()}`;
                obj.delete(name);
                return re.test(msg);
            };
            """;

        var tokens = CodeSyntaxHighlighter.Tokenize(tsCode, "ts");
        AssertLossless(tsCode, tokens);

        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.DocTag && t.Text == "@param");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "const");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Function && t.Text == "validate");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "async");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.TypeName && t.Text == "string");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.TypeName && t.Text == "Promise");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.EscapeSequence && t.Text == "/^[a-z]+$/gi");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Subst && t.Text == "${");

        // Division `total / count / 2` must NOT be parsed as a RegExp literal
        Assert.DoesNotContain(tokens, t => t.Kind == CodeTokenKind.EscapeSequence && t.Text.Contains("count", StringComparison.Ordinal));
        // METHOD_GUARD: `obj.delete` is a method call, NOT the `delete` keyword
        Assert.DoesNotContain(tokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "delete");
    }

    [Fact]
    public void Python_HighlightsFStringsBuiltInsReplPromptDecoratorsAndClasses()
    {
        const string pyCode = """
            >>> from typing import Optional
            @cache
            class Worker(BaseWorker):
                def run(self, items: list[int]) -> Optional[str]:
                    # FIXME: handle empty
                    return f"Count={len(items)}" if items else None
            """;

        var tokens = CodeSyntaxHighlighter.Tokenize(pyCode, "py");
        AssertLossless(pyCode, tokens);

        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Attribute && t.Text == ">>> ");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Attribute && t.Text == "@cache");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "class");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.TypeName && t.Text == "Worker");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.TypeName && t.Text == "BaseWorker");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Function && t.Text == "run");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.BuiltIn && t.Text == "self");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.BuiltIn && t.Text == "len");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.DocTag && t.Text == "FIXME:");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Subst && t.Text == "{");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Number && t.Text == "None");
    }

    [Fact]
    public void Rust_HighlightsNestedBlockCommentsRawStringsLifetimesMacrosAndAttributes()
    {
        const string rsCode = """
            /* outer /* inner */ still comment */
            #[derive(Debug, Clone)]
            pub fn greet<'a>(name: &'a str) -> &'static str {
                let raw = r##"quote "inside" raw"##;
                println!("Hello {}", name);
                raw
            }
            """;

        var tokens = CodeSyntaxHighlighter.Tokenize(rsCode, "rs");
        AssertLossless(rsCode, tokens);

        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Comment && t.Text.Contains("still comment", StringComparison.Ordinal));
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Attribute && t.Text.Contains("derive", StringComparison.Ordinal));
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.Function && t.Text == "greet");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.EscapeSequence && t.Text == "'a");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.EscapeSequence && t.Text == "'static");
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.StringLiteral && t.Text.Contains("quote \"inside\" raw", StringComparison.Ordinal));
        Assert.Contains(tokens, t => t.Kind == CodeTokenKind.BuiltIn && t.Text == "println!");
    }

    [Fact]
    public void SubLanguageDelegation_WorksForHtmlCssJs_DockerfileBash_AndHttpJson()
    {
        // 1. HTML with embedded <style> (CSS) and <script> (JS)
        const string html = """
            <!DOCTYPE html>
            <html>
              <style>.btn { color: #ff00aa; padding: 8px; }</style>
              <script>const ok = true; console.log("ready");</script>
            </html>
            """;
        var htmlTokens = CodeSyntaxHighlighter.Tokenize(html, "html");
        AssertLossless(html, htmlTokens);
        Assert.Contains(htmlTokens, t => t.Kind == CodeTokenKind.TypeName && t.Text == ".btn");
        Assert.Contains(htmlTokens, t => t.Kind == CodeTokenKind.Number && t.Text == "#ff00aa");
        Assert.Contains(htmlTokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "const");
        Assert.Contains(htmlTokens, t => t.Kind == CodeTokenKind.BuiltIn && t.Text == "console");
        Assert.Contains(htmlTokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "script");

        // 2. Dockerfile RUN delegating multi-line shell command to bash
        const string docker = """
            FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
            RUN apt-get update \
                && curl --silent "$API_URL"
            """;
        var dockerTokens = CodeSyntaxHighlighter.Tokenize(docker, "dockerfile");
        AssertLossless(docker, dockerTokens);
        Assert.Contains(dockerTokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "FROM");
        Assert.Contains(dockerTokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "RUN");
        Assert.Contains(dockerTokens, t => t.Kind == CodeTokenKind.BuiltIn && t.Text == "curl");
        Assert.Contains(dockerTokens, t => t.Kind == CodeTokenKind.TypeName && t.Text == "--silent");
        Assert.Contains(dockerTokens, t => t.Kind == CodeTokenKind.Attribute && t.Text == "$API_URL");

        // 3. HTTP request with embedded JSON body
        const string http = "POST /v1/chat HTTP/1.1\nContent-Type: application/json\n\n{\"model\": \"gpt-4.1\", \"stream\": true}";
        var httpTokens = CodeSyntaxHighlighter.Tokenize(http, "http");
        AssertLossless(http, httpTokens);
        Assert.Contains(httpTokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "POST");
        Assert.Contains(httpTokens, t => t.Kind == CodeTokenKind.Attribute && t.Text == "Content-Type");
        Assert.Contains(httpTokens, t => t.Kind == CodeTokenKind.Attribute && t.Text == "\"model\"");
        Assert.Contains(httpTokens, t => t.Kind == CodeTokenKind.Number && t.Text == "true");
    }

    [Fact]
    public void DiffBashPowerShellSqlYamlAndJson_FollowHighlightJsRules()
    {
        // Diff additions & deletions
        const string diff = "diff --git a/a.cs b/a.cs\n@@ -1,2 +1,2 @@\n-old line\n+new line";
        var diffTokens = CodeSyntaxHighlighter.Tokenize(diff, "diff");
        AssertLossless(diff, diffTokens);
        Assert.Contains(diffTokens, t => t.Kind == CodeTokenKind.Comment && t.Text.StartsWith("diff --git", StringComparison.Ordinal));
        Assert.Contains(diffTokens, t => t.Kind == CodeTokenKind.Attribute && t.Text.Contains("@@ -1,2 +1,2 @@", StringComparison.Ordinal));
        Assert.Contains(diffTokens, t => t.Kind == CodeTokenKind.Deletion && t.Text == "-old line");
        Assert.Contains(diffTokens, t => t.Kind == CodeTokenKind.Addition && t.Text == "+new line");

        // Diff card uses bold good/attention semantic colors without TextRun.highlight=true (avoids #FFFF00 host fallback)
        var diffCard = CodeBlockCardBuilder.Build(diff, "diff", 4);
        Assert.DoesNotContain("\"highlight\":true", diffCard.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"color\":\"good\",\"weight\":\"bolder\"", diffCard.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"color\":\"attention\",\"weight\":\"bolder\"", diffCard.TemplateJson, StringComparison.Ordinal);

        // Bash boundary comment rule (`nixpkgs#btop` is NOT a comment), heredoc, and interpolation
        const string bash = "#!/usr/bin/env bash\necho nixpkgs#btop \"hi $USER $(pwd)\"\ncat <<EOF\nline inside heredoc\nEOF\n";
        var bashTokens = CodeSyntaxHighlighter.Tokenize(bash, "bash");
        AssertLossless(bash, bashTokens);
        Assert.Contains(bashTokens, t => t.Kind == CodeTokenKind.Attribute && t.Text.StartsWith("#!/usr/bin/env bash", StringComparison.Ordinal));
        Assert.DoesNotContain(bashTokens, t => t.Kind == CodeTokenKind.Comment && t.Text.Contains("#btop", StringComparison.Ordinal));
        Assert.Contains(bashTokens, t => t.Kind == CodeTokenKind.Attribute && t.Text == "$USER");
        Assert.Contains(bashTokens, t => t.Kind == CodeTokenKind.Subst && t.Text == "$(");
        Assert.Contains(bashTokens, t => t.Kind == CodeTokenKind.StringLiteral && t.Text.Contains("line inside heredoc", StringComparison.Ordinal));

        // PowerShell block comment help tags, cmdlets, operators, literals
        const string ps = "<#\n.SYNOPSIS\nDemo\n#>\nGet-ChildItem -Path . | Where-Object { $_.Length -gt 0 -and $true }";
        var psTokens = CodeSyntaxHighlighter.Tokenize(ps, "pwsh");
        AssertLossless(ps, psTokens);
        Assert.Contains(psTokens, t => t.Kind == CodeTokenKind.DocTag && t.Text == ".SYNOPSIS");
        Assert.Contains(psTokens, t => t.Kind == CodeTokenKind.BuiltIn && t.Text == "Get-ChildItem");
        Assert.Contains(psTokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "-gt");
        Assert.Contains(psTokens, t => t.Kind == CodeTokenKind.TypeName && t.Text == "-Path");
        Assert.Contains(psTokens, t => t.Kind == CodeTokenKind.Number && t.Text == "$true");

        // SQL keywords, built-in aggregates, comments, bind params
        const string sql = "SELECT COUNT(*) FROM Users WHERE id = @userId -- active";
        var sqlTokens = CodeSyntaxHighlighter.Tokenize(sql, "sql");
        AssertLossless(sql, sqlTokens);
        Assert.Contains(sqlTokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "SELECT");
        Assert.Contains(sqlTokens, t => t.Kind == CodeTokenKind.BuiltIn && t.Text == "COUNT");
        Assert.Contains(sqlTokens, t => t.Kind == CodeTokenKind.Attribute && t.Text == "@userId");
        Assert.Contains(sqlTokens, t => t.Kind == CodeTokenKind.Comment && t.Text.Contains("-- active", StringComparison.Ordinal));

        // YAML anchor guard + Jinja template var + key
        const string yaml = "---\ndefaults: &base\n  note: see *not_alias\n  token: \"{{ env.API_KEY }}\"\n  date: 2026-12-12\n";
        var yamlTokens = CodeSyntaxHighlighter.Tokenize(yaml, "yaml");
        AssertLossless(yaml, yamlTokens);
        Assert.Contains(yamlTokens, t => t.Kind == CodeTokenKind.Attribute && t.Text == "defaults");
        Assert.Contains(yamlTokens, t => t.Kind == CodeTokenKind.TypeName && t.Text == "&base");
        Assert.Contains(yamlTokens, t => t.Kind == CodeTokenKind.Subst && t.Text == "{{ env.API_KEY }}");
        Assert.Contains(yamlTokens, t => t.Kind == CodeTokenKind.Number && t.Text == "2026-12-12");

        // JSON keys, escapes, numbers, literals
        const string json = """{"name": "Quick\nAsk", "count": 42, "enabled": true}""";
        var jsonTokens = CodeSyntaxHighlighter.Tokenize(json, "json");
        AssertLossless(json, jsonTokens);
        Assert.Contains(jsonTokens, t => t.Kind == CodeTokenKind.Attribute && t.Text == "\"name\"");
        Assert.Contains(jsonTokens, t => t.Kind == CodeTokenKind.EscapeSequence && t.Text == "\\n");
        Assert.Contains(jsonTokens, t => t.Kind == CodeTokenKind.Number && t.Text == "42");
        Assert.Contains(jsonTokens, t => t.Kind == CodeTokenKind.Number && t.Text == "true");
    }

    [Theory]
    [InlineData("csharp", "public class Foo { public int Bar() => 42; }")]
    [InlineData("javascript", "export const add = (a, b) => a + b;")]
    [InlineData("typescript", "interface User { readonly id: number; name: string; }")]
    [InlineData("python", "def hello(name: str) -> str:\n    return f'hi {name}'")]
    [InlineData("rust", "fn main() { println!(\"hello\"); }")]
    [InlineData("go", "package main\nfunc main() { x := len(\"hi\") }")]
    [InlineData("cpp", "#include <vector>\nint main() { std::vector<int> v{1, 2}; return 0; }")]
    [InlineData("java", "@Override public String toString() { return \"ok\"; }")]
    [InlineData("kotlin", "data class Item(val id: Int)\nfun greet(x: String) = \"Hi $x\"")]
    [InlineData("swift", "func greet(name: String) -> String { return \"Hi \\(name)\" }")]
    [InlineData("dart", "class App extends StatelessWidget { final String title = 'Hi'; }")]
    [InlineData("php", "<?php function greet($name) { return \"Hi $name\"; } ?>")]
    [InlineData("ruby", "def greet(name)\n  puts \"Hi #{name}\"\nend")]
    [InlineData("lua", "-- greet\nlocal function hi(x) return x + 1 end")]
    [InlineData("json", "{\"ok\": true, \"n\": 1}")]
    [InlineData("xml", "<Window Title=\"Demo\"><!-- ok --></Window>")]
    [InlineData("css", ".card:hover { color: #fff; padding: 12px !important; }")]
    [InlineData("sql", "SELECT id FROM items WHERE active = TRUE;")]
    [InlineData("bash", "git commit --amend -m \"fix $VAR\"")]
    [InlineData("powershell", "Get-Process | Select-Object -First 5")]
    [InlineData("yaml", "name: CI\non:\n  push: true")]
    [InlineData("toml", "[package]\nname = \"demo\"\nversion = \"1.0\"")]
    [InlineData("dockerfile", "FROM alpine:3.20\nRUN apk add --no-cache curl")]
    [InlineData("makefile", ".PHONY: build\nbuild:\n\tdotnet build $(ARGS)")]
    [InlineData("diff", "@@ -1 +1 @@\n-old\n+new")]
    [InlineData("markdown", "# Title\n- **bold** [link](https://example.com)")]
    [InlineData("graphql", "query GetUser($id: ID!) { user(id: $id) { name } }")]
    [InlineData("protobuf", "syntax = \"proto3\";\nmessage Ping { int32 id = 1; }")]
    [InlineData("http", "GET /health HTTP/1.1\nAccept: application/json")]
    public void AllRegisteredLanguages_TokenizeLosslesslyAndProduceHighlights(string langId, string sample)
    {
        var result = CodeSyntaxHighlighter.Highlight(sample, langId);
        Assert.Equal(langId, result.ResolvedLanguageId);
        AssertLossless(sample, result.Tokens);
        Assert.Contains(result.Tokens, t => t.Kind != CodeTokenKind.Plain);
    }

    [Fact]
    public void AutoDetection_IdentifiesUntaggedCode_WhileRespectingExplicitPlainAndProse()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var jsonAuto = CodeSyntaxHighlighter.Highlight("{\n  \"provider\": \"openai\",\n  \"stream\": true\n}", language: null);
        Assert.True(jsonAuto.IsAutoDetected);
        Assert.Equal("json", jsonAuto.ResolvedLanguageId);
        var card = CodeBlockCardBuilder.Build("{\n  \"provider\": \"openai\"\n}", null, 3);
        Assert.Contains("(自动)", card.DataJson, StringComparison.Ordinal);

        var diffAuto = CodeSyntaxHighlighter.Highlight("diff --git a/x b/x\n@@ -1,2 +1,2 @@\n-a\n+b", language: "");
        Assert.True(diffAuto.IsAutoDetected);
        Assert.Equal("diff", diffAuto.ResolvedLanguageId);

        var pyAuto = CodeSyntaxHighlighter.Highlight("def compute(items):\n    return [x * 2 for x in items if x is not None]", language: null);
        Assert.True(pyAuto.IsAutoDetected);
        Assert.Equal("python", pyAuto.ResolvedLanguageId);

        var sqlAuto = CodeSyntaxHighlighter.Highlight("SELECT u.id, COUNT(*) FROM users u WHERE u.active = 1 GROUP BY u.id", language: null);
        Assert.True(sqlAuto.IsAutoDetected);
        Assert.Equal("sql", sqlAuto.ResolvedLanguageId);

        // Explicit `text` / `plaintext` must NEVER trigger auto-detection
        var explicitPlain = CodeSyntaxHighlighter.Highlight("SELECT * FROM users;", language: "text");
        Assert.False(explicitPlain.IsAutoDetected);
        Assert.Equal("plaintext", explicitPlain.ResolvedLanguageId);
        Assert.Single(explicitPlain.Tokens);
        Assert.Equal(CodeTokenKind.Plain, explicitPlain.Tokens[0].Kind);

        // Ambiguous plain prose stays Plain
        var plainProse = CodeSyntaxHighlighter.Highlight("Hello world, this is just a short plain note.", language: null);
        Assert.False(plainProse.IsAutoDetected);
        Assert.Equal("plaintext", plainProse.ResolvedLanguageId);
    }

    [Fact]
    public void CodeBlockCardBuilder_IsolatesTemplateExpressionsIntoDataJson_AndBuildsValidCard()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        const string jsCode = "const greet = `Hello ${user.name}!`;\nconsole.log(greet);";
        var payload = CodeBlockCardBuilder.Build(jsCode, "ts", lineCount: 2);

        Assert.Equal("TypeScript", payload.LanguageLabel);
        Assert.Equal(2, payload.LineCount);
        Assert.True(payload.TokenCount > 1);

        // TemplateJson must NEVER contain user code `${user.name}` or `user.name` directly
        Assert.DoesNotContain("${user.name}", payload.TemplateJson, StringComparison.Ordinal);
        Assert.DoesNotContain("user.name", payload.TemplateJson, StringComparison.Ordinal);

        using var templateDoc = JsonDocument.Parse(payload.TemplateJson);
        using var dataDoc = JsonDocument.Parse(payload.DataJson);

        var reconstructedFromData = string.Concat(
            Enumerable.Range(0, payload.TokenCount)
                .Select(i => dataDoc.RootElement.GetProperty($"t{i}").GetString()));
        Assert.Equal(jsCode, reconstructedFromData);

        Assert.Equal("AdaptiveCard", templateDoc.RootElement.GetProperty("type").GetString());
        Assert.Equal("TypeScript · 2 行", dataDoc.RootElement.GetProperty("header").GetString());

        var container = templateDoc.RootElement.GetProperty("body")[0];
        Assert.Equal("emphasis", container.GetProperty("style").GetString());
        Assert.True(container.GetProperty("roundedCorners").GetBoolean());
        Assert.True(container.GetProperty("showBorder").GetBoolean());

        var richText = container.GetProperty("items")[1];
        Assert.Equal("RichTextBlock", richText.GetProperty("type").GetString());
        Assert.Equal(payload.TokenCount, richText.GetProperty("inlines").GetArrayLength());
    }

    [Fact]
    public void StressAndDeepNesting_CompletesQuicklyAndLosslessly()
    {
        // 30 levels of nested JS template interpolations + 24KB repetitive C# file
        var deepNested = string.Concat(Enumerable.Repeat("`${", 30)) + "x" + string.Concat(Enumerable.Repeat("}`", 30));
        var sw = Stopwatch.StartNew();
        var nestedTokens = CodeSyntaxHighlighter.Tokenize(deepNested, "js");
        AssertLossless(deepNested, nestedTokens);

        var largeCSharp = string.Join("\n", Enumerable.Range(0, 400).Select(i => $"public int Compute_{i}(int x) => x + {i}; // item {i}"));
        var largeTokens = CodeSyntaxHighlighter.Tokenize(largeCSharp, "csharp");
        sw.Stop();

        AssertLossless(largeCSharp, largeTokens);
        Assert.True(sw.ElapsedMilliseconds < 1000, $"Highlighting took too long: {sw.ElapsedMilliseconds}ms");
    }

    [Fact]
    public void SplitIntoSegments_SplitsCodeBlocks_SkipsMermaidAndBlockquotes_AndHandlesNestedFences()
    {
        const string markdown = """
            ### 回答

            先看一段 C# 示例：

            ```csharp
            var x = 1;
            ```

            > 思考引用里不该被拆分：
            > ```csharp
            > var ignored = 0;
            > ```

            流程图保留给 Mermaid 管线：

            ```mermaid
            graph TD
              A --> B
            ```

            四反引号嵌套示例：

            ````markdown
            ```js
            console.log("nested");
            ```
            ````

            流式未闭合尾部留在正文：

            ```python
            def incomplete():
            """;

        var segments = MarkdownConversationFormatter.SplitIntoSegments(markdown);
        var codeSegments = segments.Where(s => s.IsCodeBlock).ToList();

        Assert.Equal(2, codeSegments.Count);
        Assert.Equal("csharp", codeSegments[0].Language);
        Assert.Equal("var x = 1;", codeSegments[0].Content);
        Assert.Equal(1, codeSegments[0].LineCount);

        Assert.Equal("markdown", codeSegments[1].Language);
        Assert.Contains("console.log(\"nested\");", codeSegments[1].Content, StringComparison.Ordinal);

        var allProse = string.Join("\n", segments.Where(s => !s.IsCodeBlock).Select(s => s.Content));
        Assert.Contains("```mermaid", allProse, StringComparison.Ordinal);
        Assert.Contains("var ignored = 0;", allProse, StringComparison.Ordinal);
        Assert.Contains("def incomplete():", allProse, StringComparison.Ordinal);
    }

    private static void AssertLossless(string source, IReadOnlyList<CodeHighlightToken> tokens)
    {
        var expected = source
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Replace("\t", "    ", StringComparison.Ordinal);
        var actual = string.Concat(tokens.Select(t => t.Text));
        Assert.Equal(expected, actual);
    }
}
