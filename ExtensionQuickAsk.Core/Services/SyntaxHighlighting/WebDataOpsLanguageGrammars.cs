using System.Text.RegularExpressions;

namespace ExtensionQuickAsk.Core.Services.SyntaxHighlighting;

internal static class WebDataOpsLanguageGrammars
{
    public static IReadOnlyList<SyntaxLanguage> CreateAll() =>
    [
        CreateJson(),
        CreateXmlHtml(),
        CreateCss(),
        CreateSql(),
        CreateBash(),
        CreatePowerShell(),
        CreateYaml(),
        CreateIniToml(),
        CreateDockerfile(),
        CreateMakefile(),
        CreateDiff(),
        CreateMarkdown(),
        CreateGraphQl(),
        CreateProtobuf(),
        CreateHttp(),
    ];

    private static SyntaxLanguage CreateJson()
    {
        var keywords = new KeywordTable(
            literals: ["true", "false", "null"],
            highlightFunctionCalls: false,
            ignoreAfterDot: false);

        var propertyKey = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"""(?:\\.|[^""\\\n])*""(?=[ \t]*:)"),
            Relevance = 2,
        };

        var jsonNumber = new SyntaxMode
        {
            Scope = CodeTokenKind.Number,
            Begin = CommonModes.Rx(@"-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?(?![\w])"),
            Relevance = 0,
        };

        return new SyntaxLanguage
        {
            Id = "json",
            DisplayName = "JSON",
            Aliases = ["jsonc", "json5"],
            Keywords = keywords,
            Illegal = CommonModes.Rx(@"(?:^\s*(?:import|using|def|func|class|public|SELECT|#!/)|</|\bvar\b)", RegexOptions.Multiline),
            Contains =
            [
                CommonModes.CLineComment,
                CommonModes.CBlockComment,
                propertyKey,
                CommonModes.QuoteString,
                jsonNumber,
            ],
        };
    }

    private static SyntaxLanguage CreateXmlHtml()
    {
        var xmlEntity = new SyntaxMode
        {
            Scope = CodeTokenKind.EscapeSequence,
            Begin = CommonModes.Rx(@"&(?:[a-zA-Z]+|#[0-9]+|#[xX][0-9a-fA-F]+);"),
            Relevance = 1,
        };

        var tagAttrString = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx("\""),
            End = CommonModes.Rx("\""),
            Contains = [xmlEntity],
        };

        var tagAttrApos = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx("'"),
            End = CommonModes.Rx("'"),
            Contains = [xmlEntity],
        };

        var tagAttrName = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"[A-Za-z_:][\w.:-]*(?=[ \t]*=)"),
            Relevance = 0,
        };

        var tagInternals = new List<SyntaxMode> { tagAttrString, tagAttrApos, tagAttrName };

        var styleTag = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"<(style)\b[^>]*>", RegexOptions.IgnoreCase),
            End = CommonModes.Rx(@"</style>", RegexOptions.IgnoreCase),
            MultiScope = new Dictionary<int, CodeTokenKind> { [1] = CodeTokenKind.Keyword },
            ReturnEnd = true,
            SubLanguage = "css",
            Relevance = 4,
        };

        var scriptTag = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"<(script)\b[^>]*>", RegexOptions.IgnoreCase),
            End = CommonModes.Rx(@"</script>", RegexOptions.IgnoreCase),
            MultiScope = new Dictionary<int, CodeTokenKind> { [1] = CodeTokenKind.Keyword },
            ReturnEnd = true,
            SubLanguage = "javascript",
            Relevance = 4,
        };

        var doctypeOrMeta = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"<!DOCTYPE\b|<\?xml\b|<\?[a-zA-Z][\w-]*", RegexOptions.IgnoreCase),
            End = CommonModes.Rx(@"\?>|>"),
            Contains = [tagAttrString, tagAttrApos],
            Relevance = 5,
        };

        var cdata = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"<!\[CDATA\["),
            End = CommonModes.Rx(@"\]\]>"),
            Relevance = 5,
        };

        var openTag = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"<([A-Za-z_][\w.:-]*)(?=[\s/>])"),
            End = CommonModes.Rx(@"/?>"),
            MultiScope = new Dictionary<int, CodeTokenKind> { [1] = CodeTokenKind.Keyword },
            Contains = tagInternals,
            Relevance = 2,
        };

        var closeTag = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"</([A-Za-z_][\w.:-]*)>"),
            MultiScope = new Dictionary<int, CodeTokenKind> { [1] = CodeTokenKind.Keyword },
            Relevance = 2,
        };

        return new SyntaxLanguage
        {
            Id = "xml",
            DisplayName = "HTML / XML",
            Aliases = ["html", "htm", "xhtml", "xaml", "svg", "csproj", "props", "targets", "plist", "vue", "rss", "atom", "xsl", "xsd"],
            CaseInsensitive = true,
            Contains =
            [
                CommonModes.Comment(@"<!--", @"-->", relevance: 3),
                cdata,
                doctypeOrMeta,
                styleTag,
                scriptTag,
                openTag,
                closeTag,
                xmlEntity,
            ],
        };
    }

    private static SyntaxLanguage CreateCss()
    {
        var atRule = new SyntaxMode
        {
            Scope = CodeTokenKind.Keyword,
            Begin = CommonModes.Rx(@"@[a-zA-Z-][\w-]*"),
            Relevance = 2,
        };

        var cssProperty = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"(?:--|[a-zA-Z])[a-zA-Z0-9-]*(?=[ \t]*:)"),
            Relevance = 1,
        };

        var selectorId = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"#[a-zA-Z_][\w-]*(?=[ \t,{:.>\+\[~])"),
            Relevance = 1,
        };

        var selectorClass = new SyntaxMode
        {
            Scope = CodeTokenKind.TypeName,
            Begin = CommonModes.Rx(@"\.[a-zA-Z_][\w-]*"),
            Relevance = 1,
        };

        var pseudoSelector = new SyntaxMode
        {
            Scope = CodeTokenKind.BuiltIn,
            Begin = CommonModes.Rx(@"::?[a-zA-Z-]+"),
            Relevance = 1,
        };

        var hexColor = new SyntaxMode
        {
            Scope = CodeTokenKind.Number,
            Begin = CommonModes.Rx(@"#[0-9a-fA-F]{3,8}\b"),
            Relevance = 2,
        };

        var cssUnitNumber = new SyntaxMode
        {
            Scope = CodeTokenKind.Number,
            Begin = CommonModes.Rx(@"-?(?:\d+(?:\.\d+)?|\.\d+)(?:px|em|rem|vh|vw|vmin|vmax|ch|ex|pt|pc|in|cm|mm|%|s|ms|deg|rad|turn|fr)?\b"),
            Relevance = 1,
        };

        var important = new SyntaxMode
        {
            Scope = CodeTokenKind.Keyword,
            Begin = CommonModes.Rx(@"!important\b", RegexOptions.IgnoreCase),
            Relevance = 3,
        };

        var cssFunc = new SyntaxMode
        {
            Scope = CodeTokenKind.Function,
            Begin = CommonModes.Rx(@"\b[a-zA-Z_][\w-]*(?=\()"),
            Relevance = 0,
        };

        return new SyntaxLanguage
        {
            Id = "css",
            DisplayName = "CSS",
            Aliases = ["scss", "less", "sass"],
            Illegal = CommonModes.Rx(@"(?:^\s*(?:using |import |def |func |SELECT )|</)", RegexOptions.Multiline),
            Contains =
            [
                CommonModes.CBlockComment,
                CommonModes.CLineComment,
                CommonModes.QuoteString,
                CommonModes.AposString,
                atRule,
                important,
                hexColor,
                cssProperty,
                selectorId,
                selectorClass,
                pseudoSelector,
                cssUnitNumber,
                cssFunc,
            ],
        };
    }

    private static SyntaxLanguage CreateSql()
    {
        var keywords = new KeywordTable(
            keywords:
            [
                "ADD", "ALL", "ALTER", "AND", "ANY", "AS", "ASC", "AUTOINCREMENT", "BEGIN", "BETWEEN", "BY",
                "CASCADE", "CASE", "CAST", "CHECK", "COLLATE", "COLUMN", "COMMIT", "CONFLICT", "CONSTRAINT",
                "CREATE", "CROSS", "CURRENT_DATE", "CURRENT_TIME", "CURRENT_TIMESTAMP", "DATABASE", "DEFAULT",
                "DEFERRABLE", "DELETE", "DESC", "DISTINCT", "DO", "DROP", "ELSE", "END", "EXCEPT", "EXISTS",
                "EXPLAIN", "FETCH", "FILTER", "FIRST", "FOR", "FOREIGN", "FROM", "FULL", "GENERATED", "GROUP",
                "HAVING", "IF", "ILIKE", "IN", "INDEX", "INNER", "INSERT", "INTERSECT", "INTO", "IS", "JOIN",
                "KEY", "LAST", "LEFT", "LIKE", "LIMIT", "MATCH", "NATURAL", "NEXT", "NOT", "NOTHING", "NULLS",
                "OFFSET", "ON", "ONLY", "OR", "ORDER", "OUTER", "OVER", "PARTITION", "PLAN", "PRAGMA", "PRIMARY",
                "QUERY", "RECURSIVE", "REFERENCES", "REINDEX", "RELEASE", "RENAME", "REPLACE", "RESTRICT",
                "RETURNING", "RIGHT", "ROLLBACK", "ROW", "ROWS", "SAVEPOINT", "SCHEMA", "SELECT", "SET", "SHOW",
                "TABLE", "TEMP", "TEMPORARY", "THEN", "TO", "TOP", "TRANSACTION", "TRIGGER", "UNION", "UNIQUE",
                "UPDATE", "UPSERT", "USING", "VACUUM", "VALUES", "VIEW", "VIRTUAL", "WHEN", "WHERE", "WINDOW", "WITH",
            ],
            builtIns:
            [
                "ABS", "AVG", "COALESCE", "CONCAT", "COUNT", "DENSE_RANK", "FIRST_VALUE", "GROUP_CONCAT",
                "IFNULL", "INSTR", "JSON_ARRAY", "JSON_EXTRACT", "JSON_OBJECT", "LAG", "LAST_VALUE", "LEAD",
                "LENGTH", "LOWER", "LTRIM", "MAX", "MIN", "NOW", "NTILE", "NULLIF", "PRINTF", "RANK", "ROUND",
                "ROW_NUMBER", "RTRIM", "STRING_AGG", "SUBSTR", "SUBSTRING", "SUM", "TRIM", "TYPEOF", "UPPER",
            ],
            types:
            [
                "BIGINT", "BINARY", "BIT", "BLOB", "BOOL", "BOOLEAN", "CHAR", "CLOB", "DATE", "DATETIME",
                "DECIMAL", "DOUBLE", "FLOAT", "INT", "INT2", "INT4", "INT8", "INTEGER", "JSON", "JSONB",
                "NCHAR", "NUMERIC", "NVARCHAR", "REAL", "SERIAL", "SMALLINT", "TEXT", "TIME", "TIMESTAMP",
                "TINYINT", "UUID", "VARBINARY", "VARCHAR",
            ],
            literals: ["TRUE", "FALSE", "NULL"],
            caseInsensitive: true);

        var sqlString = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx("'"),
            End = CommonModes.Rx("'"),
            Contains = [new SyntaxMode { Scope = CodeTokenKind.EscapeSequence, Begin = CommonModes.Rx("''") }],
            Relevance = 0,
        };

        var bindParam = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"(?:[@$:][A-Za-z_]\w*|\$\d+)"),
            Relevance = 1,
        };

        var selectAnchor = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"\b(SELECT|INSERT\s+INTO|UPDATE|DELETE\s+FROM|CREATE\s+(?:TABLE|INDEX|VIEW))\b", RegexOptions.IgnoreCase),
            Scope = CodeTokenKind.Keyword,
            Relevance = 4,
        };

        return new SyntaxLanguage
        {
            Id = "sql",
            DisplayName = "SQL",
            Aliases = ["sqlite", "mysql", "postgres", "postgresql", "tsql", "plsql"],
            CaseInsensitive = true,
            Keywords = keywords,
            Illegal = CommonModes.Rx(@"</|^\s*#include\b|^\s*def\s+\w+\(", RegexOptions.Multiline),
            Contains =
            [
                CommonModes.Comment(@"--", @"$"),
                CommonModes.CBlockComment,
                sqlString,
                CommonModes.QuoteString,
                CommonModes.CNumber,
                bindParam,
                selectAnchor,
            ],
        };
    }

    private static SyntaxLanguage CreateBash()
    {
        var keywords = new KeywordTable(
            keywords:
            [
                "case", "coproc", "do", "done", "elif", "else", "esac", "fi", "for", "function", "if", "in",
                "select", "then", "time", "until", "while",
            ],
            builtIns:
            [
                "alias", "awk", "basename", "bg", "break", "builtin", "cat", "cd", "chmod", "chown", "clear",
                "command", "continue", "cp", "curl", "cut", "date", "declare", "df", "diff", "dirname",
                "docker", "dotnet", "du", "echo", "env", "eval", "exec", "exit", "export", "fg", "find",
                "git", "grep", "head", "history", "jobs", "jq", "kill", "kubectl", "less", "let", "ln",
                "local", "ls", "make", "mkdir", "mv", "node", "npm", "npx", "pip", "pnpm", "printf", "ps",
                "pwd", "python", "python3", "read", "readonly", "return", "rm", "rmdir", "rsync", "sed",
                "set", "shift", "shopt", "sleep", "sort", "source", "ssh", "sudo", "tail", "tar", "tee",
                "test", "touch", "tr", "trap", "type", "umask", "unalias", "uname", "uniq", "unset", "wait",
                "wc", "wget", "which", "whoami", "xargs", "yarn", "cargo", "go", "rustc",
            ],
            literals: ["true", "false"],
            highlightFunctionCalls: false);

        var varRef = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"\$(?:\{[^}\n]+\}|[A-Za-z_]\w*|[@*#?$!0-9])"),
            Relevance = 1,
        };

        var cmdSubst = CommonModes.MakeSubstMode(@"\$\(", @"\)", keywords, [varRef, CommonModes.QuoteString, CommonModes.AposString]);

        var quoteString = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx("\""),
            End = CommonModes.Rx("\""),
            Contains = [CommonModes.BackslashEscape, cmdSubst, varRef],
        };

        var aposString = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx("'"),
            End = CommonModes.Rx("'"),
        };

        var heredoc = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"<<-?[ \t]*['""]?([A-Za-z_]\w*)['""]?[^\n]*\n"),
            EndSameAsBeginGroup = 1,
            EndSameAsBeginAtLineStart = true,
            EndSameAsBeginSuffix = @"[ \t]*(?=\n|$)",
            Relevance = 4,
        };

        var cliFlag = new SyntaxMode
        {
            Scope = CodeTokenKind.TypeName,
            Begin = CommonModes.Rx(@"(?<=^|[ \t])--?[a-zA-Z0-9][\w-]*", RegexOptions.Multiline),
            Relevance = 1,
        };

        var funcDef = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"^([ \t]*)([A-Za-z_]\w*)([ \t]*\(\s*\)[ \t]*\{)", RegexOptions.Multiline),
            MultiScope = new Dictionary<int, CodeTokenKind> { [2] = CodeTokenKind.Function },
            Relevance = 2,
        };

        var pathGuard = new SyntaxMode
        {
            Scope = CodeTokenKind.Plain,
            Begin = CommonModes.Rx(@"(?:/[a-zA-Z0-9._-]+){2,}"),
            Relevance = 0,
        };

        return new SyntaxLanguage
        {
            Id = "bash",
            DisplayName = "Bash",
            Aliases = ["sh", "zsh", "shell", "console"],
            Keywords = keywords,
            Illegal = CommonModes.Rx(@"</|^\s*public\s+class\b", RegexOptions.Multiline),
            Contains =
            [
                CommonModes.Shebang,
                CommonModes.HashCommentAtBoundary,
                heredoc,
                funcDef,
                quoteString,
                aposString,
                cmdSubst,
                varRef,
                cliFlag,
                pathGuard,
                CommonModes.CNumber,
            ],
        };
    }

    private static SyntaxLanguage CreatePowerShell()
    {
        var keywords = new KeywordTable(
            keywords:
            [
                "begin", "break", "catch", "class", "continue", "data", "do", "dynamicparam", "else", "elseif",
                "end", "enum", "exit", "filter", "finally", "for", "foreach", "from", "function", "hidden", "if",
                "in", "param", "process", "return", "static", "switch", "throw", "trap", "try", "until", "using",
                "while",
            ],
            builtIns:
            [
                "cat", "cd", "cls", "copy", "curl", "del", "diff", "dir", "echo", "gc", "gci", "gcm", "gi", "gm",
                "gp", "gps", "irm", "iwr", "kill", "ls", "man", "md", "mv", "ni", "ps", "pwd", "ri", "rm",
                "rmdir", "sal", "sc", "select", "set", "sl", "sleep", "sls", "sort", "sp", "start", "tee", "type",
                "wget", "where", "write",
            ],
            types:
            [
                "string", "char", "byte", "int", "long", "bool", "decimal", "single", "double", "DateTime",
                "xml", "array", "hashtable", "void", "pscustomobject", "regex",
            ],
            literals: ["$true", "$false", "$null"],
            caseInsensitive: true,
            allowDollarInIdent: true);

        var psHelpTag = new SyntaxMode
        {
            Scope = CodeTokenKind.DocTag,
            Begin = CommonModes.Rx(@"\.(?:SYNOPSIS|DESCRIPTION|EXAMPLE|INPUTS|OUTPUTS|NOTES|LINK|PARAMETER)\b", RegexOptions.IgnoreCase),
        };

        var psBlockComment = new SyntaxMode
        {
            Scope = CodeTokenKind.Comment,
            Begin = CommonModes.Rx(@"<#"),
            End = CommonModes.Rx(@"#>"),
            Contains = [psHelpTag, CommonModes.DocTagTodo],
            Relevance = 4,
        };

        var psBacktickEscape = new SyntaxMode
        {
            Scope = CodeTokenKind.EscapeSequence,
            Begin = CommonModes.Rx(@"`[\s\S]"),
        };

        var psLiteral = new SyntaxMode
        {
            Scope = CodeTokenKind.Number,
            Begin = CommonModes.Rx(@"\$(?:true|false|null)\b", RegexOptions.IgnoreCase),
            Relevance = 2,
        };

        var psVar = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"\$(?:\{[^}\n]+\}|[A-Za-z_][\w:]*)"),
            Relevance = 1,
        };

        var psSubExpr = CommonModes.MakeSubstMode(@"\$\(", @"\)", keywords, [psLiteral, psVar, CommonModes.CNumber]);

        var psHereDouble = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"@""\n"),
            End = CommonModes.Rx(@"^""@", RegexOptions.Multiline),
            Contains = [psBacktickEscape, psSubExpr, psVar],
            Relevance = 3,
        };

        var psHereSingle = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"@'\n"),
            End = CommonModes.Rx(@"^'@", RegexOptions.Multiline),
            Relevance = 3,
        };

        var psQuoteString = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx("\""),
            End = CommonModes.Rx("\""),
            Contains = [psBacktickEscape, psSubExpr, psVar],
        };

        var psAposString = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx("'"),
            End = CommonModes.Rx("'"),
            Contains = [new SyntaxMode { Scope = CodeTokenKind.EscapeSequence, Begin = CommonModes.Rx("''") }],
        };

        var psCmdlet = new SyntaxMode
        {
            Scope = CodeTokenKind.BuiltIn,
            Begin = CommonModes.Rx(@"\b(?:Add|Clear|Close|Copy|ConvertFrom|ConvertTo|Disable|Enable|Enter|Exit|Expand|Export|Find|Format|ForEach|Get|Group|Import|Initialize|Install|Invoke|Join|Measure|Move|New|Open|Out|Pop|Push|Read|Register|Remove|Rename|Reset|Resolve|Restart|Restore|Save|Search|Select|Send|Set|Show|Sort|Split|Start|Stop|Switch|Test|Update|Use|Wait|Where|Write)-[A-Za-z]\w*\b", RegexOptions.IgnoreCase),
            Relevance = 4,
        };

        var psOperator = new SyntaxMode
        {
            Scope = CodeTokenKind.Keyword,
            Begin = CommonModes.Rx(@"(?<=^|[ \t])-(?:and|or|not|xor|eq|ne|gt|ge|lt|le|like|notlike|match|notmatch|contains|notcontains|in|notin|replace|split|join|is|isnot|as|f)\b", RegexOptions.IgnoreCase | RegexOptions.Multiline),
            Relevance = 3,
        };

        var psParam = new SyntaxMode
        {
            Scope = CodeTokenKind.TypeName,
            Begin = CommonModes.Rx(@"(?<=^|[ \t])-[A-Za-z]\w*", RegexOptions.Multiline),
            Relevance = 1,
        };

        var psTypeBracket = new SyntaxMode
        {
            Scope = CodeTokenKind.TypeName,
            Begin = CommonModes.Rx(@"\[[A-Za-z_][\w.\[\],]*\]"),
            Relevance = 1,
        };

        return new SyntaxLanguage
        {
            Id = "powershell",
            DisplayName = "PowerShell",
            Aliases = ["pwsh", "ps", "ps1", "psm1"],
            CaseInsensitive = true,
            Keywords = keywords,
            Contains =
            [
                psBlockComment,
                CommonModes.HashComment,
                psHereDouble,
                psHereSingle,
                psQuoteString,
                psAposString,
                psCmdlet,
                psOperator,
                psLiteral,
                psSubExpr,
                psVar,
                psParam,
                psTypeBracket,
                CommonModes.CNumber,
            ],
        };
    }

    private static SyntaxLanguage CreateYaml()
    {
        var keywords = new KeywordTable(
            literals: ["true", "false", "yes", "no", "null", "on", "off"],
            caseInsensitive: true,
            highlightFunctionCalls: false,
            ignoreAfterDot: false);

        var docSeparator = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"^(?:---|\.\.\.)[ \t]*$", RegexOptions.Multiline),
            Relevance = 3,
        };

        var yamlKey = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"(?<=^[ \t]*(?:-[ \t]+)?)(?:""[^""\n]+""|'[^'\n]+'|[A-Za-z0-9_.*@/][A-Za-z0-9_.*@ /()-]*?)(?=:(?:[ \t]|$))", RegexOptions.Multiline),
            Relevance = 2,
        };

        var templateVar = new SyntaxMode
        {
            Scope = CodeTokenKind.Subst,
            Begin = CommonModes.Rx(@"\{\{[^}\n]+\}\}|\$\{\{[^}\n]+\}\}"),
            Relevance = 2,
        };

        // Highlight.js onlyAtNodeStart guard for YAML `&anchor` and `*alias`
        var anchorOrAlias = new SyntaxMode
        {
            Scope = CodeTokenKind.TypeName,
            Begin = CommonModes.Rx(@"[&*][A-Za-z0-9_][^\s,\[\]{}]*"),
            Validator = static (text, m) =>
            {
                if (m.Index == 0)
                {
                    return true;
                }

                var prev = text[m.Index - 1];
                return prev is ' ' or '\t' or '\n' or '[' or '{' or ',';
            },
            Relevance = 2,
        };

        var yamlTag = new SyntaxMode
        {
            Scope = CodeTokenKind.TypeName,
            Begin = CommonModes.Rx(@"!!?[A-Za-z0-9_./:-]+"),
            Relevance = 1,
        };

        var timestamp = new SyntaxMode
        {
            Scope = CodeTokenKind.Number,
            Begin = CommonModes.Rx(@"\b\d{4}-\d{2}-\d{2}(?:[Tt ]\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})?)?\b"),
            Relevance = 2,
        };

        var bullet = new SyntaxMode
        {
            Scope = CodeTokenKind.Keyword,
            Begin = CommonModes.Rx(@"^[ \t]*-(?=[ \t]|$)", RegexOptions.Multiline),
            Relevance = 1,
        };

        return new SyntaxLanguage
        {
            Id = "yaml",
            DisplayName = "YAML",
            Aliases = ["yml"],
            CaseInsensitive = true,
            Keywords = keywords,
            Illegal = CommonModes.Rx(@"(?:^\s*\{|\b(?:function|class|public|SELECT)\b|</)", RegexOptions.Multiline),
            Contains =
            [
                CommonModes.HashCommentAtBoundary,
                docSeparator,
                templateVar,
                yamlKey,
                bullet,
                anchorOrAlias,
                yamlTag,
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx("\""), End = CommonModes.Rx("\"|(?=\n)"), Contains = [CommonModes.BackslashEscape, templateVar] },
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx("'"), End = CommonModes.Rx("'|(?=\n)"), Contains = [new SyntaxMode { Scope = CodeTokenKind.EscapeSequence, Begin = CommonModes.Rx("''") }] },
                timestamp,
                CommonModes.CNumber,
            ],
        };
    }

    private static SyntaxLanguage CreateIniToml()
    {
        var keywords = new KeywordTable(
            literals: ["true", "false"],
            caseInsensitive: true,
            highlightFunctionCalls: false,
            ignoreAfterDot: false);

        return new SyntaxLanguage
        {
            Id = "toml",
            DisplayName = "TOML / INI",
            Aliases = ["ini", "cfg", "conf", "env", "properties"],
            Keywords = keywords,
            AutoDetectEnabled = false,
            Contains =
            [
                CommonModes.Comment(@"[#;]", @"$"),
                new SyntaxMode { Scope = CodeTokenKind.Keyword, Begin = CommonModes.Rx(@"^[ \t]*\[{1,2}[^\]\n]+\]{1,2}", RegexOptions.Multiline), Relevance = 3 },
                new SyntaxMode { Scope = CodeTokenKind.Attribute, Begin = CommonModes.Rx(@"^[ \t]*[A-Za-z0-9_.-]+(?=[ \t]*=)", RegexOptions.Multiline), Relevance = 2 },
                CommonModes.QuoteString,
                CommonModes.AposString,
                new SyntaxMode { Scope = CodeTokenKind.Number, Begin = CommonModes.Rx(@"\b\d{4}-\d{2}-\d{2}(?:[Tt ]\d{2}:\d{2}:\d{2}(?:Z|[+-]\d{2}:\d{2})?)?\b") },
                CommonModes.CNumber,
            ],
        };
    }

    private static SyntaxLanguage CreateDockerfile()
    {
        var keywords = new KeywordTable(
            keywords: ["FROM", "AS", "ARG", "ENV", "EXPOSE", "USER", "MAINTAINER", "ONBUILD", "STOPSIGNAL", "WORKDIR", "COPY", "ADD", "LABEL", "VOLUME", "HEALTHCHECK", "SHELL", "RUN", "CMD", "ENTRYPOINT"],
            caseInsensitive: true,
            highlightFunctionCalls: false);

        // Highlight.js Dockerfile sub-language delegation: RUN/CMD/ENTRYPOINT delegate shell commands to bash
        var runShell = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"^[ \t]*(RUN|CMD|ENTRYPOINT)([ \t]+)", RegexOptions.IgnoreCase | RegexOptions.Multiline),
            End = CommonModes.Rx(@"(?<!\\)(?=\n|$)", RegexOptions.Multiline),
            MultiScope = new Dictionary<int, CodeTokenKind> { [1] = CodeTokenKind.Keyword },
            SubLanguage = "bash",
            Relevance = 5,
        };

        var fromDecl = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"^[ \t]*(FROM)([ \t]+)([^\s]+)(?:([ \t]+)(AS)([ \t]+)([^\s]+))?", RegexOptions.IgnoreCase | RegexOptions.Multiline),
            MultiScope = new Dictionary<int, CodeTokenKind>
            {
                [1] = CodeTokenKind.Keyword,
                [3] = CodeTokenKind.StringLiteral,
                [5] = CodeTokenKind.Keyword,
                [7] = CodeTokenKind.TypeName,
            },
            Relevance = 5,
        };

        return new SyntaxLanguage
        {
            Id = "dockerfile",
            DisplayName = "Dockerfile",
            Aliases = ["docker"],
            CaseInsensitive = true,
            Keywords = keywords,
            Illegal = CommonModes.Rx(@"</"),
            Contains =
            [
                CommonModes.HashComment,
                fromDecl,
                runShell,
                CommonModes.QuoteString,
                CommonModes.AposString,
                CommonModes.CNumber,
            ],
        };
    }

    private static SyntaxLanguage CreateMakefile()
    {
        return new SyntaxLanguage
        {
            Id = "makefile",
            DisplayName = "Makefile",
            Aliases = ["mk", "mak", "make"],
            AutoDetectEnabled = false,
            Contains =
            [
                CommonModes.HashComment,
                new SyntaxMode { Scope = CodeTokenKind.Attribute, Begin = CommonModes.Rx(@"^\.[A-Z_]+:", RegexOptions.Multiline) },
                new SyntaxMode { Scope = CodeTokenKind.Keyword, Begin = CommonModes.Rx(@"^[A-Za-z0-9_./-]+(?=[ \t]*:(?!=))", RegexOptions.Multiline), Relevance = 2 },
                new SyntaxMode { Scope = CodeTokenKind.Subst, Begin = CommonModes.Rx(@"\$(?:\([^)\n]+\)|\{[^}\n]+\}|[@<^?*])") },
                CommonModes.QuoteString,
                CommonModes.AposString,
            ],
        };
    }

    private static SyntaxLanguage CreateDiff()
    {
        return new SyntaxLanguage
        {
            Id = "diff",
            DisplayName = "Diff",
            Aliases = ["patch"],
            Contains =
            [
                new SyntaxMode
                {
                    Scope = CodeTokenKind.Attribute,
                    Begin = CommonModes.Rx(@"^@@[ \t]+-\d+(?:,\d+)?[ \t]+\+\d+(?:,\d+)?[ \t]+@@[^\n]*", RegexOptions.Multiline),
                    Relevance = 8,
                },
                new SyntaxMode
                {
                    Scope = CodeTokenKind.Comment,
                    Begin = CommonModes.Rx(@"^(?:diff --git|index [0-9a-f]+|--- |\+\+\+ |={3,}|Index: )[^\n]*", RegexOptions.Multiline),
                    Relevance = 4,
                },
                new SyntaxMode
                {
                    Scope = CodeTokenKind.Addition,
                    Begin = CommonModes.Rx(@"^\+[^\n]*", RegexOptions.Multiline),
                    Relevance = 2,
                },
                new SyntaxMode
                {
                    Scope = CodeTokenKind.Deletion,
                    Begin = CommonModes.Rx(@"^-[^\n]*", RegexOptions.Multiline),
                    Relevance = 2,
                },
            ],
        };
    }

    private static SyntaxLanguage CreateMarkdown()
    {
        return new SyntaxLanguage
        {
            Id = "markdown",
            DisplayName = "Markdown",
            Aliases = ["md", "mkdown", "mkd"],
            AutoDetectEnabled = false,
            Contains =
            [
                new SyntaxMode { Scope = CodeTokenKind.Keyword, Begin = CommonModes.Rx(@"^#{1,6}[ \t]+[^\n]+", RegexOptions.Multiline), Relevance = 2 },
                new SyntaxMode { Scope = CodeTokenKind.Comment, Begin = CommonModes.Rx(@"^>[ \t]?[^\n]*", RegexOptions.Multiline) },
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx(@"`[^`\n]+`") },
                new SyntaxMode
                {
                    Begin = CommonModes.Rx(@"(\[)([^\]\n]+)(\]\()([^)\n]+)(\))"),
                    MultiScope = new Dictionary<int, CodeTokenKind>
                    {
                        [2] = CodeTokenKind.StringLiteral,
                        [4] = CodeTokenKind.BuiltIn,
                    },
                },
                new SyntaxMode { Scope = CodeTokenKind.Keyword, Begin = CommonModes.Rx(@"\*\*[^*\n]+\*\*|__[^_\n]+__") },
                new SyntaxMode { Scope = CodeTokenKind.Comment, Begin = CommonModes.Rx(@"(?<!\*)\*[^*\n]+\*(?!\*)") },
                new SyntaxMode { Scope = CodeTokenKind.Attribute, Begin = CommonModes.Rx(@"^[ \t]*(?:[*+-]|\d+\.)(?=[ \t]+)", RegexOptions.Multiline) },
                new SyntaxMode { Scope = CodeTokenKind.EscapeSequence, Begin = CommonModes.Rx(@"&(?:[a-zA-Z]+|#[0-9]+|#[xX][0-9a-fA-F]+);") },
            ],
        };
    }

    private static SyntaxLanguage CreateGraphQl()
    {
        var keywords = new KeywordTable(
            keywords: ["query", "mutation", "subscription", "fragment", "on", "type", "interface", "union", "enum", "input", "extend", "scalar", "schema", "directive", "implements", "repeatable"],
            types: ["ID", "String", "Int", "Float", "Boolean"],
            literals: ["true", "false", "null"],
            highlightPascalCaseTypes: true);

        return new SyntaxLanguage
        {
            Id = "graphql",
            DisplayName = "GraphQL",
            Aliases = ["gql"],
            Keywords = keywords,
            AutoDetectEnabled = false,
            Contains =
            [
                CommonModes.HashComment,
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx(@"\x22{3}"), End = CommonModes.Rx(@"\x22{3}") },
                CommonModes.QuoteString,
                new SyntaxMode { Scope = CodeTokenKind.Attribute, Begin = CommonModes.Rx(@"@[A-Za-z_]\w*|\$[A-Za-z_]\w*") },
                CommonModes.CNumber,
            ],
        };
    }

    private static SyntaxLanguage CreateProtobuf()
    {
        var keywords = new KeywordTable(
            keywords: ["syntax", "edition", "package", "import", "public", "weak", "option", "message", "enum", "service", "rpc", "returns", "stream", "oneof", "map", "repeated", "optional", "required", "reserved", "extensions", "extend", "to", "max"],
            types: ["double", "float", "int32", "int64", "uint32", "uint64", "sint32", "sint64", "fixed32", "fixed64", "sfixed32", "sfixed64", "bool", "string", "bytes"],
            literals: ["true", "false"],
            highlightPascalCaseTypes: true);

        return new SyntaxLanguage
        {
            Id = "protobuf",
            DisplayName = "Protobuf",
            Aliases = ["proto"],
            Keywords = keywords,
            AutoDetectEnabled = false,
            Contains =
            [
                CommonModes.CLineComment,
                CommonModes.CBlockComment,
                CommonModes.QuoteString,
                CommonModes.AposString,
                CommonModes.CNumber,
                new SyntaxMode
                {
                    Begin = CommonModes.Rx(@"\b(message|enum|service|rpc)\b([ \t]+)([A-Za-z_]\w*)"),
                    MultiScope = new Dictionary<int, CodeTokenKind> { [1] = CodeTokenKind.Keyword, [3] = CodeTokenKind.TypeName },
                },
            ],
        };
    }

    private static SyntaxLanguage CreateHttp()
    {
        return new SyntaxLanguage
        {
            Id = "http",
            DisplayName = "HTTP",
            Aliases = ["https"],
            AutoDetectEnabled = false,
            Contains =
            [
                new SyntaxMode
                {
                    Begin = CommonModes.Rx(@"^(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)[ \t]+(\S+)[ \t]+(HTTP/[\d.]+)", RegexOptions.Multiline),
                    MultiScope = new Dictionary<int, CodeTokenKind>
                    {
                        [1] = CodeTokenKind.Keyword,
                        [2] = CodeTokenKind.StringLiteral,
                        [3] = CodeTokenKind.Number,
                    },
                    Relevance = 6,
                },
                new SyntaxMode
                {
                    Begin = CommonModes.Rx(@"^(HTTP/[\d.]+)[ \t]+(\d{3})[ \t]+([^\n]*)", RegexOptions.Multiline),
                    MultiScope = new Dictionary<int, CodeTokenKind>
                    {
                        [1] = CodeTokenKind.Keyword,
                        [2] = CodeTokenKind.Number,
                        [3] = CodeTokenKind.StringLiteral,
                    },
                    Relevance = 6,
                },
                new SyntaxMode
                {
                    Begin = CommonModes.Rx(@"\n\n(?=[\[{])"),
                    End = CommonModes.Rx(@"\z"),
                    SubLanguage = "json",
                    Relevance = 2,
                },
                new SyntaxMode
                {
                    Begin = CommonModes.Rx(@"^([A-Za-z][A-Za-z0-9-]*)(:[ \t]*)([^\n]*)", RegexOptions.Multiline),
                    MultiScope = new Dictionary<int, CodeTokenKind>
                    {
                        [1] = CodeTokenKind.Attribute,
                        [3] = CodeTokenKind.StringLiteral,
                    },
                    Relevance = 1,
                },
            ],
        };
    }
}
