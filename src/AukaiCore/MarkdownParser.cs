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
        CodeBlock
    }

    public enum MarkdownInlineKind
    {
        Plain,
        Bold,
        Italic,
        Code
    }

    public class MarkdownInlineSpan
    {
        public MarkdownInlineKind Kind { get; set; }
        public string Text { get; set; }

        public MarkdownInlineSpan(MarkdownInlineKind kind, string text)
        {
            Kind = kind;
            Text = text ?? string.Empty;
        }
    }

    public class MarkdownBlock
    {
        public MarkdownBlockKind Kind { get; set; }
        public int Level { get; set; }
        public string RawText { get; set; }
        public List<MarkdownInlineSpan> Inlines { get; set; }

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
        public static List<MarkdownBlock> ParseBlocks(string markdown)
        {
            var blocks = new List<MarkdownBlock>();
            if (string.IsNullOrEmpty(markdown))
            {
                return blocks;
            }

            var lines = markdown.Replace("\r\n", "\n").Split('\n');
            var inCode = false;
            var codeBuffer = new StringBuilder();
            var paraBuffer = new StringBuilder();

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

            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var trimmed = line.TrimStart();

                if (trimmed.StartsWith("```"))
                {
                    if (!inCode)
                    {
                        flushParagraph();
                        inCode = true;
                        codeBuffer.Clear();
                    }
                    else
                    {
                        blocks.Add(new MarkdownBlock(MarkdownBlockKind.CodeBlock, codeBuffer.ToString().TrimEnd('\n')));
                        codeBuffer.Clear();
                        inCode = false;
                    }
                    continue;
                }

                if (inCode)
                {
                    codeBuffer.AppendLine(line);
                    continue;
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    flushParagraph();
                    continue;
                }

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

                if ((trimmed.StartsWith("- ") || trimmed.StartsWith("* ")) && trimmed.Length > 2)
                {
                    flushParagraph();
                    var itemText = trimmed.Substring(2).Trim();
                    var block = new MarkdownBlock(MarkdownBlockKind.BulletItem, itemText);
                    block.Inlines = ParseInlines(itemText);
                    blocks.Add(block);
                    continue;
                }

                int dotIndex = trimmed.IndexOf(". ");
                if (dotIndex > 0 && dotIndex <= 3 && IsAllDigits(trimmed.Substring(0, dotIndex)))
                {
                    flushParagraph();
                    var itemText = trimmed.Substring(dotIndex + 2).Trim();
                    var block = new MarkdownBlock(MarkdownBlockKind.NumberedItem, itemText);
                    block.Inlines = ParseInlines(itemText);
                    blocks.Add(block);
                    continue;
                }

                if (paraBuffer.Length > 0)
                {
                    paraBuffer.Append(' ');
                }
                paraBuffer.Append(trimmed);
            }

            if (inCode && codeBuffer.Length > 0)
            {
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.CodeBlock, codeBuffer.ToString().TrimEnd('\n')));
            }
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
                if (text[i] == '[')
                {
                    int closeBracket = text.IndexOf(']', i + 1);
                    if (closeBracket > i + 1 && closeBracket + 1 < text.Length && text[closeBracket + 1] == '(')
                    {
                        int closeParen = text.IndexOf(')', closeBracket + 2);
                        if (closeParen > closeBracket + 2)
                        {
                            flushPlain();
                            var label = text.Substring(i + 1, closeBracket - i - 1);
                            spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.Code, label));
                            i = closeParen + 1;
                            continue;
                        }
                    }
                }

                if (text[i] == '`')
                {
                    int end = text.IndexOf('`', i + 1);
                    if (end > i + 1)
                    {
                        flushPlain();
                        spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.Code, text.Substring(i + 1, end - i - 1)));
                        i = end + 1;
                        continue;
                    }
                }

                if (i + 1 < text.Length && text[i] == '*' && text[i + 1] == '*')
                {
                    int end = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                    if (end > i + 2)
                    {
                        flushPlain();
                        spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.Bold, text.Substring(i + 2, end - i - 2)));
                        i = end + 2;
                        continue;
                    }
                }

                if (text[i] == '*')
                {
                    int end = text.IndexOf('*', i + 1);
                    if (end > i + 1)
                    {
                        flushPlain();
                        spans.Add(new MarkdownInlineSpan(MarkdownInlineKind.Italic, text.Substring(i + 1, end - i - 1)));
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
