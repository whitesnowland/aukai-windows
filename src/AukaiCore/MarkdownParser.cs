using System;
using System.Collections.Generic;
using System.Text;

namespace AukaiWindowsCore
{
    public enum MarkdownBlockKind
    {
        Paragraph,
        Heading,
        BulletItem,
        NumberedItem,
        CodeBlock,
        Blockquote,
        HorizontalRule,
        Table,
        ChecklistItem
    }

    public enum MarkdownInlineKind
    {
        Plain,
        Bold,
        Italic,
        Code,
        BoldItalic,
        Strikethrough,
        WebLink,
        FileReference
    }

    public enum MarkdownTableAlignment
    {
        Left,
        Center,
        Right
    }

    public class MarkdownInlineSpan
    {
        public MarkdownInlineKind Kind { get; set; }
        public string Text { get; set; }
        public string Url { get; set; }
        public string FileTarget { get; set; }
        public int? StartLine { get; set; }
        public int? EndLine { get; set; }

        public MarkdownInlineSpan(MarkdownInlineKind kind, string text, string url = null)
        {
            Kind = kind;
            Text = text ?? string.Empty;
            Url = url;
        }
    }

    public class MarkdownBlock
    {
        public MarkdownBlockKind Kind { get; set; }
        public int Level { get; set; }
        public int IndentLevel { get; set; }
        public string NumberLabel { get; set; }
        public bool IsChecked { get; set; }
        public string Language { get; set; }
        public string RawText { get; set; }
        public List<MarkdownInlineSpan> Inlines { get; set; }
        public List<List<MarkdownInlineSpan>> TableHeaders { get; set; }
        public List<List<List<MarkdownInlineSpan>>> TableRows { get; set; }
        public List<MarkdownTableAlignment> TableAlignments { get; set; }

        public MarkdownBlock(MarkdownBlockKind kind, string rawText, int level = 0)
        {
            Kind = kind;
            RawText = rawText ?? string.Empty;
            Level = level;
            Inlines = new List<MarkdownInlineSpan>();
        }
    }

    public static class MarkdownParser
    {
        private static string UnwrapAngleBrackets(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var trimmed = raw.Trim();
            if (trimmed.Length >= 2 && trimmed[0] == '<' && trimmed[trimmed.Length - 1] == '>')
            {
                trimmed = trimmed.Substring(1, trimmed.Length - 2).Trim();
            }
            return trimmed;
        }

        private static bool HasControlChars(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            for (int i = 0; i < value.Length; i++)
            {
                if (char.IsControl(value[i])) return true;
            }
            return false;
        }

        public static bool IsSafeWebUrl(string url)
        {
            var trimmed = UnwrapAngleBrackets(url);
            if (string.IsNullOrWhiteSpace(trimmed)) return false;
            for (int i = 0; i < trimmed.Length; i++)
            {
                if (char.IsControl(trimmed[i]) || char.IsWhiteSpace(trimmed[i])) return false;
            }
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)) return false;
            return string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        }

        public static bool ParseInternalFileTarget(string rawTarget, out string cleanTarget, out int? startLine, out int? endLine)
        {
            cleanTarget = null;
            startLine = null;
            endLine = null;
            if (string.IsNullOrWhiteSpace(rawTarget) || HasControlChars(rawTarget)) return false;

            var trimmed = UnwrapAngleBrackets(rawTarget);
            if (string.IsNullOrWhiteSpace(trimmed) || trimmed.StartsWith("#")) return false;

            int hashIdx = trimmed.LastIndexOf('#');
            if (hashIdx > 0)
            {
                var fragment = trimmed.Substring(hashIdx + 1).Trim();
                if (TryParseLineFragment(fragment, out var s, out var e))
                {
                    startLine = s;
                    endLine = e;
                }
                trimmed = trimmed.Substring(0, hashIdx).Trim();
            }

            if (string.IsNullOrWhiteSpace(trimmed)) return false;
            cleanTarget = trimmed;
            return true;
        }

        public static string ResolveRelativeFileTarget(string currentDocumentPath, string rawTarget)
        {
            if (string.IsNullOrWhiteSpace(rawTarget)) return rawTarget;
            var target = rawTarget.Trim();
            if (target.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                || target.StartsWith("/")
                || target.StartsWith("\\"))
            {
                return target;
            }
            if (target.Length > 2 && char.IsLetter(target[0]) && target[1] == ':' && (target[2] == '/' || target[2] == '\\'))
            {
                return target;
            }
            if (string.IsNullOrWhiteSpace(currentDocumentPath)) return target;

            var normalizedCurrent = currentDocumentPath.Replace('\\', '/');
            int lastSlash = normalizedCurrent.LastIndexOf('/');
            if (lastSlash <= 0) return target;

            var baseDir = normalizedCurrent.Substring(0, lastSlash);
            var combined = (baseDir + "/" + target.Replace('\\', '/')).Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            var stack = new List<string>();
            foreach (var seg in combined)
            {
                if (seg == ".") continue;
                if (seg == "..")
                {
                    if (stack.Count > 0 && stack[stack.Count - 1] != "..")
                    {
                        stack.RemoveAt(stack.Count - 1);
                    }
                    else
                    {
                        stack.Add("..");
                    }
                }
                else
                {
                    stack.Add(seg);
                }
            }
            return string.Join("/", stack);
        }

        private static bool TryParseLineFragment(string fragment, out int startLine, out int endLine)
        {
            startLine = 0;
            endLine = 0;
            if (string.IsNullOrWhiteSpace(fragment)) return false;

            var f = fragment.Trim();
            if (f[0] != 'L' && f[0] != 'l') return false;

            int dashIdx = f.IndexOf('-');
            if (dashIdx < 0)
            {
                if (int.TryParse(f.Substring(1), out var single) && single >= 1)
                {
                    startLine = single;
                    endLine = single;
                    return true;
                }
                return false;
            }

            var left = f.Substring(1, dashIdx - 1);
            var right = f.Substring(dashIdx + 1);
            if (right.Length > 0 && (right[0] == 'L' || right[0] == 'l'))
            {
                right = right.Substring(1);
            }

            if (int.TryParse(left, out var s) && s >= 1 && int.TryParse(right, out var e) && e >= 1)
            {
                if (e < s)
                {
                    var tmp = s;
                    s = e;
                    e = tmp;
                }
                startLine = s;
                endLine = e;
                return true;
            }

            return false;
        }

        private static bool IsInternalFileReference(string target)
        {
            if (string.IsNullOrWhiteSpace(target) || HasControlChars(target)) return false;
            var trimmed = UnwrapAngleBrackets(target);
            if (string.IsNullOrWhiteSpace(trimmed) || trimmed.StartsWith("#")) return false;
            if (trimmed.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return true;

            // Check if target starts with an explicit URI scheme (e.g., javascript:, data:, cmd:, mailto:)
            int colonIdx = trimmed.IndexOf(':');
            if (colonIdx > 0)
            {
                // Windows drive letter path like C:\foo or C:/foo
                if (colonIdx == 1 && char.IsLetter(trimmed[0]) && trimmed.Length > 2 && (trimmed[2] == '\\' || trimmed[2] == '/'))
                {
                    return true;
                }

                bool looksLikeScheme = char.IsLetter(trimmed[0]);
                for (int i = 1; i < colonIdx && looksLikeScheme; i++)
                {
                    char ch = trimmed[i];
                    if (!char.IsLetterOrDigit(ch) && ch != '+' && ch != '-' && ch != '.')
                    {
                        looksLikeScheme = false;
                    }
                }
                if (looksLikeScheme)
                {
                    return false;
                }
            }

            // Relative path or bare filename (e.g., soul.md, ./docs/spec.md, /home/aukai/memory.md)
            return true;
        }

        public static List<MarkdownBlock> ParseBlocks(string markdown)
        {
            var blocks = new List<MarkdownBlock>();
            if (string.IsNullOrEmpty(markdown))
            {
                return blocks;
            }

            var lines = markdown.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            var inCode = false;
            char codeFenceChar = '`';
            int codeFenceLen = 3;
            string codeLang = string.Empty;
            var codeLines = new List<string>();
            var paraBuffer = new StringBuilder();
            var quoteLines = new List<string>();

            Action flushParagraph = delegate
            {
                if (paraBuffer.Length > 0)
                {
                    var text = paraBuffer.ToString().Trim();
                    paraBuffer.Clear();
                    if (!string.IsNullOrEmpty(text))
                    {
                        var block = new MarkdownBlock(MarkdownBlockKind.Paragraph, text);
                        block.Inlines = ParseInlines(text);
                        blocks.Add(block);
                    }
                }
            };

            Action flushQuote = delegate
            {
                if (quoteLines.Count > 0)
                {
                    var text = string.Join("\n", quoteLines).Trim();
                    quoteLines.Clear();
                    if (!string.IsNullOrEmpty(text))
                    {
                        var block = new MarkdownBlock(MarkdownBlockKind.Blockquote, text);
                        block.Inlines = ParseInlines(text);
                        blocks.Add(block);
                    }
                }
            };

            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var trimmed = line.TrimStart();

                if (inCode)
                {
                    if (IsClosingFence(trimmed, codeFenceChar, codeFenceLen))
                    {
                        var cb = new MarkdownBlock(MarkdownBlockKind.CodeBlock, string.Join("\n", codeLines))
                        {
                            Language = codeLang
                        };
                        blocks.Add(cb);
                        codeLines.Clear();
                        codeLang = string.Empty;
                        inCode = false;
                    }
                    else
                    {
                        codeLines.Add(line);
                    }
                    continue;
                }

                if (TryParseOpeningFence(trimmed, out var fenceChar, out var fenceLen, out var lang))
                {
                    flushParagraph();
                    flushQuote();
                    inCode = true;
                    codeFenceChar = fenceChar;
                    codeFenceLen = fenceLen;
                    codeLang = lang;
                    codeLines.Clear();
                    continue;
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    flushParagraph();
                    flushQuote();
                    continue;
                }

                // Blockquote (> ...)
                if (trimmed.StartsWith(">"))
                {
                    flushParagraph();
                    var qText = trimmed.Length > 1 && trimmed[1] == ' '
                        ? trimmed.Substring(2)
                        : trimmed.Substring(1);
                    quoteLines.Add(qText.TrimEnd());
                    continue;
                }
                else
                {
                    flushQuote();
                }

                // Horizontal rule (---, ***, ___)
                if (IsHorizontalRule(trimmed))
                {
                    flushParagraph();
                    blocks.Add(new MarkdownBlock(MarkdownBlockKind.HorizontalRule, string.Empty));
                    continue;
                }

                // Headings (# .. ######)
                if (trimmed.StartsWith("#"))
                {
                    int hashes = 0;
                    while (hashes < trimmed.Length && hashes < 6 && trimmed[hashes] == '#')
                    {
                        hashes++;
                    }
                    if (hashes < trimmed.Length && trimmed[hashes] == ' ')
                    {
                        flushParagraph();
                        var headingText = trimmed.Substring(hashes + 1).Trim();
                        var block = new MarkdownBlock(MarkdownBlockKind.Heading, headingText, hashes);
                        block.Inlines = ParseInlines(headingText);
                        blocks.Add(block);
                        continue;
                    }
                }

                // Markdown table (header line + valid separator line)
                if (i + 1 < lines.Length
                    && line.Contains("|")
                    && TryParseTableSeparator(lines[i + 1], out var alignments))
                {
                    var headerCells = SplitTableCells(line);
                    if (headerCells.Count > 0 && headerCells.Count == alignments.Count)
                    {
                        flushParagraph();
                        var tableBlock = new MarkdownBlock(MarkdownBlockKind.Table, string.Empty)
                        {
                            TableHeaders = new List<List<MarkdownInlineSpan>>(),
                            TableRows = new List<List<List<MarkdownInlineSpan>>>(),
                            TableAlignments = alignments
                        };
                        for (int c = 0; c < headerCells.Count; c++)
                        {
                            tableBlock.TableHeaders.Add(ParseInlines(headerCells[c]));
                        }

                        int colCount = headerCells.Count;
                        i += 2; // Skip header + separator
                        while (i < lines.Length)
                        {
                            var rowLine = lines[i];
                            var rowTrimmed = rowLine.TrimStart();
                            if (string.IsNullOrWhiteSpace(rowLine)
                                || !rowLine.Contains("|")
                                || rowTrimmed.StartsWith("#")
                                || rowTrimmed.StartsWith(">")
                                || TryParseOpeningFence(rowTrimmed, out _, out _, out _))
                            {
                                i--;
                                break;
                            }

                            var rawRowCells = SplitTableCells(rowLine);
                            var parsedRow = new List<List<MarkdownInlineSpan>>();
                            for (int c = 0; c < colCount; c++)
                            {
                                var cellText = c < rawRowCells.Count ? rawRowCells[c] : string.Empty;
                                parsedRow.Add(ParseInlines(cellText));
                            }
                            tableBlock.TableRows.Add(parsedRow);
                            i++;
                        }
                        if (i >= lines.Length) i = lines.Length - 1;

                        blocks.Add(tableBlock);
                        continue;
                    }
                }

                int indentLevel = ComputeIndentLevel(line);

                // Checklist item: - [ ] / - [x] / * [X] / + [ ]
                if (TryParseChecklistItem(trimmed, out var isChecked, out var checkText))
                {
                    flushParagraph();
                    var block = new MarkdownBlock(MarkdownBlockKind.ChecklistItem, checkText)
                    {
                        IndentLevel = indentLevel,
                        IsChecked = isChecked,
                        Inlines = ParseInlines(checkText)
                    };
                    blocks.Add(block);
                    continue;
                }

                // Bullet item: - / * / +
                if ((trimmed.StartsWith("- ") || trimmed.StartsWith("* ") || trimmed.StartsWith("+ ")) && trimmed.Length > 2)
                {
                    flushParagraph();
                    var itemText = trimmed.Substring(2).Trim();
                    var block = new MarkdownBlock(MarkdownBlockKind.BulletItem, itemText)
                    {
                        IndentLevel = indentLevel,
                        Inlines = ParseInlines(itemText)
                    };
                    blocks.Add(block);
                    continue;
                }

                // Numbered item: 1. / 12.
                int dotIndex = trimmed.IndexOf(". ", StringComparison.Ordinal);
                if (dotIndex > 0 && dotIndex <= 4 && IsAllDigits(trimmed.Substring(0, dotIndex)))
                {
                    flushParagraph();
                    var numPrefix = trimmed.Substring(0, dotIndex) + ".";
                    var itemText = trimmed.Substring(dotIndex + 2).Trim();
                    var block = new MarkdownBlock(MarkdownBlockKind.NumberedItem, itemText)
                    {
                        IndentLevel = indentLevel,
                        NumberLabel = numPrefix,
                        Inlines = ParseInlines(itemText)
                    };
                    blocks.Add(block);
                    continue;
                }

                if (paraBuffer.Length > 0)
                {
                    paraBuffer.Append(' ');
                }
                paraBuffer.Append(trimmed);
            }

            if (inCode)
            {
                var cb = new MarkdownBlock(MarkdownBlockKind.CodeBlock, string.Join("\n", codeLines))
                {
                    Language = codeLang
                };
                blocks.Add(cb);
            }
            flushQuote();
            flushParagraph();

            return blocks;
        }

        public static List<MarkdownInlineSpan> ParseInlines(string text)
        {
            var spans = new List<MarkdownInlineSpan>();
            if (string.IsNullOrEmpty(text))
            {
                return spans;
            }

            var plain = new StringBuilder();
            Action flushPlain = delegate
            {
                if (plain.Length > 0)
                {
                    spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.Plain, plain.ToString()));
                    plain.Clear();
                }
            };

            int i = 0;
            while (i < text.Length)
            {
                // 1. Inline code (`...` or ``...``)
                if (text[i] == '`')
                {
                    int tickCount = 1;
                    while (i + tickCount < text.Length && text[i + tickCount] == '`') tickCount++;
                    var delimiter = new string('`', tickCount);
                    int end = text.IndexOf(delimiter, i + tickCount, StringComparison.Ordinal);
                    if (end > i + tickCount)
                    {
                        flushPlain();
                        var codeText = text.Substring(i + tickCount, end - (i + tickCount));
                        if (tickCount > 1 && codeText.Length >= 2 && codeText[0] == ' ' && codeText[codeText.Length - 1] == ' ')
                        {
                            codeText = codeText.Substring(1, codeText.Length - 2);
                        }
                        spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.Code, codeText));
                        i = end + tickCount;
                        continue;
                    }
                }

                // 2. Markdown link [label](target)
                if (text[i] == '[')
                {
                    if (TryParseMarkdownLink(text, i, out var label, out var target, out var nextIndex))
                    {
                        flushPlain();
                        if (IsSafeWebUrl(target))
                        {
                            spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.WebLink, label, UnwrapAngleBrackets(target)));
                        }
                        else if (IsInternalFileReference(target))
                        {
                            var fileSpan = new MarkdownInlineSpan(MarkdownInlineKind.FileReference, label);
                            if (ParseInternalFileTarget(target, out var cleanTarget, out var startLine, out var endLine))
                            {
                                fileSpan.FileTarget = cleanTarget;
                                fileSpan.StartLine = startLine;
                                fileSpan.EndLine = endLine;
                            }
                            spans.Add(fileSpan);
                        }
                        else
                        {
                            // Unsafe schemes (javascript:, data:, cmd:, etc.) stay completely inert
                            spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.Plain, label));
                        }
                        i = nextIndex;
                        continue;
                    }
                }

                // 3. Bare http:// or https:// URL
                if ((text[i] == 'h' || text[i] == 'H')
                    && (i == 0 || char.IsWhiteSpace(text[i - 1]) || text[i - 1] == '(' || text[i - 1] == '[' || text[i - 1] == '<'))
                {
                    if (TryParseBareWebUrl(text, i, out var rawUrl, out var nextIndex))
                    {
                        flushPlain();
                        spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.WebLink, rawUrl, rawUrl));
                        i = nextIndex;
                        continue;
                    }
                }

                // 4. Bold + Italic (***text***)
                if (i + 2 < text.Length && text[i] == '*' && text[i + 1] == '*' && text[i + 2] == '*')
                {
                    int end = text.IndexOf("***", i + 3, StringComparison.Ordinal);
                    if (end > i + 3)
                    {
                        flushPlain();
                        spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.BoldItalic, text.Substring(i + 3, end - (i + 3))));
                        i = end + 3;
                        continue;
                    }
                }

                // 5. Bold (**text** or __text__)
                if (i + 1 < text.Length && text[i] == '*' && text[i + 1] == '*')
                {
                    int end = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                    if (end > i + 2)
                    {
                        flushPlain();
                        spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.Bold, text.Substring(i + 2, end - (i + 2))));
                        i = end + 2;
                        continue;
                    }
                }

                if (i + 1 < text.Length && text[i] == '_' && text[i + 1] == '_'
                    && (i == 0 || !char.IsLetterOrDigit(text[i - 1])))
                {
                    int end = text.IndexOf("__", i + 2, StringComparison.Ordinal);
                    if (end > i + 2 && (end + 2 >= text.Length || !char.IsLetterOrDigit(text[end + 2])))
                    {
                        flushPlain();
                        spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.Bold, text.Substring(i + 2, end - (i + 2))));
                        i = end + 2;
                        continue;
                    }
                }

                // 6. Strikethrough (~~text~~)
                if (i + 1 < text.Length && text[i] == '~' && text[i + 1] == '~')
                {
                    int end = text.IndexOf("~~", i + 2, StringComparison.Ordinal);
                    if (end > i + 2)
                    {
                        flushPlain();
                        spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.Strikethrough, text.Substring(i + 2, end - (i + 2))));
                        i = end + 2;
                        continue;
                    }
                }

                // 7. Italic (*text* or word-boundary _text_)
                if (text[i] == '*' && (i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1])))
                {
                    int end = text.IndexOf('*', i + 1);
                    if (end > i + 1 && !char.IsWhiteSpace(text[end - 1]))
                    {
                        flushPlain();
                        spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.Italic, text.Substring(i + 1, end - (i + 1))));
                        i = end + 1;
                        continue;
                    }
                }

                if (text[i] == '_'
                    && (i == 0 || !char.IsLetterOrDigit(text[i - 1]))
                    && (i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1])))
                {
                    int end = text.IndexOf('_', i + 1);
                    if (end > i + 1
                        && !char.IsWhiteSpace(text[end - 1])
                        && (end + 1 >= text.Length || !char.IsLetterOrDigit(text[end + 1])))
                    {
                        flushPlain();
                        spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.Italic, text.Substring(i + 1, end - (i + 1))));
                        i = end + 1;
                        continue;
                    }
                }

                plain.Append(text[i]);
                i++;
            }

            flushPlain();
            return spans;
        }

        private static bool TryParseOpeningFence(string trimmed, out char fenceChar, out int fenceLen, out string language)
        {
            fenceChar = '\0';
            fenceLen = 0;
            language = string.Empty;
            if (string.IsNullOrEmpty(trimmed) || (trimmed[0] != '`' && trimmed[0] != '~'))
            {
                return false;
            }

            char ch = trimmed[0];
            int count = 0;
            while (count < trimmed.Length && trimmed[count] == ch) count++;
            if (count < 3) return false;

            var rest = trimmed.Substring(count).Trim();
            if (ch == '`' && rest.IndexOf('`') >= 0) return false;

            fenceChar = ch;
            fenceLen = count;
            var spaceIdx = rest.IndexOfAny(new[] { ' ', '\t' });
            language = spaceIdx > 0 ? rest.Substring(0, spaceIdx) : rest;
            return true;
        }

        private static bool IsClosingFence(string trimmed, char fenceChar, int minLen)
        {
            if (string.IsNullOrEmpty(trimmed) || trimmed[0] != fenceChar) return false;
            int count = 0;
            while (count < trimmed.Length && trimmed[count] == fenceChar) count++;
            if (count < minLen) return false;
            return string.IsNullOrWhiteSpace(trimmed.Substring(count));
        }

        private static bool IsHorizontalRule(string trimmed)
        {
            if (trimmed.Length < 3) return false;
            char ch = trimmed[0];
            if (ch != '-' && ch != '*' && ch != '_') return false;
            int count = 0;
            for (int i = 0; i < trimmed.Length; i++)
            {
                if (trimmed[i] == ch) count++;
                else if (!char.IsWhiteSpace(trimmed[i])) return false;
            }
            return count >= 3;
        }

        private static int ComputeIndentLevel(string line)
        {
            int spaces = 0;
            for (int i = 0; i < line.Length; i++)
            {
                if (line[i] == ' ') spaces++;
                else if (line[i] == '\t') spaces += 2;
                else break;
            }
            return Math.Min(4, spaces / 2);
        }

        private static bool TryParseChecklistItem(string trimmed, out bool isChecked, out string text)
        {
            isChecked = false;
            text = string.Empty;
            if (trimmed.Length < 6) return false;
            if (trimmed[0] != '-' && trimmed[0] != '*' && trimmed[0] != '+') return false;
            if (trimmed[1] != ' ' || trimmed[2] != '[' || trimmed[4] != ']' || trimmed[5] != ' ') return false;

            char mark = trimmed[3];
            if (mark != ' ' && mark != 'x' && mark != 'X') return false;

            isChecked = mark == 'x' || mark == 'X';
            text = trimmed.Substring(6).Trim();
            return text.Length > 0;
        }

        private static List<string> SplitTableCells(string line)
        {
            var cells = new List<string>();
            if (string.IsNullOrWhiteSpace(line)) return cells;

            var s = line.Trim();
            if (s.StartsWith("|")) s = s.Substring(1);
            if (s.EndsWith("|") && !s.EndsWith("\\|")) s = s.Substring(0, s.Length - 1);

            var current = new StringBuilder();
            bool inCode = false;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == '\\' && i + 1 < s.Length && s[i + 1] == '|')
                {
                    current.Append('|');
                    i++;
                    continue;
                }
                if (ch == '`')
                {
                    inCode = !inCode;
                    current.Append(ch);
                    continue;
                }
                if (ch == '|' && !inCode)
                {
                    cells.Add(current.ToString().Trim());
                    current.Clear();
                    continue;
                }
                current.Append(ch);
            }
            cells.Add(current.ToString().Trim());
            return cells;
        }

        private static bool TryParseTableSeparator(string line, out List<MarkdownTableAlignment> alignments)
        {
            alignments = null;
            if (string.IsNullOrWhiteSpace(line) || !line.Contains("|")) return false;

            var cells = SplitTableCells(line);
            if (cells.Count == 0) return false;

            var parsed = new List<MarkdownTableAlignment>();
            for (int i = 0; i < cells.Count; i++)
            {
                var c = cells[i].Trim();
                if (c.Length < 1) return false;

                bool leftColon = c.StartsWith(":");
                bool rightColon = c.EndsWith(":");
                var core = c.Trim(':');
                if (core.Length < 1) return false;
                for (int k = 0; k < core.Length; k++)
                {
                    if (core[k] != '-') return false;
                }

                if (leftColon && rightColon) parsed.Add(MarkdownTableAlignment.Center);
                else if (rightColon) parsed.Add(MarkdownTableAlignment.Right);
                else parsed.Add(MarkdownTableAlignment.Left);
            }

            alignments = parsed;
            return true;
        }

        private static bool TryParseMarkdownLink(string text, int start, out string label, out string target, out int nextIndex)
        {
            label = null;
            target = null;
            nextIndex = start;

            int closeBracket = text.IndexOf(']', start + 1);
            if (closeBracket <= start + 1 || closeBracket + 1 >= text.Length || text[closeBracket + 1] != '(')
            {
                return false;
            }

            // Support balanced parentheses inside URLs (e.g. Wikipedia links)
            int depth = 1;
            int pos = closeBracket + 2;
            while (pos < text.Length && depth > 0)
            {
                if (text[pos] == '(') depth++;
                else if (text[pos] == ')') depth--;
                pos++;
            }

            if (depth != 0) return false;

            int closeParen = pos - 1;
            if (closeParen <= closeBracket + 2) return false;

            label = text.Substring(start + 1, closeBracket - start - 1);
            target = text.Substring(closeBracket + 2, closeParen - (closeBracket + 2)).Trim();
            nextIndex = closeParen + 1;
            return !string.IsNullOrEmpty(label) && !string.IsNullOrEmpty(target);
        }

        private static bool TryParseBareWebUrl(string text, int start, out string url, out int nextIndex)
        {
            url = null;
            nextIndex = start;

            bool startsHttp = string.Compare(text, start, "http://", 0, 7, StringComparison.OrdinalIgnoreCase) == 0;
            bool startsHttps = string.Compare(text, start, "https://", 0, 8, StringComparison.OrdinalIgnoreCase) == 0;
            if (!startsHttp && !startsHttps) return false;

            int end = start;
            while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] != '<' && text[end] != '>' && text[end] != '"')
            {
                end++;
            }

            var candidate = text.Substring(start, end - start);
            while (candidate.Length > 0)
            {
                char last = candidate[candidate.Length - 1];
                if (last == '.' || last == ',' || last == ';' || last == ':' || last == '!' || last == '?' || last == ']')
                {
                    candidate = candidate.Substring(0, candidate.Length - 1);
                }
                else if (last == ')' && CountChar(candidate, ')') > CountChar(candidate, '('))
                {
                    candidate = candidate.Substring(0, candidate.Length - 1);
                }
                else
                {
                    break;
                }
            }

            if (!IsSafeWebUrl(candidate)) return false;

            url = candidate;
            nextIndex = start + candidate.Length;
            return true;
        }

        private static int CountChar(string value, char target)
        {
            int count = 0;
            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] == target) count++;
            }
            return count;
        }

        private static bool IsAllDigits(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            for (int i = 0; i < value.Length; i++)
            {
                if (!char.IsDigit(value[i])) return false;
            }
            return true;
        }
    }
}
