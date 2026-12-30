using System;
using System.Collections.Generic;
using System.Text;

namespace AukaiWindowsCore
{
    public enum SyntaxTokenKind
    {
        Plain,
        Keyword,
        String,
        Comment,
        Number,
        TypeOrIdentifier
    }

    public class SyntaxToken
    {
        public SyntaxTokenKind Kind { get; set; }
        public string Text { get; set; }

        public SyntaxToken(SyntaxTokenKind kind, string text)
        {
            Kind = kind;
            Text = text ?? string.Empty;
        }
    }

    public static class SyntaxHighlighter
    {
        private static readonly HashSet<string> CSharpKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "abstract", "as", "async", "await", "base", "bool", "break", "byte", "case", "catch", "char",
            "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else", "enum",
            "event", "explicit", "extern", "false", "finally", "float", "for", "foreach", "get", "if",
            "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace", "new",
            "null", "object", "operator", "out", "override", "params", "partial", "private", "protected",
            "public", "readonly", "record", "ref", "return", "sbyte", "sealed", "set", "short", "sizeof",
            "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint",
            "ulong", "ushort", "using", "var", "virtual", "void", "volatile", "where", "while", "yield"
        };

        private static readonly HashSet<string> JsTsKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "as", "async", "await", "boolean", "break", "case", "catch", "class", "const", "continue",
            "default", "delete", "do", "else", "enum", "export", "extends", "false", "finally", "for",
            "from", "function", "if", "implements", "import", "in", "instanceof", "interface", "let",
            "new", "null", "number", "of", "private", "protected", "public", "readonly", "return",
            "static", "string", "super", "switch", "this", "throw", "true", "try", "type", "typeof",
            "undefined", "var", "void", "while", "yield"
        };

        private static readonly HashSet<string> PythonKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "and", "as", "assert", "async", "await", "break", "class", "continue", "def", "del", "elif",
            "else", "except", "False", "finally", "for", "from", "global", "if", "import", "in", "is",
            "lambda", "None", "nonlocal", "not", "or", "pass", "raise", "return", "True", "try", "while",
            "with", "yield"
        };

        private static readonly HashSet<string> ShellKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "if", "then", "else", "elif", "fi", "for", "in", "do", "done", "while", "case", "esac",
            "function", "return", "exit", "export", "local", "echo", "set", "unset", "true", "false",
            "param", "foreach", "switch", "try", "catch", "finally", "throw", "write-host", "write-output"
        };

        private static readonly HashSet<string> SqlKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SELECT", "FROM", "WHERE", "INSERT", "INTO", "VALUES", "UPDATE", "SET", "DELETE", "CREATE",
            "TABLE", "DROP", "ALTER", "INDEX", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "ON", "AS",
            "AND", "OR", "NOT", "NULL", "IS", "IN", "EXISTS", "ORDER", "BY", "GROUP", "HAVING", "LIMIT",
            "DISTINCT", "UNION", "ALL", "CASE", "WHEN", "THEN", "ELSE", "END", "PRIMARY", "KEY", "TRUE", "FALSE"
        };

        private static readonly HashSet<string> JsonKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "true", "false", "null"
        };

        private static readonly HashSet<string> YamlKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "true", "false", "null", "yes", "no"
        };

        private enum LangFamily
        {
            Unknown,
            CSharp,
            JsTs,
            Python,
            Shell,
            Sql,
            Json,
            Yaml,
            Xml
        }

        private static LangFamily ResolveFamily(string language)
        {
            if (string.IsNullOrWhiteSpace(language)) return LangFamily.Unknown;
            switch (language.Trim().ToLowerInvariant())
            {
                case "cs":
                case "c#":
                case "csharp":
                case "java":
                case "c":
                case "cpp":
                case "c++":
                case "go":
                case "rust":
                case "rs":
                case "swift":
                case "kotlin":
                case "kt":
                    return LangFamily.CSharp;
                case "js":
                case "javascript":
                case "jsx":
                case "ts":
                case "typescript":
                case "tsx":
                    return LangFamily.JsTs;
                case "py":
                case "python":
                case "python3":
                    return LangFamily.Python;
                case "sh":
                case "bash":
                case "zsh":
                case "shell":
                case "ps1":
                case "powershell":
                case "pwsh":
                    return LangFamily.Shell;
                case "sql":
                case "postgres":
                case "postgresql":
                case "sqlite":
                case "mysql":
                    return LangFamily.Sql;
                case "json":
                case "jsonc":
                    return LangFamily.Json;
                case "yml":
                case "yaml":
                    return LangFamily.Yaml;
                case "xml":
                case "html":
                case "xaml":
                case "svg":
                    return LangFamily.Xml;
                default:
                    return LangFamily.Unknown;
            }
        }

        public static List<SyntaxToken> Tokenize(string code, string language)
        {
            var tokens = new List<SyntaxToken>();
            if (string.IsNullOrEmpty(code)) return tokens;

            var family = ResolveFamily(language);
            if (family == LangFamily.Unknown)
            {
                tokens.Add(new SyntaxToken(SyntaxTokenKind.Plain, code));
                return tokens;
            }

            if (family == LangFamily.Xml)
            {
                return TokenizeXml(code);
            }

            var keywords = GetKeywords(family);
            bool supportsSlashSlash = family == LangFamily.CSharp || family == LangFamily.JsTs || family == LangFamily.Json;
            bool supportsBlockComment = family == LangFamily.CSharp || family == LangFamily.JsTs || family == LangFamily.Sql;
            bool supportsHashComment = family == LangFamily.Python || family == LangFamily.Shell || family == LangFamily.Yaml;
            bool supportsDashComment = family == LangFamily.Sql;
            bool supportsBacktickStr = family == LangFamily.JsTs;
            bool highlightPascalTypes = family == LangFamily.CSharp || family == LangFamily.JsTs;

            var plain = new StringBuilder();
            Action flushPlain = delegate
            {
                if (plain.Length > 0)
                {
                    tokens.Add(new SyntaxToken(SyntaxTokenKind.Plain, plain.ToString()));
                    plain.Clear();
                }
            };

            int i = 0;
            while (i < code.Length)
            {
                char ch = code[i];

                // Single-line comments: //, #, --
                if ((supportsSlashSlash && ch == '/' && i + 1 < code.Length && code[i + 1] == '/')
                    || (supportsHashComment && ch == '#')
                    || (supportsDashComment && ch == '-' && i + 1 < code.Length && code[i + 1] == '-'))
                {
                    flushPlain();
                    int end = code.IndexOf('\n', i);
                    if (end < 0) end = code.Length;
                    tokens.Add(new SyntaxToken(SyntaxTokenKind.Comment, code.Substring(i, end - i)));
                    i = end;
                    continue;
                }

                // Block comments: /* ... */
                if (supportsBlockComment && ch == '/' && i + 1 < code.Length && code[i + 1] == '*')
                {
                    flushPlain();
                    int end = code.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    end = end < 0 ? code.Length : end + 2;
                    tokens.Add(new SyntaxToken(SyntaxTokenKind.Comment, code.Substring(i, end - i)));
                    i = end;
                    continue;
                }

                // Strings: "...", '...', `...`
                if (ch == '"' || ch == '\'' || (supportsBacktickStr && ch == '`'))
                {
                    flushPlain();
                    int end = i + 1;
                    while (end < code.Length)
                    {
                        if (code[end] == '\\' && end + 1 < code.Length)
                        {
                            end += 2;
                            continue;
                        }
                        if (code[end] == ch)
                        {
                            end++;
                            break;
                        }
                        if (code[end] == '\n' && ch != '`')
                        {
                            break;
                        }
                        end++;
                    }
                    var strText = code.Substring(i, end - i);
                    var kind = (family == LangFamily.Json && IsFollowedByColon(code, end))
                        ? SyntaxTokenKind.TypeOrIdentifier
                        : SyntaxTokenKind.String;
                    tokens.Add(new SyntaxToken(kind, strText));
                    i = end;
                    continue;
                }

                // Numbers
                if (char.IsDigit(ch) && (i == 0 || !char.IsLetterOrDigit(code[i - 1]) && code[i - 1] != '_'))
                {
                    flushPlain();
                    int end = i + 1;
                    if (ch == '0' && end < code.Length && (code[end] == 'x' || code[end] == 'X'))
                    {
                        end++;
                        while (end < code.Length && IsHexDigit(code[end])) end++;
                    }
                    else
                    {
                        bool seenDot = false;
                        while (end < code.Length)
                        {
                            if (char.IsDigit(code[end]) || code[end] == '_') end++;
                            else if (code[end] == '.' && !seenDot && end + 1 < code.Length && char.IsDigit(code[end + 1]))
                            {
                                seenDot = true;
                                end++;
                            }
                            else break;
                        }
                    }
                    tokens.Add(new SyntaxToken(SyntaxTokenKind.Number, code.Substring(i, end - i)));
                    i = end;
                    continue;
                }

                // Identifiers / Keywords / YAML keys
                if (char.IsLetter(ch) || ch == '_')
                {
                    int end = i + 1;
                    while (end < code.Length && (char.IsLetterOrDigit(code[end]) || code[end] == '_' || (family == LangFamily.Shell && code[end] == '-') || (family == LangFamily.Yaml && code[end] == '-')))
                    {
                        end++;
                    }
                    var word = code.Substring(i, end - i);
                    if (family == LangFamily.Yaml && IsFollowedByColon(code, end))
                    {
                        flushPlain();
                        tokens.Add(new SyntaxToken(SyntaxTokenKind.TypeOrIdentifier, word));
                    }
                    else if (keywords != null && keywords.Contains(word))
                    {
                        flushPlain();
                        tokens.Add(new SyntaxToken(SyntaxTokenKind.Keyword, word));
                    }
                    else if (highlightPascalTypes && word.Length >= 2 && char.IsUpper(word[0]) && HasLowerChar(word))
                    {
                        flushPlain();
                        tokens.Add(new SyntaxToken(SyntaxTokenKind.TypeOrIdentifier, word));
                    }
                    else
                    {
                        plain.Append(word);
                    }
                    i = end;
                    continue;
                }

                plain.Append(ch);
                i++;
            }

            flushPlain();
            return tokens;
        }

        private static List<SyntaxToken> TokenizeXml(string code)
        {
            var tokens = new List<SyntaxToken>();
            var plain = new StringBuilder();
            Action flushPlain = delegate
            {
                if (plain.Length > 0)
                {
                    tokens.Add(new SyntaxToken(SyntaxTokenKind.Plain, plain.ToString()));
                    plain.Clear();
                }
            };

            int i = 0;
            while (i < code.Length)
            {
                if (code[i] == '<' && i + 3 < code.Length && code[i + 1] == '!' && code[i + 2] == '-' && code[i + 3] == '-')
                {
                    flushPlain();
                    int end = code.IndexOf("-->", i + 4, StringComparison.Ordinal);
                    end = end < 0 ? code.Length : end + 3;
                    tokens.Add(new SyntaxToken(SyntaxTokenKind.Comment, code.Substring(i, end - i)));
                    i = end;
                    continue;
                }

                if (code[i] == '<')
                {
                    int endTag = code.IndexOf('>', i + 1);
                    if (endTag > i)
                    {
                        flushPlain();
                        TokenizeXmlTag(code.Substring(i, endTag - i + 1), tokens);
                        i = endTag + 1;
                        continue;
                    }
                }

                plain.Append(code[i]);
                i++;
            }

            flushPlain();
            return tokens;
        }

        private static void TokenizeXmlTag(string tag, List<SyntaxToken> tokens)
        {
            int i = 0;
            var buf = new StringBuilder();
            Action flushBuf = delegate
            {
                if (buf.Length > 0)
                {
                    tokens.Add(new SyntaxToken(SyntaxTokenKind.Plain, buf.ToString()));
                    buf.Clear();
                }
            };

            // Leading '<' or '</' or '<?'
            buf.Append(tag[i++]);
            if (i < tag.Length && (tag[i] == '/' || tag[i] == '?' || tag[i] == '!')) buf.Append(tag[i++]);
            flushBuf();

            // Tag name
            int nameStart = i;
            while (i < tag.Length && !char.IsWhiteSpace(tag[i]) && tag[i] != '>' && tag[i] != '/') i++;
            if (i > nameStart)
            {
                tokens.Add(new SyntaxToken(SyntaxTokenKind.Keyword, tag.Substring(nameStart, i - nameStart)));
            }

            // Attributes and values
            while (i < tag.Length)
            {
                char ch = tag[i];
                if (ch == '"' || ch == '\'')
                {
                    flushBuf();
                    int end = i + 1;
                    while (end < tag.Length && tag[end] != ch) end++;
                    if (end < tag.Length) end++;
                    tokens.Add(new SyntaxToken(SyntaxTokenKind.String, tag.Substring(i, end - i)));
                    i = end;
                    continue;
                }
                if (char.IsLetter(ch) || ch == '_')
                {
                    flushBuf();
                    int start = i;
                    while (i < tag.Length && (char.IsLetterOrDigit(tag[i]) || tag[i] == ':' || tag[i] == '-' || tag[i] == '_' || tag[i] == '.')) i++;
                    tokens.Add(new SyntaxToken(SyntaxTokenKind.TypeOrIdentifier, tag.Substring(start, i - start)));
                    continue;
                }
                buf.Append(ch);
                i++;
            }
            flushBuf();
        }

        private static HashSet<string> GetKeywords(LangFamily family)
        {
            switch (family)
            {
                case LangFamily.CSharp: return CSharpKeywords;
                case LangFamily.JsTs: return JsTsKeywords;
                case LangFamily.Python: return PythonKeywords;
                case LangFamily.Shell: return ShellKeywords;
                case LangFamily.Sql: return SqlKeywords;
                case LangFamily.Json: return JsonKeywords;
                case LangFamily.Yaml: return YamlKeywords;
                default: return null;
            }
        }

        private static bool IsFollowedByColon(string code, int index)
        {
            int pos = index;
            while (pos < code.Length && (code[pos] == ' ' || code[pos] == '\t')) pos++;
            return pos < code.Length && code[pos] == ':';
        }

        private static bool IsHexDigit(char ch)
        {
            return char.IsDigit(ch) || (ch >= 'a' && ch <= 'f') || (ch >= 'A' && ch <= 'F');
        }

        private static bool HasLowerChar(string word)
        {
            for (int i = 1; i < word.Length; i++)
            {
                if (char.IsLower(word[i])) return true;
            }
            return false;
        }
    }
}
