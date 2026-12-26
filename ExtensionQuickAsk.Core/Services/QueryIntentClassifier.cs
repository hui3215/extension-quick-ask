using System.Text.RegularExpressions;

namespace ExtensionQuickAsk.Core.Services;

public enum QueryIntentLevel
{
    /// <summary>
    /// Strong non-AI intent (app launcher prefix, file path, URL, shell command, pure math/literal).
    /// Maps to CmdPal <c>RankTier.FallbackFloor</c> (Tier 1) or hidden.
    /// </summary>
    Low = 0,

    /// <summary>
    /// Ambiguous multi-word lookup or concept query that may target apps, WinGet, web search, or AI.
    /// Maps to CmdPal <c>RankTier.AcronymWordBoundary</c> (Tier 3).
    /// </summary>
    Medium = 1,

    /// <summary>
    /// Natural-language question, assistant request, comparison, or diagnostic query.
    /// Maps to CmdPal <c>RankTier.Prefix</c> (Tier 4) — outranks WinGet, Run, and WebSearch.
    /// </summary>
    High = 2,

    /// <summary>
    /// Explicit QuickAsk directive (<c>/web</c>, <c>/tr</c>, <c>/mem</c>, <c>/todo</c>, <c>@provider</c>, <c>?</c>, <c>ai </c>).
    /// Maps to CmdPal <c>RankTier.Prefix</c> (Tier 4).
    /// </summary>
    Explicit = 3,
}

public enum QueryIntentReason
{
    Empty = 0,
    ExplicitAction = 1,
    ExplicitDirective = 2,
    PartialExplicitDirective = 3,
    BarePassThroughToken = 4,
    ShortPrefix = 5,
    UrlOrProtocol = 6,
    FilePath = 7,
    MathOrLiteral = 8,
    CliCommand = 9,
    SingleAppOrKeyword = 10,
    SystemCommand = 11,
    TrailingQuestionMark = 12,
    ChineseAiCue = 13,
    EnglishAiCue = 14,
    ComparisonQuery = 15,
    ErrorOrDiagnostic = 16,
    NaturalLanguageSentence = 17,
    AmbiguousLookup = 18,
}

public readonly record struct QueryIntentResult(
    QueryIntentLevel Level,
    QueryIntentReason Reason);

/// <summary>
/// Zero-latency, allocation-light, bilingual (Chinese + English) intent classifier for
/// Command Palette hot-path queries. Decides whether the user intends to ask AI or invoke
/// another CmdPal capability (app launch, file path, URL, CLI command, calculator, system settings).
/// </summary>
public static class QueryIntentClassifier
{
    private static readonly Regex CompilerOrHttpErrorRegex = new(
        @"(?i)\b(?:CS\d{4}|TS\d{4}|MSB\d{4}|ORA-\d{5}|ERR_[A-Z0-9_]+|HTTP\s*[45]\d{2}|[A-Za-z]+Exception|SyntaxError|TypeError|ReferenceError|RangeError|ValueError|KeyError|RuntimeError)\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex Ipv4TokenRegex = new(
        @"^(?:\d{1,3}\.){3}\d{1,3}(?::\d{1,5})?(?:/\S*)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex HexColorRegex = new(
        @"^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex GuidRegex = new(
        @"^\{?[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}\}?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly string[] UrlSchemes =
    [
        "http://",
        "https://",
        "ftp://",
        "ftps://",
        "file://",
        "mailto:",
        "ms-settings:",
        "ms-windows-store:",
        "shell:",
        "vscode://",
        "vscode-insiders://",
        "steam://",
        "obsidian://",
        "edge://",
        "chrome://",
        "about:",
    ];

    private static readonly HashSet<string> CommonWebTlds = new(StringComparer.OrdinalIgnoreCase)
    {
        "com", "cn", "org", "net", "io", "dev", "app", "ai", "gov", "edu",
        "co", "me", "tv", "gg", "xyz", "top", "info", "biz", "uk", "jp",
        "de", "fr", "ru", "hk", "tw", "kr", "sg", "au", "ca", "in",
    };

    private static readonly HashSet<string> CommonFileExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".bat", ".cmd", ".ps1", ".sh", ".dll", ".sys", ".msc", ".cpl", ".lnk",
        ".txt", ".md", ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".csv",
        ".json", ".yaml", ".yml", ".xml", ".ini", ".cfg", ".conf", ".toml", ".env", ".log",
        ".zip", ".7z", ".rar", ".tar", ".gz", ".iso",
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg", ".ico", ".bmp",
        ".mp4", ".mkv", ".mov", ".mp3", ".wav", ".flac",
        ".sln", ".csproj", ".fsproj", ".vbproj", ".vcxproj", ".cs", ".py", ".ts", ".tsx", ".js", ".jsx",
        ".go", ".rs", ".java", ".kt", ".cpp", ".cc", ".c", ".h", ".hpp", ".sql", ".db", ".sqlite", ".html", ".css",
    };

    private static readonly HashSet<string> MathWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "sin", "cos", "tan", "asin", "acos", "atan", "sinh", "cosh", "tanh",
        "sqrt", "cbrt", "log", "log10", "log2", "ln", "exp", "abs", "floor", "ceil", "round",
        "pow", "mod", "pi", "e", "hex", "bin", "oct", "deg", "rad",
    };

    private static readonly HashSet<string> KnownCliCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd", "powershell", "pwsh", "wt", "winget", "choco", "scoop",
        "ipconfig", "ping", "tracert", "pathping", "nslookup", "netstat", "arp", "route", "netsh", "net",
        "taskkill", "tasklist", "sc", "sfc", "dism", "chkdsk", "diskpart", "reg", "regedit", "gpedit",
        "mstsc", "control", "explorer", "shutdown", "restart", "logoff", "lock", "whoami", "hostname", "ver",
        "wsl", "ssh", "scp", "sftp", "rsync", "curl", "wget", "telnet",
        "git", "gh", "docker", "docker-compose", "podman", "kubectl", "helm", "terraform",
        "npm", "npx", "pnpm", "yarn", "bun", "deno", "node",
        "python", "python3", "py", "pip", "pip3", "uv", "poetry", "conda",
        "dotnet", "msbuild", "nuget", "cargo", "rustc", "go", "java", "javac", "mvn", "gradle",
        "adb", "fastboot", "code", "cursor", "devenv",
        "redis-cli", "mysql", "psql", "sqlite3", "mongosh", "ffmpeg", "ffprobe",
        "robocopy", "xcopy", "dir", "ls", "cd", "mkdir", "rmdir", "rm", "del", "cp", "mv",
        "cat", "grep", "findstr", "sed", "awk", "chmod", "chown", "kill", "ps", "top", "htop", "cls", "clear",
    };

    private static readonly Dictionary<string, HashSet<string>> KnownCliSubcommands = new(StringComparer.OrdinalIgnoreCase)
    {
        ["git"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "status", "add", "commit", "push", "pull", "fetch", "checkout", "switch", "branch",
            "log", "diff", "stash", "reset", "merge", "clone", "init", "remote", "tag", "clean", "cherry-pick",
        },
        ["docker"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "ps", "run", "exec", "logs", "build", "pull", "push", "images", "stop", "start",
            "restart", "rm", "rmi", "inspect", "stats", "volume", "network", "system", "login",
        },
        ["winget"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "install", "uninstall", "upgrade", "search", "list", "show", "source", "export", "import",
        },
        ["npm"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "install", "i", "uninstall", "run", "start", "test", "build", "init", "update", "ci", "publish", "audit",
        },
        ["pnpm"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "install", "i", "add", "remove", "run", "dev", "build", "test", "update", "dlx",
        },
        ["yarn"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "install", "add", "remove", "run", "dev", "build", "test", "upgrade",
        },
        ["dotnet"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "build", "test", "run", "restore", "publish", "clean", "new", "add", "remove", "pack", "tool", "ef", "watch",
        },
        ["kubectl"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "get", "describe", "logs", "apply", "delete", "exec", "edit", "port-forward", "scale", "rollout", "config",
        },
        ["pip"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "install", "uninstall", "list", "freeze", "show", "search",
        },
        ["pip3"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "install", "uninstall", "list", "freeze", "show", "search",
        },
        ["cargo"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "build", "run", "test", "check", "clean", "clippy", "fmt", "add", "update", "new", "init",
        },
        ["go"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "build", "run", "test", "mod", "get", "install", "vet", "fmt", "env",
        },
        ["adb"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "devices", "shell", "install", "uninstall", "push", "pull", "logcat", "connect", "disconnect", "reboot",
        },
        ["gh"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "pr", "issue", "repo", "run", "workflow", "auth", "api", "release", "gist", "search",
        },
        ["wsl"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "list", "shutdown", "terminate", "install", "update", "status", "set-default",
        },
    };

    private static readonly HashSet<string> AlwaysSingleArgCliCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "ping", "tracert", "pathping", "nslookup", "ssh", "scp", "curl", "wget", "telnet",
        "mstsc", "taskkill", "shutdown", "ipconfig", "netstat", "netsh", "reg", "sc",
        "cd", "mkdir", "rmdir", "rm", "del", "cat", "chmod", "chown", "kill", "code", "cursor", "explorer",
    };

    private static readonly HashSet<string> KnownChineseSystemTools = new(StringComparer.Ordinal)
    {
        "任务管理器", "资源管理器", "设备管理器", "命令提示符", "注册表编辑器",
        "环境变量", "系统设置", "电源选项", "控制面板", "远程桌面", "磁盘管理",
        "服务管理", "事件查看器", "组策略编辑器", "屏幕截图", "应用和功能",
        "网易云音乐", "微信读书", "企业微信", "腾讯会议", "飞书文档", "百度网盘",
    };

    private static readonly HashSet<string> KnownEnglishSystemPhrases = new(StringComparer.OrdinalIgnoreCase)
    {
        "display settings", "sound settings", "bluetooth settings", "network settings", "wifi settings",
        "privacy settings", "power settings", "storage settings", "windows update", "windows security",
        "device manager", "task manager", "control panel", "file explorer", "command prompt",
        "remote desktop", "environment variables", "disk management", "event viewer", "registry editor",
        "restart computer", "shut down", "lock screen", "sign out", "empty recycle bin",
        "add or remove programs", "default apps", "startup apps", "color picker", "fancy zones",
    };

    private static readonly string[] ChineseLeadingAiCues =
    [
        "帮我", "帮忙", "请帮", "请把", "请用", "请给", "请问", "请解释", "请总结", "请翻译",
        "请写", "请分析", "请列举", "请比较", "请对比", "请推荐", "请优化", "请重构", "请润色",
        "给我", "告诉我", "查一下", "查下", "搜一下", "搜下", "找一下", "问一下", "问下",
        "解释", "总结", "概括", "提炼", "翻译", "润色", "改写", "扩写", "缩写",
        "优化", "重构", "排查", "分析", "对比", "比较", "推荐", "列举", "举例",
        "写一个", "写个", "写段", "写一段", "生成", "设计一个", "教我",
        "如何", "怎么", "怎样", "为啥", "为什么", "为何", "什么是", "啥是", "什么叫",
        "哪些", "哪个", "有没有", "能不能", "可以吗", "是否", "是不是", "区别",
    ];

    private static readonly string[] ChineseContainedAiCues =
    [
        "是什么", "是什么意思", "什么意思",
        "怎么用", "怎么做", "怎么解决", "怎么配", "怎么查", "怎么写", "怎么看", "怎么删", "怎么改", "怎么安装", "怎么回事", "怎么处理", "怎么办",
        "如何实现", "如何解决", "如何使用", "如何配置", "如何安装", "如何优化", "如何排查",
        "为什么", "为啥", "有哪些", "有什么用", "有什么区别", "的区别", "区别是什么",
        "优缺点", "原理", "最佳实践", "报错", "对比一下", "哪个更好", "推荐一下", "帮我",
    ];

    private static readonly HashSet<string> EnglishLeadingAiWords = new(StringComparer.OrdinalIgnoreCase)
    {
        // Interrogatives & auxiliaries
        "what", "what's", "whats", "why", "how", "how's", "when", "where", "who", "who's", "whom", "whose", "which",
        "can", "could", "would", "should", "does", "do", "did", "is", "are", "will", "has", "have",
        // AI imperative verbs
        "explain", "summarize", "summarise", "translate", "write", "generate", "draft", "rewrite",
        "polish", "improve", "refactor", "debug", "fix", "analyze", "analyse", "compare",
        "recommend", "suggest", "help", "tell", "convert", "describe", "define", "outline",
        "review", "brainstorm", "troubleshoot", "diagnose", "optimize", "optimise", "simplify",
        "proofread", "implement", "solve", "calculate", "list",
    };

    private static readonly string[] EnglishLeadingMultiWordCues =
    [
        "show me ",
        "give me ",
        "find out ",
        "difference between ",
        "differences between ",
        "pros and cons ",
        "best way to ",
        "best practice ",
        "best practices ",
    ];

    private const string ChineseSentenceFunctionChars = "的了把被在用给是有吗呢么帮查写看从到与和或但若";

    public static QueryIntentResult Classify(string? rawQuery, ParsedQuickPrompt parsed)
    {
        var trimmed = rawQuery?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            return new QueryIntentResult(QueryIntentLevel.Low, QueryIntentReason.Empty);
        }

        // 1. Explicit QuickAsk actions & directives always win before non-AI filters
        //    (so "? https://..." or "/explain ipconfig /all" or "/todo ..." always ranks #1).
        if (parsed.ActionKind is QuickActionKind.Remember
            or QuickActionKind.OpenMemories
            or QuickActionKind.AddTodo
            or QuickActionKind.OpenTodos)
        {
            return new QueryIntentResult(QueryIntentLevel.Explicit, QueryIntentReason.ExplicitAction);
        }

        if (parsed.HasExplicitDirective)
        {
            if (!parsed.IsIncompleteTrigger)
            {
                return new QueryIntentResult(QueryIntentLevel.Explicit, QueryIntentReason.ExplicitDirective);
            }

            if ((trimmed.StartsWith('/') || trimmed.StartsWith('@')) && trimmed.Length >= 2)
            {
                return new QueryIntentResult(QueryIntentLevel.Explicit, QueryIntentReason.PartialExplicitDirective);
            }

            // Bare "ai", "ask", "?", "？" alone: keep balanced so top-level "AI Chat" commands stay visible
            return new QueryIntentResult(QueryIntentLevel.Medium, QueryIntentReason.BarePassThroughToken);
        }

        if (parsed.IsIncompleteTrigger)
        {
            return trimmed.Length >= 2 && (trimmed.StartsWith('/') || trimmed.StartsWith('@'))
                ? new QueryIntentResult(QueryIntentLevel.Explicit, QueryIntentReason.PartialExplicitDirective)
                : new QueryIntentResult(QueryIntentLevel.Low, QueryIntentReason.ShortPrefix);
        }

        // 2. Single-char inputs are always mid-typing prefixes.
        if (trimmed.Length == 1)
        {
            return new QueryIntentResult(QueryIntentLevel.Low, QueryIntentReason.ShortPrefix);
        }

        var hasSpace = ContainsWhitespace(trimmed);
        var hasCjk = ContainsCjk(trimmed);
        var endsWithQuestionMark = trimmed.EndsWith('?') || trimmed.EndsWith('？');
        var hasStrongQuestionCue = endsWithQuestionMark || HasChineseAiCue(trimmed) || HasEnglishAiCue(trimmed);

        // 3. Strong non-AI filters (paths, URLs, pure math/literals, CLI commands, single bare app tokens)
        if (!hasSpace && IsUrlOrProtocol(trimmed))
        {
            return new QueryIntentResult(QueryIntentLevel.Low, QueryIntentReason.UrlOrProtocol);
        }

        if (!hasStrongQuestionCue && IsFilePathOrFilename(trimmed, hasSpace))
        {
            return new QueryIntentResult(QueryIntentLevel.Low, QueryIntentReason.FilePath);
        }

        if (IsMathOrLiteral(trimmed))
        {
            return new QueryIntentResult(QueryIntentLevel.Low, QueryIntentReason.MathOrLiteral);
        }

        if (!hasStrongQuestionCue && !hasCjk && IsKnownEnglishSystemPhrase(trimmed))
        {
            return new QueryIntentResult(QueryIntentLevel.Low, QueryIntentReason.SystemCommand);
        }

        if (!hasStrongQuestionCue && IsCliCommand(trimmed, hasSpace, hasCjk))
        {
            return new QueryIntentResult(QueryIntentLevel.Low, QueryIntentReason.CliCommand);
        }

        if (!hasSpace && !endsWithQuestionMark)
        {
            if (!hasCjk)
            {
                // Single ASCII word/identifier without spaces (e.g. "notepad", "wt", "chrome", "vscode", "redis")
                return trimmed.Length <= 3
                    ? new QueryIntentResult(QueryIntentLevel.Low, QueryIntentReason.ShortPrefix)
                    : new QueryIntentResult(QueryIntentLevel.Low, QueryIntentReason.SingleAppOrKeyword);
            }

            if (KnownChineseSystemTools.Contains(trimmed))
            {
                return new QueryIntentResult(QueryIntentLevel.Low, QueryIntentReason.SingleAppOrKeyword);
            }

            if (trimmed.Length <= 4 && !HasChineseAiCue(trimmed))
            {
                return new QueryIntentResult(QueryIntentLevel.Low, QueryIntentReason.SingleAppOrKeyword);
            }
        }

        // 4. Strong AI intent signals
        if (endsWithQuestionMark)
        {
            return new QueryIntentResult(QueryIntentLevel.High, QueryIntentReason.TrailingQuestionMark);
        }

        if (HasChineseAiCue(trimmed))
        {
            return new QueryIntentResult(QueryIntentLevel.High, QueryIntentReason.ChineseAiCue);
        }

        if (HasEnglishAiCue(trimmed))
        {
            return new QueryIntentResult(QueryIntentLevel.High, QueryIntentReason.EnglishAiCue);
        }

        if (IsComparisonQuery(trimmed))
        {
            return new QueryIntentResult(QueryIntentLevel.High, QueryIntentReason.ComparisonQuery);
        }

        if (IsErrorOrDiagnostic(trimmed))
        {
            return new QueryIntentResult(QueryIntentLevel.High, QueryIntentReason.ErrorOrDiagnostic);
        }

        if (IsNaturalLanguageSentence(trimmed, hasCjk))
        {
            return new QueryIntentResult(QueryIntentLevel.High, QueryIntentReason.NaturalLanguageSentence);
        }

        // 5. Everything else (multi-word concept / lookup) stays balanced in Medium (Tier 3)
        return new QueryIntentResult(QueryIntentLevel.Medium, QueryIntentReason.AmbiguousLookup);
    }

    private static bool IsUrlOrProtocol(string token)
    {
        foreach (var scheme in UrlSchemes)
        {
            if (token.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (token.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) &&
            (token.Length == 9 || token[9] == ':' || token[9] == '/'))
        {
            return true;
        }

        if (Ipv4TokenRegex.IsMatch(token))
        {
            return true;
        }

        // Bare domain like "github.com" or "docs.microsoft.com/en-us"
        var slashIdx = token.IndexOf('/');
        var hostPart = slashIdx >= 0 ? token[..slashIdx] : token;
        var colonIdx = hostPart.IndexOf(':');
        if (colonIdx >= 0)
        {
            var portPart = hostPart[(colonIdx + 1)..];
            if (portPart.Length == 0 || !AllDigits(portPart))
            {
                return false;
            }

            hostPart = hostPart[..colonIdx];
        }

        var lastDot = hostPart.LastIndexOf('.');
        if (lastDot <= 0 || lastDot >= hostPart.Length - 1)
        {
            return false;
        }

        var tld = hostPart[(lastDot + 1)..];
        if (!CommonWebTlds.Contains(tld))
        {
            return false;
        }

        for (var i = 0; i < hostPart.Length; i++)
        {
            var c = hostPart[i];
            if (!char.IsAsciiLetterOrDigit(c) && c != '.' && c != '-')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsFilePathOrFilename(string text, bool hasSpace)
    {
        // Windows drive path: C:\... or D:/...
        if (text.Length >= 3 && char.IsAsciiLetter(text[0]) && text[1] == ':' && (text[2] == '\\' || text[2] == '/'))
        {
            return true;
        }

        // UNC path: \\server\share
        if (text.Length >= 3 && text[0] == '\\' && text[1] == '\\' && !char.IsWhiteSpace(text[2]))
        {
            return true;
        }

        // Windows environment variable path: %APPDATA%\...
        if (text.Length >= 3 && text[0] == '%')
        {
            var closeIdx = text.IndexOf('%', 1);
            if (closeIdx > 1)
            {
                return true;
            }
        }

        // Home path: ~/... or ~\...
        if (text.Length >= 2 && text[0] == '~' && (text[1] == '/' || text[1] == '\\'))
        {
            return true;
        }

        if (!hasSpace)
        {
            // Relative or Unix absolute path without spaces: ./foo, ../bar, /etc/hosts
            if (text.StartsWith("./", StringComparison.Ordinal) ||
                text.StartsWith("../", StringComparison.Ordinal) ||
                text.StartsWith(".\\", StringComparison.Ordinal) ||
                text.StartsWith("..\\", StringComparison.Ordinal))
            {
                return true;
            }

            if (text.StartsWith('/') && text.Length >= 3 && text.IndexOf('/', 1) > 1)
            {
                return true;
            }

            // Single-token filename with known extension (e.g. report.pdf, setup.exe, notes.md)
            var dotIdx = text.LastIndexOf('.');
            if (dotIdx > 0 && dotIdx < text.Length - 1)
            {
                var ext = text[dotIdx..];
                if (CommonFileExtensions.Contains(ext))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsMathOrLiteral(string text)
    {
        if (HexColorRegex.IsMatch(text) || GuidRegex.IsMatch(text))
        {
            return true;
        }

        // Hex / binary integer literal (e.g. 0xff, 0b1010)
        if (text.Length >= 3 &&
            text[0] == '0' &&
            (text[1] == 'x' || text[1] == 'X' || text[1] == 'b' || text[1] == 'B'))
        {
            var validLiteral = true;
            var isHex = text[1] == 'x' || text[1] == 'X';
            for (var i = 2; i < text.Length; i++)
            {
                var c = text[i];
                if (c == '_')
                {
                    continue;
                }

                if (isHex ? !Uri.IsHexDigit(c) : (c != '0' && c != '1'))
                {
                    validLiteral = false;
                    break;
                }
            }

            if (validLiteral)
            {
                return true;
            }
        }

        // Arithmetic expression check: must contain at least one digit and only valid math chars/words.
        var hasDigit = false;
        var hasOperator = false;
        var iPos = 0;
        while (iPos < text.Length)
        {
            var c = text[iPos];
            if (char.IsWhiteSpace(c))
            {
                iPos++;
                continue;
            }

            if (char.IsAsciiDigit(c))
            {
                hasDigit = true;
                iPos++;
                continue;
            }

            if (c is '+' or '-' or '*' or '/' or '^' or '%' or '=' or '×' or '÷')
            {
                hasOperator = true;
                iPos++;
                continue;
            }

            if (c is '.' or ',' or '(' or ')')
            {
                iPos++;
                continue;
            }

            if (char.IsAsciiLetter(c))
            {
                var start = iPos;
                while (iPos < text.Length && char.IsAsciiLetterOrDigit(text[iPos]))
                {
                    iPos++;
                }

                var word = text[start..iPos];
                if (!MathWords.Contains(word))
                {
                    return false;
                }

                continue;
            }

            return false;
        }

        return hasDigit && (hasOperator || AllDigitsOrDecimal(text));
    }

    private static bool IsKnownEnglishSystemPhrase(string text)
    {
        if (KnownEnglishSystemPhrases.Contains(text))
        {
            return true;
        }

        // Collapse multiple spaces only if present
        if (text.Contains("  ", StringComparison.Ordinal))
        {
            var normalized = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return KnownEnglishSystemPhrases.Contains(normalized);
        }

        return false;
    }

    private static bool IsCliCommand(string text, bool hasSpace, bool hasCjk)
    {
        if (!hasSpace)
        {
            return KnownCliCommands.Contains(text);
        }

        var firstSpace = IndexOfWhitespace(text);
        var firstToken = text[..firstSpace];
        if (!KnownCliCommands.Contains(firstToken))
        {
            return false;
        }

        // If the query contains CJK after a CLI command (e.g. "git 常用命令"), don't force Low
        if (hasCjk)
        {
            return false;
        }

        var rest = text[(firstSpace + 1)..].TrimStart();
        if (rest.Length == 0)
        {
            return true;
        }

        // Explicit flags or shell syntax anywhere in args (-f, --all, /flushdns, |, >, &&)
        if (rest.StartsWith('-') ||
            (rest.StartsWith('/') && rest.Length >= 2 && char.IsAsciiLetter(rest[1])) ||
            rest.Contains(" -", StringComparison.Ordinal) ||
            rest.Contains(" --", StringComparison.Ordinal) ||
            rest.Contains(" |", StringComparison.Ordinal) ||
            rest.Contains(" >", StringComparison.Ordinal) ||
            rest.Contains(" &&", StringComparison.Ordinal))
        {
            return true;
        }

        // Commands whose first argument is almost always a live target (ping 8.8.8.8, ssh host, curl url, cd dir)
        if (AlwaysSingleArgCliCommands.Contains(firstToken))
        {
            var nextSpace = IndexOfWhitespace(rest);
            var secondToken = nextSpace < 0 ? rest : rest[..nextSpace];

            // Avoid misclassifying "ping latency issue" (3+ plain words) as CLI
            if (nextSpace < 0 ||
                IsUrlOrProtocol(secondToken) ||
                IsFilePathOrFilename(secondToken, hasSpace: false) ||
                secondToken.Contains('@', StringComparison.Ordinal) ||
                secondToken.Contains(':', StringComparison.Ordinal))
            {
                return true;
            }
        }

        // Known CLI subcommand (e.g. "git status", "winget install redis", "docker ps")
        if (KnownCliSubcommands.TryGetValue(firstToken, out var subcommands))
        {
            var nextSpace = IndexOfWhitespace(rest);
            var secondToken = nextSpace < 0 ? rest : rest[..nextSpace];
            if (subcommands.Contains(secondToken))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasChineseAiCue(string text)
    {
        foreach (var cue in ChineseLeadingAiCues)
        {
            if (text.StartsWith(cue, StringComparison.Ordinal))
            {
                // Avoid triggering High on bare 2-char nouns like "翻译" / "总结" / "区别"
                if (text.Length > cue.Length || cue.Length >= 3)
                {
                    return true;
                }
            }
        }

        foreach (var cue in ChineseContainedAiCues)
        {
            if (text.Contains(cue, StringComparison.Ordinal))
            {
                return true;
            }
        }

        if (text.Length >= 5 && ContainsCjk(text))
        {
            var last = text[^1];
            if (last is '吗' or '呢' or '么')
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasEnglishAiCue(string text)
    {
        var firstSpace = IndexOfWhitespace(text);
        if (firstSpace <= 0)
        {
            return false;
        }

        foreach (var multiCue in EnglishLeadingMultiWordCues)
        {
            if (text.StartsWith(multiCue, StringComparison.OrdinalIgnoreCase) && text.Length > multiCue.Length)
            {
                return true;
            }
        }

        var firstWord = text[..firstSpace];
        if (!EnglishLeadingAiWords.Contains(firstWord))
        {
            return false;
        }

        // Must have non-empty meaningful content after the opener
        var rest = text[(firstSpace + 1)..].Trim();
        return rest.Length >= 2;
    }

    private static bool IsComparisonQuery(string text)
    {
        var vsIdx = text.IndexOf(" vs ", StringComparison.OrdinalIgnoreCase);
        if (vsIdx > 0 && vsIdx + 4 < text.Length)
        {
            return true;
        }

        var versusIdx = text.IndexOf(" versus ", StringComparison.OrdinalIgnoreCase);
        return versusIdx > 0 && versusIdx + 8 < text.Length;
    }

    private static bool IsErrorOrDiagnostic(string text)
    {
        if (text.Length < 6)
        {
            return false;
        }

        if (text.Contains("Error:", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Traceback", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Segmentation fault", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return CompilerOrHttpErrorRegex.IsMatch(text);
    }

    private static bool IsNaturalLanguageSentence(string text, bool hasCjk)
    {
        if (hasCjk)
        {
            if (text.Length >= 8)
            {
                var cjkCount = 0;
                var hasFunctionChar = false;
                for (var i = 0; i < text.Length; i++)
                {
                    var c = text[i];
                    if (IsCjkChar(c))
                    {
                        cjkCount++;
                        if (!hasFunctionChar && ChineseSentenceFunctionChars.Contains(c, StringComparison.Ordinal))
                        {
                            hasFunctionChar = true;
                        }
                    }
                }

                if (hasFunctionChar || cjkCount >= 8)
                {
                    return true;
                }
            }

            return false;
        }

        // English / Latin prose: >= 4 whitespace-separated tokens with at least 2 alphabetic words
        var wordCount = 0;
        var alphaWordCount = 0;
        var inWord = false;
        var wordHasLetter = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                if (inWord)
                {
                    wordCount++;
                    if (wordHasLetter)
                    {
                        alphaWordCount++;
                    }

                    inWord = false;
                    wordHasLetter = false;
                }
            }
            else
            {
                inWord = true;
                if (char.IsLetter(c))
                {
                    wordHasLetter = true;
                }
            }
        }

        if (inWord)
        {
            wordCount++;
            if (wordHasLetter)
            {
                alphaWordCount++;
            }
        }

        return wordCount >= 4 && alphaWordCount >= 2;
    }

    private static bool ContainsWhitespace(string text) => IndexOfWhitespace(text) >= 0;

    private static int IndexOfWhitespace(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool ContainsCjk(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (IsCjkChar(text[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsCjkChar(char c) =>
        (c >= '\u4E00' && c <= '\u9FFF') ||
        (c >= '\u3400' && c <= '\u4DBF');

    private static bool AllDigits(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (!char.IsAsciiDigit(text[i]))
            {
                return false;
            }
        }

        return text.Length > 0;
    }

    private static bool AllDigitsOrDecimal(string text)
    {
        var dots = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '.')
            {
                dots++;
                if (dots > 1)
                {
                    return false;
                }
            }
            else if (!char.IsAsciiDigit(c) && !char.IsWhiteSpace(c))
            {
                return false;
            }
        }

        return true;
    }
}
