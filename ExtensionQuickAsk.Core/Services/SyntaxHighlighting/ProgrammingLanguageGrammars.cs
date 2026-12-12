using System.Text.RegularExpressions;

namespace ExtensionQuickAsk.Core.Services.SyntaxHighlighting;

internal static class ProgrammingLanguageGrammars
{
    public static IReadOnlyList<SyntaxLanguage> CreateAll() =>
    [
        CreateCSharp(),
        CreateJavaScript(),
        CreateTypeScript(),
        CreatePython(),
        CreateRust(),
        CreateGo(),
        CreateCpp(),
        CreateJava(),
        CreateKotlin(),
        CreateSwift(),
        CreateDart(),
        CreatePhp(),
        CreateRuby(),
        CreateLua(),
    ];

    private static SyntaxLanguage CreateCSharp()
    {
        var keywords = new KeywordTable(
            keywords:
            [
                "abstract", "add", "alias", "and", "as", "ascending", "async", "await", "base", "break", "by",
                "case", "catch", "checked", "class", "const", "continue", "descending", "do", "else", "equals",
                "event", "explicit", "extern", "file", "finally", "fixed", "for", "foreach", "from", "get",
                "global", "goto", "group", "if", "implicit", "in", "init", "interface", "internal", "into",
                "is", "join", "let", "lock", "nameof", "namespace", "new", "not", "notnull", "on", "operator",
                "or", "orderby", "out", "override", "params", "partial", "private", "protected", "public",
                "readonly", "record", "ref", "remove", "required", "return", "scoped", "sealed", "select",
                "set", "sizeof", "stackalloc", "static", "struct", "switch", "this", "throw", "try", "typeof",
                "unchecked", "unmanaged", "unsafe", "using", "var", "virtual", "void", "volatile", "when",
                "where", "while", "with", "yield",
            ],
            builtIns:
            [
                "bool", "byte", "char", "decimal", "delegate", "double", "dynamic", "enum", "float", "int",
                "long", "nint", "nuint", "object", "sbyte", "short", "string", "uint", "ulong", "ushort",
            ],
            types:
            [
                "Task", "ValueTask", "CancellationToken", "Span", "ReadOnlySpan", "Memory", "ReadOnlyMemory",
                "List", "Dictionary", "HashSet", "IEnumerable", "IReadOnlyList", "IAsyncEnumerable",
                "StringBuilder", "DateTime", "DateTimeOffset", "TimeSpan", "Guid", "Uri", "Exception",
                "Action", "Func", "Console", "Math", "File", "Path", "Directory", "HttpClient",
            ],
            literals: ["true", "false", "null", "default"],
            highlightPascalCaseTypes: true,
            highlightUpperConstants: true);

        var doubleBraceEscape = new SyntaxMode
        {
            Scope = CodeTokenKind.EscapeSequence,
            Begin = CommonModes.Rx(@"\{\{|\}\}"),
        };
        var verbatimQuoteEscape = new SyntaxMode
        {
            Scope = CodeTokenKind.EscapeSequence,
            Begin = CommonModes.Rx("\"\""),
        };

        var subst = CommonModes.MakeSubstMode(@"\{", @"\}", keywords, []);
        var rawString = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"(\${0,4})(\x22{3,})(?!\x22)"),
            EndSameAsBeginGroup = 2,
            Relevance = 3,
        };
        var interpolatedVerbatim = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"(?:\$@|@\$)"""),
            End = CommonModes.Rx("\""),
            Contains = [doubleBraceEscape, verbatimQuoteEscape, subst],
            Relevance = 3,
        };
        var interpolatedString = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"\$"""),
            End = CommonModes.Rx("\"|(?=\n)"),
            Contains = [doubleBraceEscape, CommonModes.BackslashEscape, subst],
            Relevance = 2,
        };
        var verbatimString = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"@"""),
            End = CommonModes.Rx("\""),
            Contains = [verbatimQuoteEscape],
            Relevance = 2,
        };

        subst.Contains.AddRange([interpolatedVerbatim, interpolatedString, verbatimString, CommonModes.QuoteString, CommonModes.AposString, CommonModes.CNumber, CommonModes.CBlockComment]);

        var xmlDocComment = new SyntaxMode
        {
            Scope = CodeTokenKind.Comment,
            Begin = CommonModes.Rx(@"///"),
            End = CommonModes.Rx(@"$", RegexOptions.Multiline),
            BeginScope = CodeTokenKind.DocTag,
            Contains =
            [
                new SyntaxMode { Scope = CodeTokenKind.DocTag, Begin = CommonModes.Rx(@"</?[a-zA-Z][\w:-]*(?:\s+[^>]*)?/?>") },
                CommonModes.DocTagTodo,
            ],
            Relevance = 2,
        };

        var preprocessor = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"^[ \t]*#(?:if|else|elif|endif|define|undef|warning|error|line|region|endregion|pragma|nullable|checksum)\b[^\n]*", RegexOptions.Multiline),
            Relevance = 2,
        };

        var csAttribute = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"^[ \t]*\[(?=[A-Za-z_])", RegexOptions.Multiline),
            End = CommonModes.Rx(@"\]|(?=\n)"),
            ExcludeBegin = true,
            ExcludeEnd = true,
            Contains = [CommonModes.QuoteString, CommonModes.CNumber],
            Relevance = 1,
        };

        var typeDecl = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"\b(class|interface|struct|record|enum|namespace)\b([ \t]+)([A-Za-z_][\w.]*)"),
            MultiScope = new Dictionary<int, CodeTokenKind>
            {
                [1] = CodeTokenKind.Keyword,
                [3] = CodeTokenKind.TypeName,
            },
            Relevance = 2,
        };

        var verbatimIdent = new SyntaxMode
        {
            Scope = CodeTokenKind.Plain,
            Begin = CommonModes.Rx(@"@[A-Za-z_]\w*"),
            Relevance = 0,
        };

        return new SyntaxLanguage
        {
            Id = "csharp",
            DisplayName = "C#",
            Aliases = ["cs", "c#", "dotnet"],
            Keywords = keywords,
            Illegal = CommonModes.Rx(@"::|^\s*def\s+\w+\s*\(|^\s*func\s+", RegexOptions.Multiline),
            Contains =
            [
                xmlDocComment,
                CommonModes.CLineComment,
                CommonModes.CBlockComment,
                preprocessor,
                rawString,
                interpolatedVerbatim,
                interpolatedString,
                verbatimString,
                CommonModes.QuoteString,
                CommonModes.AposString,
                CommonModes.CNumber,
                csAttribute,
                typeDecl,
                verbatimIdent,
            ],
        };
    }

    private static SyntaxLanguage CreateJavaScript() => CreateEcmaScript(isTypeScript: false);

    private static SyntaxLanguage CreateTypeScript() => CreateEcmaScript(isTypeScript: true);

    private static SyntaxLanguage CreateEcmaScript(bool isTypeScript)
    {
        var kwList = new List<string>
        {
            "as", "async", "await", "break", "case", "catch", "class", "const", "continue", "debugger",
            "default", "delete", "do", "else", "export", "extends", "finally", "for", "from", "function",
            "get", "if", "import", "in", "instanceof", "let", "new", "of", "return", "set", "static",
            "switch", "throw", "try", "typeof", "using", "var", "void", "while", "with", "yield",
        };
        if (isTypeScript)
        {
            kwList.AddRange(
            [
                "abstract", "accessor", "asserts", "declare", "enum", "implements", "infer", "interface",
                "is", "keyof", "module", "namespace", "override", "private", "protected", "public",
                "readonly", "satisfies", "type",
            ]);
        }

        var builtIns = new List<string>
        {
            "this", "super", "arguments", "console", "window", "document", "globalThis", "process", "module",
            "exports", "require", "fetch", "setTimeout", "setInterval", "clearTimeout", "clearInterval",
            "parseInt", "parseFloat", "isNaN", "isFinite", "decodeURI", "encodeURI", "decodeURIComponent",
            "encodeURIComponent", "eval", "structuredClone",
        };

        var types = new List<string>
        {
            "Object", "Function", "Boolean", "Symbol", "Math", "Date", "Number", "BigInt", "String", "RegExp",
            "Array", "Set", "Map", "WeakSet", "WeakMap", "Promise", "Proxy", "Reflect", "JSON", "Intl",
            "Error", "TypeError", "RangeError", "SyntaxError", "ReferenceError", "ArrayBuffer", "Uint8Array",
            "URL", "URLSearchParams", "Headers", "Request", "Response", "AbortController", "AbortSignal",
        };
        if (isTypeScript)
        {
            types.AddRange(
            [
                "any", "unknown", "never", "string", "number", "boolean", "bigint", "symbol", "object",
                "Record", "Partial", "Required", "Readonly", "Pick", "Omit", "Exclude", "Extract",
                "NonNullable", "ReturnType", "Parameters", "Awaited", "ReadonlyArray",
            ]);
        }

        var keywords = new KeywordTable(
            keywords: kwList,
            builtIns: builtIns,
            types: types,
            literals: ["true", "false", "null", "undefined", "NaN", "Infinity"],
            highlightPascalCaseTypes: true,
            highlightUpperConstants: true,
            allowDollarInIdent: true);

        var subst = CommonModes.MakeSubstMode(@"\$\{", @"\}", keywords, []);
        var templateString = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx("`"),
            End = CommonModes.Rx("`"),
            Contains = [CommonModes.BackslashEscape, subst],
            Relevance = 2,
        };
        subst.Contains.AddRange([templateString, CommonModes.QuoteString, CommonModes.AposString, CommonModes.CNumber, CommonModes.CLineComment, CommonModes.CBlockComment]);

        var decorator = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"@[A-Za-z_$][\w$]*"),
            Relevance = 2,
        };

        var classDecl = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"\b(class|interface|enum)\b([ \t]+)([A-Za-z_$][\w$]*)(?:([ \t]+)(extends|implements)([ \t]+)([A-Za-z_$][\w$.]*))?"),
            MultiScope = new Dictionary<int, CodeTokenKind>
            {
                [1] = CodeTokenKind.Keyword,
                [3] = CodeTokenKind.TypeName,
                [5] = CodeTokenKind.Keyword,
                [7] = CodeTokenKind.TypeName,
            },
            Relevance = 2,
        };

        var funcDecl = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"\b(function)\b(\s*\*?\s+)([A-Za-z_$][\w$]*)"),
            MultiScope = new Dictionary<int, CodeTokenKind>
            {
                [1] = CodeTokenKind.Keyword,
                [3] = CodeTokenKind.Function,
            },
            Relevance = 2,
        };

        var arrowFuncVar = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"\b(const|let|var)\b([ \t]+)([A-Za-z_$][\w$]*)(?=[ \t]*=[ \t]*(?:async[ \t]+)?(?:<[^>\n]+>[ \t]*)?(?:\([^)\n]*\)(?:[ \t]*:[^=\n]+)?|[A-Za-z_$][\w$]*)[ \t]*=>)"),
            MultiScope = new Dictionary<int, CodeTokenKind>
            {
                [1] = CodeTokenKind.Keyword,
                [3] = CodeTokenKind.Function,
            },
            Relevance = 3,
        };

        var jsxTag = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"</?([A-Za-z][A-Za-z0-9._-]*)(?=[\s/>])"),
            End = CommonModes.Rx(@"/?>"),
            MultiScope = new Dictionary<int, CodeTokenKind>
            {
                [1] = CodeTokenKind.Keyword,
            },
            Validator = static (text, match) =>
            {
                // Highlight.js JSX guard: avoid matching TS generic `<Array<T>>` or `<T, U>` or `<T extends ...>`
                var after = match.Index + match.Length;
                if (after < text.Length && text[after] is '<' or ',')
                {
                    return false;
                }

                if (match.Value.StartsWith("</", StringComparison.Ordinal))
                {
                    return true;
                }

                // Only treat `<Tag>` as JSX if preceded by value starter or line start (not an identifier like `Promise<Response>`)
                var prevIdx = match.Index - 1;
                while (prevIdx >= 0 && text[prevIdx] is ' ' or '\t')
                {
                    prevIdx--;
                }

                if (prevIdx >= 0 && (char.IsLetterOrDigit(text[prevIdx]) || text[prevIdx] is '_' or '$' or ')'))
                {
                    return false;
                }

                return true;
            },
            Contains =
            [
                CommonModes.QuoteString,
                CommonModes.AposString,
                CommonModes.MakeSubstMode(@"\{", @"\}", keywords, [templateString, CommonModes.QuoteString, CommonModes.AposString, CommonModes.CNumber]),
                new SyntaxMode { Scope = CodeTokenKind.Attribute, Begin = CommonModes.Rx(@"\b[A-Za-z_][\w-]*(?=\s*=)") },
            ],
            Relevance = 1,
        };

        var modes = new List<SyntaxMode>
        {
            CommonModes.Shebang,
            CommonModes.CLineComment,
            CommonModes.CBlockComment,
            templateString,
            CommonModes.QuoteString,
            CommonModes.AposString,
            CommonModes.JsRegExp,
            CommonModes.CNumber,
            decorator,
            classDecl,
            funcDecl,
            arrowFuncVar,
            jsxTag,
        };

        if (isTypeScript)
        {
            modes.Insert(9, new SyntaxMode
            {
                Begin = CommonModes.Rx(@"\b(type)\b([ \t]+)([A-Za-z_$][\w$]*)"),
                MultiScope = new Dictionary<int, CodeTokenKind>
                {
                    [1] = CodeTokenKind.Keyword,
                    [3] = CodeTokenKind.TypeName,
                },
                Relevance = 2,
            });
        }

        return new SyntaxLanguage
        {
            Id = isTypeScript ? "typescript" : "javascript",
            DisplayName = isTypeScript ? "TypeScript" : "JavaScript",
            Aliases = isTypeScript ? ["ts", "tsx", "mts", "cts"] : ["js", "jsx", "mjs", "cjs"],
            Keywords = keywords,
            Illegal = CommonModes.Rx(@"^\s*#(?:include|define)\b|^\s*def\s+\w+\s*\(", RegexOptions.Multiline),
            Contains = modes,
        };
    }

    private static SyntaxLanguage CreatePython()
    {
        var keywords = new KeywordTable(
            keywords:
            [
                "and", "as", "assert", "async", "await", "break", "case", "class", "continue", "def", "del",
                "elif", "else", "except", "finally", "for", "from", "global", "if", "import", "in", "is",
                "lambda", "match", "nonlocal", "not", "or", "pass", "raise", "return", "try", "while",
                "with", "yield",
            ],
            builtIns:
            [
                "self", "cls", "__import__", "abs", "aiter", "all", "anext", "any", "ascii", "bin", "bool",
                "breakpoint", "bytearray", "bytes", "callable", "chr", "classmethod", "compile", "complex",
                "delattr", "dict", "dir", "divmod", "enumerate", "eval", "exec", "filter", "float", "format",
                "frozenset", "getattr", "globals", "hasattr", "hash", "help", "hex", "id", "input", "int",
                "isinstance", "issubclass", "iter", "len", "list", "locals", "map", "max", "memoryview",
                "min", "next", "object", "oct", "open", "ord", "pow", "print", "property", "range", "repr",
                "reversed", "round", "set", "setattr", "slice", "sorted", "staticmethod", "str", "sum",
                "super", "tuple", "type", "vars", "zip",
            ],
            types:
            [
                "Any", "Callable", "Coroutine", "Dict", "List", "Literal", "Generic", "Optional", "Sequence",
                "Set", "Tuple", "Type", "Union", "Protocol", "Final", "Annotated", "TypedDict", "Iterable",
                "Mapping", "Generator", "AsyncGenerator", "Path", "Exception", "ValueError", "TypeError", "KeyError",
            ],
            literals: ["True", "False", "None", "Ellipsis", "NotImplemented", "__debug__"],
            highlightPascalCaseTypes: true,
            highlightUpperConstants: true);

        var doubleBrace = new SyntaxMode { Scope = CodeTokenKind.EscapeSequence, Begin = CommonModes.Rx(@"\{\{|\}\}") };
        var subst = CommonModes.MakeSubstMode(@"\{", @"\}", keywords, []);

        var fTripleDouble = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"(?:[fF][rR]|[rR][fF]|[fF])\x22{3}"),
            End = CommonModes.Rx(@"\x22{3}"),
            Contains = [CommonModes.BackslashEscape, doubleBrace, subst],
            Relevance = 3,
        };
        var fTripleSingle = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"(?:[fF][rR]|[rR][fF]|[fF])'''"),
            End = CommonModes.Rx(@"'''"),
            Contains = [CommonModes.BackslashEscape, doubleBrace, subst],
            Relevance = 3,
        };
        var fDouble = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"(?:[fF][rR]|[rR][fF]|[fF])\x22"),
            End = CommonModes.Rx("\"|(?=\n)"),
            Contains = [CommonModes.BackslashEscape, doubleBrace, subst],
            Relevance = 2,
        };
        var fSingle = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"(?:[fF][rR]|[rR][fF]|[fF])'"),
            End = CommonModes.Rx("'|(?=\n)"),
            Contains = [CommonModes.BackslashEscape, doubleBrace, subst],
            Relevance = 2,
        };
        var tripleDouble = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"(?:[uUbBrR]|[bB][rR]|[rR][bB])?\x22{3}"),
            End = CommonModes.Rx(@"\x22{3}"),
            Contains = [CommonModes.BackslashEscape],
            Relevance = 3,
        };
        var tripleSingle = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"(?:[uUbBrR]|[bB][rR]|[rR][bB])?'''"),
            End = CommonModes.Rx(@"'''"),
            Contains = [CommonModes.BackslashEscape],
            Relevance = 3,
        };
        var prefixedQuote = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"(?:[uUbBrR]|[bB][rR]|[rR][bB])\x22"),
            End = CommonModes.Rx("\"|(?=\n)"),
            Contains = [CommonModes.BackslashEscape],
            Relevance = 2,
        };
        var prefixedApos = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"(?:[uUbBrR]|[bB][rR]|[rR][bB])'"),
            End = CommonModes.Rx("'|(?=\n)"),
            Contains = [CommonModes.BackslashEscape],
            Relevance = 2,
        };

        var pyNumber = new SyntaxMode
        {
            Scope = CodeTokenKind.Number,
            Begin = CommonModes.Rx(@"(?<![\w])(?:0[xX](?:_?[0-9a-fA-F])+|0[bB](?:_?[01])+|0[oO](?:_?[0-7])+|(?:\d(?:_?\d)*(?:\.\d(?:_?\d)*)?|\.\d(?:_?\d)*)(?:[eE][+-]?\d(?:_?\d)*)?)[jJlL]?(?![\w])"),
            Relevance = 0,
        };

        subst.Contains.AddRange([CommonModes.QuoteString, CommonModes.AposString, pyNumber]);

        var replPrompt = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"^(?:>>>|\.\.\.) ", RegexOptions.Multiline),
            Relevance = 3,
        };

        var decorator = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"^[ \t]*@[A-Za-z_][\w.]*", RegexOptions.Multiline),
            Relevance = 2,
        };

        var defDecl = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"\b(def)\b([ \t]+)([A-Za-z_]\w*)"),
            MultiScope = new Dictionary<int, CodeTokenKind>
            {
                [1] = CodeTokenKind.Keyword,
                [3] = CodeTokenKind.Function,
            },
            Relevance = 3,
        };

        var classDecl = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"\b(class)\b([ \t]+)([A-Za-z_]\w*)(?:\(\s*([A-Za-z_][\w.]*))?"),
            MultiScope = new Dictionary<int, CodeTokenKind>
            {
                [1] = CodeTokenKind.Keyword,
                [3] = CodeTokenKind.TypeName,
                [4] = CodeTokenKind.TypeName,
            },
            Relevance = 2,
        };

        return new SyntaxLanguage
        {
            Id = "python",
            DisplayName = "Python",
            Aliases = ["py", "gyp", "ipython"],
            Keywords = keywords,
            Illegal = CommonModes.Rx(@"</|=>|;\s*$", RegexOptions.Multiline),
            Contains =
            [
                CommonModes.Shebang,
                replPrompt,
                CommonModes.HashComment,
                fTripleDouble,
                fTripleSingle,
                fDouble,
                fSingle,
                tripleDouble,
                tripleSingle,
                prefixedQuote,
                prefixedApos,
                CommonModes.QuoteString,
                CommonModes.AposString,
                pyNumber,
                decorator,
                defDecl,
                classDecl,
            ],
        };
    }

    private static SyntaxLanguage CreateRust()
    {
        var keywords = new KeywordTable(
            keywords:
            [
                "abstract", "as", "async", "await", "become", "box", "break", "const", "continue", "crate",
                "do", "dyn", "else", "enum", "extern", "final", "fn", "for", "if", "impl", "in", "let", "loop",
                "macro", "match", "mod", "move", "mut", "override", "priv", "pub", "raw", "ref", "return",
                "self", "Self", "static", "struct", "super", "trait", "try", "type", "typeof", "union",
                "unsafe", "unsized", "use", "virtual", "where", "while", "yield",
            ],
            builtIns:
            [
                "Copy", "Send", "Sized", "Sync", "Drop", "Fn", "FnMut", "FnOnce", "ToOwned", "Clone", "Debug",
                "Display", "PartialEq", "PartialOrd", "Eq", "Ord", "AsRef", "AsMut", "Into", "From", "Default",
                "Iterator", "Extend", "IntoIterator", "ToString", "drop",
                "assert!", "assert_eq!", "assert_ne!", "debug_assert!", "debug_assert_eq!", "cfg!", "concat!",
                "dbg!", "env!", "eprint!", "eprintln!", "file!", "format!", "format_args!", "include_bytes!",
                "include_str!", "line!", "macro_rules!", "matches!", "option_env!", "panic!", "print!",
                "println!", "stringify!", "todo!", "unimplemented!", "unreachable!", "vec!", "write!", "writeln!",
            ],
            types:
            [
                "i8", "i16", "i32", "i64", "i128", "isize", "u8", "u16", "u32", "u64", "u128", "usize",
                "f16", "f32", "f64", "f128", "str", "char", "bool", "Box", "Option", "Result", "String",
                "Vec", "Arc", "Rc", "Cell", "RefCell", "HashMap", "HashSet", "BTreeMap", "Cow", "Pin", "Future",
            ],
            literals: ["true", "false", "Some", "None", "Ok", "Err"],
            highlightPascalCaseTypes: true,
            highlightUpperConstants: true,
            allowBangSuffix: true);

        var rustRawString = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"b?r(#*)"""),
            EndSameAsBeginGroup = 1,
            EndSameAsBeginPrefix = "\"",
            Relevance = 3,
        };

        var rustString = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"b?"""),
            End = CommonModes.Rx("\""),
            Contains = [CommonModes.BackslashEscape],
        };

        var rustLifetime = new SyntaxMode
        {
            Scope = CodeTokenKind.EscapeSequence,
            Begin = CommonModes.Rx(@"'(?:[a-zA-Z_][a-zA-Z0-9_]*)(?!')"),
            Relevance = 3,
        };

        var rustChar = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"b?'(?:\\(?:x[0-9a-fA-F]{2}|u\{[0-9a-fA-F]+\}|.)|[^'\\\n])'"),
            Relevance = 1,
        };

        var rustAttrBrackets = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"\["),
            End = CommonModes.Rx(@"\]"),
            AllowSelf = true,
            Contains = [rustString, rustRawString, CommonModes.CNumber],
        };

        var rustAttr = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"#!?[" + @"\[]"),
            End = CommonModes.Rx(@"\]"),
            Contains = [rustAttrBrackets, rustString, rustRawString, CommonModes.CNumber],
            Relevance = 4,
        };

        var fnDecl = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"\b(fn)\b([ \t]+)([A-Za-z_]\w*)"),
            MultiScope = new Dictionary<int, CodeTokenKind>
            {
                [1] = CodeTokenKind.Keyword,
                [3] = CodeTokenKind.Function,
            },
            Relevance = 3,
        };

        var typeDecl = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"\b(struct|enum|trait|union|impl|type|mod)\b([ \t]+)([A-Za-z_]\w*)"),
            MultiScope = new Dictionary<int, CodeTokenKind>
            {
                [1] = CodeTokenKind.Keyword,
                [3] = CodeTokenKind.TypeName,
            },
            Relevance = 2,
        };

        return new SyntaxLanguage
        {
            Id = "rust",
            DisplayName = "Rust",
            Aliases = ["rs"],
            Keywords = keywords,
            Illegal = CommonModes.Rx(@"</"),
            Contains =
            [
                CommonModes.Comment(@"///|//!", @"$", relevance: 2),
                CommonModes.CLineComment,
                CommonModes.Comment(@"/\*", @"\*/", allowNestedSelf: true, relevance: 0),
                rustAttr,
                rustRawString,
                rustString,
                rustChar,
                rustLifetime,
                CommonModes.CNumber,
                fnDecl,
                typeDecl,
            ],
        };
    }

    private static SyntaxLanguage CreateGo()
    {
        var keywords = new KeywordTable(
            keywords:
            [
                "break", "case", "chan", "const", "continue", "default", "defer", "else", "fallthrough",
                "for", "func", "go", "goto", "if", "import", "interface", "map", "package", "range",
                "return", "select", "struct", "switch", "type", "var",
            ],
            builtIns:
            [
                "append", "cap", "clear", "close", "complex", "copy", "delete", "imag", "len", "make",
                "max", "min", "new", "panic", "print", "println", "real", "recover",
            ],
            types:
            [
                "any", "bool", "byte", "comparable", "complex64", "complex128", "error", "float32", "float64",
                "int", "int8", "int16", "int32", "int64", "rune", "string", "uint", "uint8", "uint16",
                "uint32", "uint64", "uintptr",
            ],
            literals: ["true", "false", "iota", "nil"],
            highlightPascalCaseTypes: true);

        var rawBacktickString = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx("`"),
            End = CommonModes.Rx("`"),
            Relevance = 1,
        };

        var methodDecl = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"\b(func)\b([ \t]+)(?:\([^)\n]+\)[ \t]+)?([A-Za-z_]\w*)(?=\s*\()"),
            MultiScope = new Dictionary<int, CodeTokenKind>
            {
                [1] = CodeTokenKind.Keyword,
                [3] = CodeTokenKind.Function,
            },
            Relevance = 4,
        };

        var typeDecl = new SyntaxMode
        {
            Begin = CommonModes.Rx(@"\b(type)\b([ \t]+)([A-Za-z_]\w*)"),
            MultiScope = new Dictionary<int, CodeTokenKind>
            {
                [1] = CodeTokenKind.Keyword,
                [3] = CodeTokenKind.TypeName,
            },
            Relevance = 2,
        };

        var shortDecl = new SyntaxMode
        {
            Scope = CodeTokenKind.Plain,
            Begin = CommonModes.Rx(@":="),
            Relevance = 2,
        };

        return new SyntaxLanguage
        {
            Id = "go",
            DisplayName = "Go",
            Aliases = ["golang"],
            Keywords = keywords,
            Illegal = CommonModes.Rx(@"</|^\s*class\s+", RegexOptions.Multiline),
            Contains =
            [
                CommonModes.CLineComment,
                CommonModes.CBlockComment,
                rawBacktickString,
                CommonModes.QuoteString,
                CommonModes.AposString,
                CommonModes.CNumber,
                methodDecl,
                typeDecl,
                shortDecl,
            ],
        };
    }

    private static SyntaxLanguage CreateCpp()
    {
        var keywords = new KeywordTable(
            keywords:
            [
                "alignas", "alignof", "and", "and_eq", "asm", "auto", "bitand", "bitor", "break", "case",
                "catch", "class", "co_await", "co_return", "co_yield", "compl", "concept", "const", "const_cast",
                "consteval", "constexpr", "constinit", "continue", "decltype", "default", "delete", "do",
                "dynamic_cast", "else", "enum", "explicit", "export", "extern", "final", "for", "friend",
                "goto", "if", "inline", "mutable", "namespace", "new", "noexcept", "not", "not_eq", "operator",
                "or", "or_eq", "override", "private", "protected", "public", "register", "reinterpret_cast",
                "requires", "return", "sizeof", "static", "static_assert", "static_cast", "struct", "switch",
                "template", "this", "thread_local", "throw", "try", "typedef", "typeid", "typename", "union",
                "using", "virtual", "volatile", "while", "xor", "xor_eq",
            ],
            builtIns:
            [
                "std", "cin", "cout", "cerr", "clog", "endl", "printf", "fprintf", "snprintf", "malloc",
                "calloc", "realloc", "free", "memcpy", "memset", "strlen", "move", "forward", "make_unique",
                "make_shared", "swap", "sort", "find", "begin", "end",
            ],
            types:
            [
                "bool", "char", "char8_t", "char16_t", "char32_t", "double", "float", "int", "long", "short",
                "signed", "unsigned", "void", "wchar_t", "size_t", "ptrdiff_t", "int8_t", "int16_t", "int32_t",
                "int64_t", "uint8_t", "uint16_t", "uint32_t", "uint64_t", "uintptr_t", "string", "string_view",
                "vector", "map", "unordered_map", "set", "unordered_set", "array", "span", "optional",
                "variant", "tuple", "pair", "unique_ptr", "shared_ptr", "weak_ptr", "function", "thread",
                "mutex", "atomic",
            ],
            literals: ["true", "false", "nullptr", "NULL"],
            highlightPascalCaseTypes: true,
            highlightUpperConstants: true);

        var preprocessor = new SyntaxMode
        {
            Scope = CodeTokenKind.Attribute,
            Begin = CommonModes.Rx(@"^[ \t]*#[ \t]*[a-zA-Z_]\w*", RegexOptions.Multiline),
            End = CommonModes.Rx(@"(?<!\\)$", RegexOptions.Multiline),
            Contains =
            [
                CommonModes.QuoteString,
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx(@"<[^>\n]+>") },
                CommonModes.CLineComment,
                CommonModes.CBlockComment,
            ],
            Relevance = 3,
        };

        var rawString = new SyntaxMode
        {
            Scope = CodeTokenKind.StringLiteral,
            Begin = CommonModes.Rx(@"(?:u8|u|U|L)?R""([^\s()\\]{0,16})\("),
            EndSameAsBeginGroup = 1,
            EndSameAsBeginPrefix = @"\)",
            EndSameAsBeginSuffix = "\"",
            Relevance = 3,
        };

        var cppNumber = new SyntaxMode
        {
            Scope = CodeTokenKind.Number,
            Begin = CommonModes.Rx(@"(?<![\w])(?:0[xX][0-9a-fA-F](?:'?[0-9a-fA-F])*|0[bB][01](?:'?[01])*|(?:\d(?:'?\d)*(?:\.\d(?:'?\d)*)?|\.\d(?:'?\d)*)(?:[eE][+-]?\d(?:'?\d)*)?)[uUlLfF]*(?![\w])"),
            Relevance = 0,
        };

        return new SyntaxLanguage
        {
            Id = "cpp",
            DisplayName = "C++",
            Aliases = ["c++", "c", "h", "hpp", "cc", "cxx", "hxx", "hh"],
            Keywords = keywords,
            Illegal = CommonModes.Rx(@"^\s*def\s+\w+\s*\(|^\s*func\s+", RegexOptions.Multiline),
            Contains =
            [
                CommonModes.CLineComment,
                CommonModes.CBlockComment,
                preprocessor,
                rawString,
                CommonModes.QuoteString,
                CommonModes.AposString,
                cppNumber,
            ],
        };
    }

    private static SyntaxLanguage CreateJava()
    {
        var keywords = new KeywordTable(
            keywords:
            [
                "abstract", "assert", "break", "case", "catch", "class", "const", "continue", "default", "do",
                "else", "enum", "extends", "final", "finally", "for", "goto", "if", "implements", "import",
                "instanceof", "interface", "native", "new", "non-sealed", "package", "permits", "private",
                "protected", "public", "record", "return", "sealed", "static", "strictfp", "super", "switch",
                "synchronized", "this", "throw", "throws", "transient", "try", "var", "void", "volatile",
                "when", "while", "yield",
            ],
            builtIns: ["System", "String", "Object", "Integer", "Long", "Double", "Boolean", "List", "Map", "Set", "Optional", "Stream", "CompletableFuture"],
            types: ["boolean", "byte", "char", "double", "float", "int", "long", "short"],
            literals: ["true", "false", "null"],
            highlightPascalCaseTypes: true,
            highlightUpperConstants: true);

        return new SyntaxLanguage
        {
            Id = "java",
            DisplayName = "Java",
            Aliases = ["jsp"],
            Keywords = keywords,
            AutoDetectEnabled = false,
            Contains =
            [
                CommonModes.CLineComment,
                CommonModes.CBlockComment,
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx("\"\"\""), End = CommonModes.Rx("\"\"\""), Contains = [CommonModes.BackslashEscape] },
                CommonModes.QuoteString,
                CommonModes.AposString,
                CommonModes.CNumber,
                new SyntaxMode { Scope = CodeTokenKind.Attribute, Begin = CommonModes.Rx(@"@[A-Za-z_][\w.]*") },
                new SyntaxMode
                {
                    Begin = CommonModes.Rx(@"\b(class|interface|enum|record)\b([ \t]+)([A-Za-z_]\w*)"),
                    MultiScope = new Dictionary<int, CodeTokenKind> { [1] = CodeTokenKind.Keyword, [3] = CodeTokenKind.TypeName },
                },
            ],
        };
    }

    private static SyntaxLanguage CreateKotlin()
    {
        var keywords = new KeywordTable(
            keywords:
            [
                "abstract", "actual", "annotation", "as", "break", "by", "catch", "class", "companion", "const",
                "constructor", "continue", "crossinline", "data", "delegate", "do", "else", "enum", "expect",
                "external", "final", "finally", "for", "fun", "get", "if", "import", "in", "infix", "init",
                "inline", "inner", "interface", "internal", "is", "lateinit", "noinline", "object", "open",
                "operator", "out", "override", "package", "private", "protected", "public", "reified", "return",
                "sealed", "set", "super", "suspend", "tailrec", "this", "throw", "try", "typealias", "val",
                "var", "vararg", "when", "where", "while",
            ],
            builtIns: ["println", "print", "listOf", "mutableListOf", "mapOf", "setOf", "arrayOf", "let", "apply", "also", "run", "with", "require", "check", "error"],
            types: ["Any", "Unit", "Nothing", "Boolean", "Byte", "Short", "Int", "Long", "Float", "Double", "Char", "String", "List", "Map", "Set", "Flow", "Deferred"],
            literals: ["true", "false", "null"],
            highlightPascalCaseTypes: true,
            highlightUpperConstants: true);

        var subst = CommonModes.MakeSubstMode(@"\$\{", @"\}", keywords, [CommonModes.QuoteString, CommonModes.CNumber]);
        var varRef = new SyntaxMode { Scope = CodeTokenKind.Subst, Begin = CommonModes.Rx(@"\$[A-Za-z_]\w*") };

        return new SyntaxLanguage
        {
            Id = "kotlin",
            DisplayName = "Kotlin",
            Aliases = ["kt", "kts"],
            Keywords = keywords,
            AutoDetectEnabled = false,
            Contains =
            [
                CommonModes.CLineComment,
                CommonModes.Comment(@"/\*", @"\*/", includeJsDocTags: true, allowNestedSelf: true),
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx("\"\"\""), End = CommonModes.Rx("\"\"\""), Contains = [subst, varRef] },
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx("\""), End = CommonModes.Rx("\"|(?=\n)"), Contains = [CommonModes.BackslashEscape, subst, varRef] },
                CommonModes.AposString,
                CommonModes.CNumber,
                new SyntaxMode { Scope = CodeTokenKind.Attribute, Begin = CommonModes.Rx(@"@[A-Za-z_][\w.:]*") },
                new SyntaxMode
                {
                    Begin = CommonModes.Rx(@"\b(fun)\b([ \t]+)([A-Za-z_]\w*)"),
                    MultiScope = new Dictionary<int, CodeTokenKind> { [1] = CodeTokenKind.Keyword, [3] = CodeTokenKind.Function },
                },
            ],
        };
    }

    private static SyntaxLanguage CreateSwift()
    {
        var keywords = new KeywordTable(
            keywords:
            [
                "actor", "as", "associatedtype", "async", "await", "break", "case", "catch", "class", "continue",
                "default", "defer", "deinit", "do", "else", "enum", "extension", "fallthrough", "fileprivate",
                "for", "func", "get", "guard", "if", "import", "in", "indirect", "infix", "init", "inout",
                "internal", "is", "isolated", "lazy", "let", "mutating", "nonisolated", "nonmutating", "open",
                "operator", "optional", "override", "postfix", "prefix", "private", "protocol", "public",
                "repeat", "required", "rethrows", "return", "self", "Self", "set", "some", "static", "struct",
                "subscript", "super", "switch", "throw", "throws", "try", "typealias", "unowned", "var",
                "weak", "where", "while",
            ],
            builtIns: ["print", "debugPrint", "fatalError", "precondition", "assert", "min", "max", "abs", "zip"],
            types: ["Int", "UInt", "Double", "Float", "Bool", "String", "Character", "Array", "Dictionary", "Set", "Optional", "Result", "Task", "Any", "Void"],
            literals: ["true", "false", "nil"],
            highlightPascalCaseTypes: true);

        var subst = CommonModes.MakeSubstMode(@"\\\(", @"\)", keywords, [CommonModes.CNumber]);
        return new SyntaxLanguage
        {
            Id = "swift",
            DisplayName = "Swift",
            Aliases = [],
            Keywords = keywords,
            AutoDetectEnabled = false,
            Contains =
            [
                CommonModes.CLineComment,
                CommonModes.Comment(@"/\*", @"\*/", allowNestedSelf: true),
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx("\"\"\""), End = CommonModes.Rx("\"\"\""), Contains = [subst, CommonModes.BackslashEscape] },
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx("\""), End = CommonModes.Rx("\"|(?=\n)"), Contains = [subst, CommonModes.BackslashEscape] },
                CommonModes.CNumber,
                new SyntaxMode { Scope = CodeTokenKind.Attribute, Begin = CommonModes.Rx(@"@[A-Za-z_]\w*|#[A-Za-z_]\w*") },
                new SyntaxMode
                {
                    Begin = CommonModes.Rx(@"\b(func)\b([ \t]+)([A-Za-z_]\w*)"),
                    MultiScope = new Dictionary<int, CodeTokenKind> { [1] = CodeTokenKind.Keyword, [3] = CodeTokenKind.Function },
                },
            ],
        };
    }

    private static SyntaxLanguage CreateDart()
    {
        var keywords = new KeywordTable(
            keywords:
            [
                "abstract", "as", "assert", "async", "await", "base", "break", "case", "catch", "class", "const",
                "continue", "covariant", "default", "deferred", "do", "dynamic", "else", "enum", "export",
                "extends", "extension", "external", "factory", "final", "finally", "for", "Function", "get",
                "hide", "if", "implements", "import", "in", "interface", "is", "late", "library", "mixin", "new",
                "on", "operator", "part", "required", "rethrow", "return", "sealed", "set", "show", "static",
                "super", "switch", "sync", "this", "throw", "try", "typedef", "var", "void", "when", "while",
                "with", "yield",
            ],
            builtIns: ["print", "identical"],
            types: ["bool", "double", "int", "num", "String", "List", "Map", "Set", "Future", "Stream", "Object", "Widget", "BuildContext", "State", "StatelessWidget", "StatefulWidget"],
            literals: ["true", "false", "null"],
            highlightPascalCaseTypes: true);

        var subst = CommonModes.MakeSubstMode(@"\$\{", @"\}", keywords, [CommonModes.CNumber]);
        var varRef = new SyntaxMode { Scope = CodeTokenKind.Subst, Begin = CommonModes.Rx(@"\$[A-Za-z_]\w*") };

        return new SyntaxLanguage
        {
            Id = "dart",
            DisplayName = "Dart",
            Aliases = [],
            Keywords = keywords,
            AutoDetectEnabled = false,
            Contains =
            [
                CommonModes.CLineComment,
                CommonModes.CBlockComment,
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx(@"r?\x22{3}"), End = CommonModes.Rx(@"\x22{3}"), Contains = [CommonModes.BackslashEscape, subst, varRef] },
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx(@"r?'''"), End = CommonModes.Rx(@"'''"), Contains = [CommonModes.BackslashEscape, subst, varRef] },
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx(@"r?\x22"), End = CommonModes.Rx("\"|(?=\n)"), Contains = [CommonModes.BackslashEscape, subst, varRef] },
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx(@"r?'"), End = CommonModes.Rx("'|(?=\n)"), Contains = [CommonModes.BackslashEscape, subst, varRef] },
                CommonModes.CNumber,
                new SyntaxMode { Scope = CodeTokenKind.Attribute, Begin = CommonModes.Rx(@"@[A-Za-z_]\w*") },
            ],
        };
    }

    private static SyntaxLanguage CreatePhp()
    {
        var keywords = new KeywordTable(
            keywords:
            [
                "abstract", "and", "array", "as", "break", "callable", "case", "catch", "class", "clone",
                "const", "continue", "declare", "default", "do", "echo", "else", "elseif", "empty", "enum",
                "extends", "final", "finally", "fn", "for", "foreach", "function", "global", "goto", "if",
                "implements", "include", "include_once", "instanceof", "interface", "isset", "list", "match",
                "namespace", "new", "or", "print", "private", "protected", "public", "readonly", "require",
                "require_once", "return", "static", "switch", "throw", "trait", "try", "unset", "use", "var",
                "while", "xor", "yield",
            ],
            types: ["int", "float", "string", "bool", "void", "mixed", "never", "object", "iterable", "self", "parent"],
            literals: ["true", "false", "null"],
            caseInsensitive: true,
            highlightPascalCaseTypes: true);

        var phpVar = new SyntaxMode { Scope = CodeTokenKind.Attribute, Begin = CommonModes.Rx(@"\$[A-Za-z_]\w*") };

        return new SyntaxLanguage
        {
            Id = "php",
            DisplayName = "PHP",
            Aliases = [],
            Keywords = keywords,
            AutoDetectEnabled = false,
            Contains =
            [
                new SyntaxMode { Scope = CodeTokenKind.Attribute, Begin = CommonModes.Rx(@"<\?(?:php|=)?|\?>"), Relevance = 5 },
                CommonModes.CLineComment,
                CommonModes.HashComment,
                CommonModes.CBlockComment,
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx("\""), End = CommonModes.Rx("\""), Contains = [CommonModes.BackslashEscape, phpVar] },
                CommonModes.MultilineAposString,
                CommonModes.CNumber,
                phpVar,
            ],
        };
    }

    private static SyntaxLanguage CreateRuby()
    {
        var keywords = new KeywordTable(
            keywords:
            [
                "alias", "and", "begin", "break", "case", "class", "def", "defined?", "do", "else", "elsif",
                "end", "ensure", "for", "if", "in", "module", "next", "not", "or", "redo", "rescue", "retry",
                "return", "self", "super", "then", "undef", "unless", "until", "when", "while", "yield",
                "require", "require_relative", "include", "extend", "attr_reader", "attr_writer", "attr_accessor",
                "private", "protected", "public", "raise", "puts", "print", "lambda", "proc",
            ],
            literals: ["true", "false", "nil"],
            highlightPascalCaseTypes: true);

        var subst = CommonModes.MakeSubstMode(@"#\{", @"\}", keywords, [CommonModes.CNumber]);

        return new SyntaxLanguage
        {
            Id = "ruby",
            DisplayName = "Ruby",
            Aliases = ["rb", "gemspec", "podspec", "thor", "irb"],
            Keywords = keywords,
            AutoDetectEnabled = false,
            Contains =
            [
                CommonModes.Shebang,
                CommonModes.HashComment,
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx("\""), End = CommonModes.Rx("\""), Contains = [CommonModes.BackslashEscape, subst] },
                CommonModes.MultilineAposString,
                new SyntaxMode { Scope = CodeTokenKind.EscapeSequence, Begin = CommonModes.Rx(@":[A-Za-z_]\w*[!?]?") },
                new SyntaxMode { Scope = CodeTokenKind.Attribute, Begin = CommonModes.Rx(@"@{1,2}[A-Za-z_]\w*") },
                CommonModes.CNumber,
                new SyntaxMode
                {
                    Begin = CommonModes.Rx(@"\b(def)\b([ \t]+)([A-Za-z_]\w*[!?=]?)"),
                    MultiScope = new Dictionary<int, CodeTokenKind> { [1] = CodeTokenKind.Keyword, [3] = CodeTokenKind.Function },
                },
            ],
        };
    }

    private static SyntaxLanguage CreateLua()
    {
        var keywords = new KeywordTable(
            keywords:
            [
                "and", "break", "do", "else", "elseif", "end", "for", "function", "goto", "if", "in", "local",
                "not", "or", "repeat", "return", "then", "until", "while",
            ],
            builtIns: ["assert", "collectgarbage", "dofile", "error", "getmetatable", "ipairs", "load", "next", "pairs", "pcall", "print", "rawequal", "rawget", "rawlen", "rawset", "require", "select", "setmetatable", "tonumber", "tostring", "type", "xpcall", "math", "string", "table", "os", "io", "coroutine"],
            literals: ["true", "false", "nil"]);

        return new SyntaxLanguage
        {
            Id = "lua",
            DisplayName = "Lua",
            Aliases = [],
            Keywords = keywords,
            AutoDetectEnabled = false,
            Contains =
            [
                CommonModes.Comment(@"--\[\[", @"\]\]"),
                CommonModes.Comment(@"--", @"$"),
                new SyntaxMode { Scope = CodeTokenKind.StringLiteral, Begin = CommonModes.Rx(@"\[\[") , End = CommonModes.Rx(@"\]\]") },
                CommonModes.QuoteString,
                CommonModes.AposString,
                CommonModes.CNumber,
            ],
        };
    }
}
