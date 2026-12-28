using System.Collections.Generic;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using AukaiWindowsCore;

namespace AukaiWindowsApp
{
    public static class MarkdownRichTextRenderer
    {
        private static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Text, Segoe UI");
        private static readonly FontFamily MonoFont = new FontFamily("Cascadia Mono, Cascadia Code, Consolas");

        private static readonly Brush DarkCodeBg = new SolidColorBrush(Color.FromArgb(0xCC, 0x14, 0x17, 0x1D));
        private static readonly Brush DarkCodeBorder = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
        private static readonly Brush DarkInlineCodeFg = new SolidColorBrush(Color.FromArgb(0xFF, 0x93, 0xC5, 0xFD));
        private static readonly Brush DarkTextFg = new SolidColorBrush(Color.FromArgb(0xFF, 0xE8, 0xEC, 0xF4));

        private static readonly Brush LightCodeBg = new SolidColorBrush(Color.FromArgb(0xFF, 0xF4, 0xF6, 0xF9));
        private static readonly Brush LightCodeBorder = new SolidColorBrush(Color.FromArgb(0x1E, 0x00, 0x00, 0x00));
        private static readonly Brush LightInlineCodeFg = new SolidColorBrush(Color.FromArgb(0xFF, 0x1D, 0x4E, 0xD8));
        private static readonly Brush LightTextFg = new SolidColorBrush(Color.FromArgb(0xFF, 0x18, 0x1C, 0x24));

        public static UIElement Render(string markdown, bool isDark)
        {
            var codeBg = isDark ? DarkCodeBg : LightCodeBg;
            var codeBorder = isDark ? DarkCodeBorder : LightCodeBorder;
            var inlineCodeFg = isDark ? DarkInlineCodeFg : LightInlineCodeFg;
            var textFg = isDark ? DarkTextFg : LightTextFg;

            var container = new StackPanel { Spacing = 8 };
            var blocks = MarkdownParser.ParseBlocks(markdown ?? string.Empty);

            if (blocks.Count == 0)
            {
                var emptyRtb = new RichTextBlock
                {
                    IsTextSelectionEnabled = true,
                    TextWrapping = TextWrapping.Wrap,
                    FontFamily = UiFont,
                    FontSize = 13.5,
                    Foreground = textFg
                };
                var p = new Paragraph();
                p.Inlines.Add(new Run { Text = markdown ?? string.Empty });
                emptyRtb.Blocks.Add(p);
                container.Children.Add(emptyRtb);
                return container;
            }

            foreach (var block in blocks)
            {
                if (block.Kind == MarkdownBlockKind.CodeBlock)
                {
                    var codeBlock = new Border
                    {
                        Background = codeBg,
                        BorderBrush = codeBorder,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(14, 10, 14, 10),
                        Margin = new Thickness(0, 2, 0, 2)
                    };
                    codeBlock.Child = new TextBlock
                    {
                        Text = block.RawText,
                        FontFamily = MonoFont,
                        FontSize = 13,
                        Foreground = textFg,
                        IsTextSelectionEnabled = true,
                        TextWrapping = TextWrapping.Wrap
                    };
                    container.Children.Add(codeBlock);
                    continue;
                }

                var rtb = new RichTextBlock
                {
                    IsTextSelectionEnabled = true,
                    TextWrapping = TextWrapping.Wrap,
                    FontFamily = UiFont,
                    FontSize = 13.5,
                    Foreground = textFg,
                    LineHeight = 20
                };

                var para = new Paragraph();
                switch (block.Kind)
                {
                    case MarkdownBlockKind.Heading:
                        rtb.FontWeight = FontWeights.SemiBold;
                        rtb.FontSize = block.Level <= 1 ? 17 : (block.Level == 2 ? 15.5 : 14.5);
                        AppendInlines(para.Inlines, block.Inlines, inlineCodeFg);
                        break;

                    case MarkdownBlockKind.BulletItem:
                        rtb.Margin = new Thickness(8, 0, 0, 0);
                        para.Inlines.Add(new Run { Text = "•  ", FontWeight = FontWeights.Bold });
                        AppendInlines(para.Inlines, block.Inlines, inlineCodeFg);
                        break;

                    case MarkdownBlockKind.NumberedItem:
                        rtb.Margin = new Thickness(8, 0, 0, 0);
                        para.Inlines.Add(new Run { Text = "▸  ", FontWeight = FontWeights.SemiBold });
                        AppendInlines(para.Inlines, block.Inlines, inlineCodeFg);
                        break;

                    default:
                        AppendInlines(para.Inlines, block.Inlines, inlineCodeFg);
                        break;
                }

                rtb.Blocks.Add(para);
                container.Children.Add(rtb);
            }

            return container;
        }

        private static void AppendInlines(InlineCollection target, List<MarkdownInlineSpan> spans, Brush inlineCodeFg)
        {
            foreach (var span in spans)
            {
                var run = new Run { Text = span.Text };
                switch (span.Kind)
                {
                    case MarkdownInlineKind.Bold:
                        run.FontWeight = FontWeights.SemiBold;
                        break;
                    case MarkdownInlineKind.Italic:
                        run.FontStyle = Windows.UI.Text.FontStyle.Italic;
                        break;
                    case MarkdownInlineKind.Code:
                        run.FontFamily = MonoFont;
                        run.Foreground = inlineCodeFg;
                        run.FontSize = 13;
                        break;
                }
                target.Add(run);
            }
        }
    }
}
