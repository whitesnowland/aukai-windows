using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;
using Windows.UI.Text;
using AukaiWindowsCore;

namespace AukaiWindowsApp
{
    public static class MarkdownRichTextRenderer
    {
        private static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Text, Segoe UI");
        private static readonly FontFamily MonoFont = new FontFamily("Cascadia Mono, Cascadia Code, Consolas");

        private sealed class RenderPalette
        {
            public Brush TextFg;
            public Brush MutedFg;
            public Brush InlineCodeFg;
            public Brush FileRefFg;
            public Brush LinkFg;
            public Brush CheckDoneFg;
            public Brush CodeBg;
            public Brush CodeHeaderBg;
            public Brush CodeBorder;
            public Brush QuoteBg;
            public Brush QuoteBar;
            public Brush DividerBrush;
            public Brush TableBorder;
            public Brush TableHeaderBg;
            public Brush TableAltRowBg;
            public Brush SyntaxKeyword;
            public Brush SyntaxString;
            public Brush SyntaxComment;
            public Brush SyntaxNumber;
            public Brush SyntaxType;
        }

        private static readonly RenderPalette DarkPalette = new RenderPalette
        {
            TextFg = new SolidColorBrush(Color.FromArgb(0xFF, 0xE8, 0xEC, 0xF4)),
            MutedFg = new SolidColorBrush(Color.FromArgb(0xFF, 0x9C, 0xA3, 0xAF)),
            InlineCodeFg = new SolidColorBrush(Color.FromArgb(0xFF, 0x93, 0xC5, 0xFD)),
            FileRefFg = new SolidColorBrush(Color.FromArgb(0xFF, 0xCB, 0xD5, 0xE1)),
            LinkFg = new SolidColorBrush(Color.FromArgb(0xFF, 0x60, 0xA5, 0xFA)),
            CheckDoneFg = new SolidColorBrush(Color.FromArgb(0xFF, 0x22, 0xC5, 0x5E)),
            CodeBg = new SolidColorBrush(Color.FromArgb(0xCC, 0x14, 0x17, 0x1D)),
            CodeHeaderBg = new SolidColorBrush(Color.FromArgb(0xE0, 0x1B, 0x1F, 0x28)),
            CodeBorder = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
            QuoteBg = new SolidColorBrush(Color.FromArgb(0x22, 0x94, 0xA3, 0xB8)),
            QuoteBar = new SolidColorBrush(Color.FromArgb(0xFF, 0x64, 0x74, 0x8B)),
            DividerBrush = new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)),
            TableBorder = new SolidColorBrush(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF)),
            TableHeaderBg = new SolidColorBrush(Color.FromArgb(0x36, 0xFF, 0xFF, 0xFF)),
            TableAltRowBg = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
            SyntaxKeyword = new SolidColorBrush(Color.FromArgb(0xFF, 0xC0, 0x84, 0xFC)),
            SyntaxString = new SolidColorBrush(Color.FromArgb(0xFF, 0x86, 0xEF, 0xAC)),
            SyntaxComment = new SolidColorBrush(Color.FromArgb(0xFF, 0x94, 0xA3, 0xB8)),
            SyntaxNumber = new SolidColorBrush(Color.FromArgb(0xFF, 0xFB, 0xBF, 0x24)),
            SyntaxType = new SolidColorBrush(Color.FromArgb(0xFF, 0x7D, 0xD3, 0xFC))
        };

        private static readonly RenderPalette LightPalette = new RenderPalette
        {
            TextFg = new SolidColorBrush(Color.FromArgb(0xFF, 0x18, 0x1C, 0x24)),
            MutedFg = new SolidColorBrush(Color.FromArgb(0xFF, 0x64, 0x74, 0x8B)),
            InlineCodeFg = new SolidColorBrush(Color.FromArgb(0xFF, 0x1D, 0x4E, 0xD8)),
            FileRefFg = new SolidColorBrush(Color.FromArgb(0xFF, 0x33, 0x41, 0x55)),
            LinkFg = new SolidColorBrush(Color.FromArgb(0xFF, 0x03, 0x69, 0xA1)),
            CheckDoneFg = new SolidColorBrush(Color.FromArgb(0xFF, 0x16, 0xA3, 0x4A)),
            CodeBg = new SolidColorBrush(Color.FromArgb(0xFF, 0xF4, 0xF6, 0xF9)),
            CodeHeaderBg = new SolidColorBrush(Color.FromArgb(0xFF, 0xE8, 0xED, 0xF4)),
            CodeBorder = new SolidColorBrush(Color.FromArgb(0x1E, 0x00, 0x00, 0x00)),
            QuoteBg = new SolidColorBrush(Color.FromArgb(0x14, 0x64, 0x74, 0x8B)),
            QuoteBar = new SolidColorBrush(Color.FromArgb(0xFF, 0x94, 0xA3, 0xB8)),
            DividerBrush = new SolidColorBrush(Color.FromArgb(0x22, 0x00, 0x00, 0x00)),
            TableBorder = new SolidColorBrush(Color.FromArgb(0x24, 0x00, 0x00, 0x00)),
            TableHeaderBg = new SolidColorBrush(Color.FromArgb(0x18, 0x0F, 0x17, 0x2A)),
            TableAltRowBg = new SolidColorBrush(Color.FromArgb(0x09, 0x0F, 0x17, 0x2A)),
            SyntaxKeyword = new SolidColorBrush(Color.FromArgb(0xFF, 0x7C, 0x3A, 0xED)),
            SyntaxString = new SolidColorBrush(Color.FromArgb(0xFF, 0x15, 0x80, 0x3D)),
            SyntaxComment = new SolidColorBrush(Color.FromArgb(0xFF, 0x94, 0xA3, 0xB8)),
            SyntaxNumber = new SolidColorBrush(Color.FromArgb(0xFF, 0xB4, 0x53, 0x09)),
            SyntaxType = new SolidColorBrush(Color.FromArgb(0xFF, 0x03, 0x69, 0xA1))
        };

        public static UIElement Render(string markdown, bool isDark)
        {
            var palette = isDark ? DarkPalette : LightPalette;
            var container = new StackPanel { Spacing = 8 };
            var blocks = MarkdownParser.ParseBlocks(markdown ?? string.Empty);

            if (blocks.Count == 0)
            {
                var emptyRtb = CreateBaseRichTextBlock(palette.TextFg);
                var p = new Paragraph();
                p.Inlines.Add(new Run { Text = markdown ?? string.Empty });
                emptyRtb.Blocks.Add(p);
                container.Children.Add(emptyRtb);
                return container;
            }

            foreach (var block in blocks)
            {
                switch (block.Kind)
                {
                    case MarkdownBlockKind.CodeBlock:
                        container.Children.Add(RenderCodeBlock(block, palette));
                        break;

                    case MarkdownBlockKind.HorizontalRule:
                        container.Children.Add(new Border
                        {
                            Height = 1,
                            Background = palette.DividerBrush,
                            Margin = new Thickness(0, 4, 0, 4)
                        });
                        break;

                    case MarkdownBlockKind.Blockquote:
                        container.Children.Add(RenderBlockquote(block, palette));
                        break;

                    case MarkdownBlockKind.Table:
                        container.Children.Add(RenderTable(block, palette));
                        break;

                    default:
                        container.Children.Add(RenderTextBlock(block, palette));
                        break;
                }
            }

            return container;
        }

        private static RichTextBlock CreateBaseRichTextBlock(Brush foreground)
        {
            return new RichTextBlock
            {
                IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = UiFont,
                FontSize = 13.5,
                Foreground = foreground,
                LineHeight = 20
            };
        }

        private static UIElement RenderTextBlock(MarkdownBlock block, RenderPalette palette)
        {
            var rtb = CreateBaseRichTextBlock(palette.TextFg);
            var para = new Paragraph();

            switch (block.Kind)
            {
                case MarkdownBlockKind.Heading:
                    rtb.FontWeight = FontWeights.SemiBold;
                    rtb.FontSize = block.Level switch
                    {
                        1 => 19,
                        2 => 17,
                        3 => 15.5,
                        4 => 14.5,
                        5 => 13.5,
                        _ => 13
                    };
                    rtb.LineHeight = block.Level == 1 ? 26 : (block.Level == 2 ? 23 : 20);
                    rtb.Margin = new Thickness(0, block.Level <= 2 ? 4 : 2, 0, 0);
                    AppendInlines(para.Inlines, block.Inlines, palette);
                    break;

                case MarkdownBlockKind.BulletItem:
                    rtb.Margin = new Thickness(10 + block.IndentLevel * 16, 0, 0, 0);
                    para.Inlines.Add(new Run { Text = block.IndentLevel % 2 == 0 ? "•  " : "◦  ", FontWeight = FontWeights.Bold });
                    AppendInlines(para.Inlines, block.Inlines, palette);
                    break;

                case MarkdownBlockKind.NumberedItem:
                    rtb.Margin = new Thickness(10 + block.IndentLevel * 16, 0, 0, 0);
                    var numPrefix = string.IsNullOrEmpty(block.NumberLabel) ? "1." : block.NumberLabel;
                    para.Inlines.Add(new Run { Text = numPrefix + "  ", FontWeight = FontWeights.SemiBold });
                    AppendInlines(para.Inlines, block.Inlines, palette);
                    break;

                case MarkdownBlockKind.ChecklistItem:
                    rtb.Margin = new Thickness(10 + block.IndentLevel * 16, 0, 0, 0);
                    para.Inlines.Add(new Run
                    {
                        Text = block.IsChecked ? "☑  " : "☐  ",
                        Foreground = block.IsChecked ? palette.CheckDoneFg : palette.MutedFg,
                        FontWeight = FontWeights.SemiBold
                    });
                    AppendInlines(para.Inlines, block.Inlines, palette);
                    break;

                default:
                    AppendInlines(para.Inlines, block.Inlines, palette);
                    break;
            }

            rtb.Blocks.Add(para);
            return rtb;
        }

        private static UIElement RenderBlockquote(MarkdownBlock block, RenderPalette palette)
        {
            var rtb = CreateBaseRichTextBlock(palette.MutedFg);
            var para = new Paragraph();
            AppendInlines(para.Inlines, block.Inlines, palette);
            rtb.Blocks.Add(para);

            return new Border
            {
                Background = palette.QuoteBg,
                BorderBrush = palette.QuoteBar,
                BorderThickness = new Thickness(3, 0, 0, 0),
                CornerRadius = new CornerRadius(0, 6, 6, 0),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 2, 0, 2),
                Child = rtb
            };
        }

        private static UIElement RenderTable(MarkdownBlock block, RenderPalette palette)
        {
            int colCount = block.TableHeaders != null ? block.TableHeaders.Count : 0;
            if (colCount == 0)
            {
                return CreateBaseRichTextBlock(palette.TextFg);
            }

            var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch };
            for (int c = 0; c < colCount; c++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star),
                    MinWidth = 88
                });
            }

            int totalRows = 1 + (block.TableRows != null ? block.TableRows.Count : 0);
            for (int r = 0; r < totalRows; r++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            // Header row
            for (int c = 0; c < colCount; c++)
            {
                var cellRtb = CreateBaseRichTextBlock(palette.TextFg);
                cellRtb.FontWeight = FontWeights.SemiBold;
                cellRtb.FontSize = 13;
                cellRtb.TextAlignment = GetTextAlignment(block.TableAlignments, c);
                var p = new Paragraph();
                AppendInlines(p.Inlines, block.TableHeaders[c], palette);
                cellRtb.Blocks.Add(p);

                var cellBorder = new Border
                {
                    Background = palette.TableHeaderBg,
                    BorderBrush = palette.TableBorder,
                    BorderThickness = new Thickness(0, 0, c < colCount - 1 ? 1 : 0, 1),
                    Padding = new Thickness(10, 7, 10, 7),
                    Child = cellRtb
                };
                Grid.SetRow(cellBorder, 0);
                Grid.SetColumn(cellBorder, c);
                grid.Children.Add(cellBorder);
            }

            // Body rows
            if (block.TableRows != null)
            {
                for (int r = 0; r < block.TableRows.Count; r++)
                {
                    var row = block.TableRows[r];
                    bool isAlt = r % 2 == 1;
                    bool isLast = r == block.TableRows.Count - 1;
                    for (int c = 0; c < colCount; c++)
                    {
                        var cellRtb = CreateBaseRichTextBlock(palette.TextFg);
                        cellRtb.FontSize = 13;
                        cellRtb.TextAlignment = GetTextAlignment(block.TableAlignments, c);
                        var p = new Paragraph();
                        if (c < row.Count)
                        {
                            AppendInlines(p.Inlines, row[c], palette);
                        }
                        cellRtb.Blocks.Add(p);

                        var cellBorder = new Border
                        {
                            Background = isAlt ? palette.TableAltRowBg : new SolidColorBrush(Colors.Transparent),
                            BorderBrush = palette.TableBorder,
                            BorderThickness = new Thickness(0, 0, c < colCount - 1 ? 1 : 0, isLast ? 0 : 1),
                            Padding = new Thickness(10, 6, 10, 6),
                            Child = cellRtb
                        };
                        Grid.SetRow(cellBorder, r + 1);
                        Grid.SetColumn(cellBorder, c);
                        grid.Children.Add(cellBorder);
                    }
                }
            }

            var tableBorder = new Border
            {
                BorderBrush = palette.TableBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Child = grid
            };

            var scroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollMode = ScrollMode.Disabled,
                Margin = new Thickness(0, 2, 0, 2),
                Content = tableBorder
            };
            scroll.SizeChanged += (_, e) =>
            {
                if (e.NewSize.Width > 4)
                {
                    grid.MinWidth = e.NewSize.Width - 2;
                }
            };
            return scroll;
        }

        private static UIElement RenderCodeBlock(MarkdownBlock block, RenderPalette palette)
        {
            var rawCode = block.RawText ?? string.Empty;
            var langLabel = string.IsNullOrWhiteSpace(block.Language) ? "código" : block.Language.Trim().ToLowerInvariant();

            var headerGrid = new Grid
            {
                Background = palette.CodeHeaderBg,
                BorderBrush = palette.CodeBorder,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(12, 5, 8, 5)
            };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var langText = new TextBlock
            {
                Text = langLabel,
                FontFamily = MonoFont,
                FontSize = 11.5,
                Foreground = palette.MutedFg,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(langText, 0);
            headerGrid.Children.Add(langText);

            var copyBtn = new Button
            {
                Content = "Copiar",
                FontFamily = UiFont,
                FontSize = 11.5,
                Padding = new Thickness(8, 3, 8, 3),
                MinHeight = 0,
                MinWidth = 0,
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Foreground = palette.MutedFg
            };
            copyBtn.Click += async (_, __) =>
            {
                try
                {
                    if (TryCopyToClipboard(rawCode))
                    {
                        copyBtn.Content = "Copiado";
                        copyBtn.IsEnabled = false;
                        await Task.Delay(1500);
                        copyBtn.Content = "Copiar";
                        copyBtn.IsEnabled = true;
                    }
                }
                catch
                {
                    // Ignore if window closed during confirmation reset
                }
            };
            Grid.SetColumn(copyBtn, 1);
            headerGrid.Children.Add(copyBtn);

            var codeRtb = new RichTextBlock
            {
                IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.NoWrap,
                FontFamily = MonoFont,
                FontSize = 12.5,
                Foreground = palette.TextFg,
                LineHeight = 19,
                Padding = new Thickness(14, 10, 14, 12)
            };
            var codePara = new Paragraph();
            var tokens = SyntaxHighlighter.Tokenize(rawCode, block.Language);
            if (tokens.Count == 0)
            {
                codePara.Inlines.Add(new Run { Text = rawCode });
            }
            else
            {
                foreach (var tok in tokens)
                {
                    var run = new Run { Text = tok.Text };
                    switch (tok.Kind)
                    {
                        case SyntaxTokenKind.Keyword:
                            run.Foreground = palette.SyntaxKeyword;
                            run.FontWeight = FontWeights.SemiBold;
                            break;
                        case SyntaxTokenKind.String:
                            run.Foreground = palette.SyntaxString;
                            break;
                        case SyntaxTokenKind.Comment:
                            run.Foreground = palette.SyntaxComment;
                            run.FontStyle = FontStyle.Italic;
                            break;
                        case SyntaxTokenKind.Number:
                            run.Foreground = palette.SyntaxNumber;
                            break;
                        case SyntaxTokenKind.TypeOrIdentifier:
                            run.Foreground = palette.SyntaxType;
                            break;
                    }
                    codePara.Inlines.Add(run);
                }
            }
            codeRtb.Blocks.Add(codePara);

            var codeScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollMode = ScrollMode.Disabled,
                Content = codeRtb
            };

            var cardGrid = new Grid();
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(headerGrid, 0);
            Grid.SetRow(codeScroll, 1);
            cardGrid.Children.Add(headerGrid);
            cardGrid.Children.Add(codeScroll);

            return new Border
            {
                Background = palette.CodeBg,
                BorderBrush = palette.CodeBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 2, 0, 2),
                Child = cardGrid
            };
        }

        private static void AppendInlines(InlineCollection target, List<MarkdownInlineSpan> spans, RenderPalette palette)
        {
            if (spans == null) return;
            foreach (var span in spans)
            {
                if (span.Kind == MarkdownInlineKind.WebLink && MarkdownParser.IsSafeWebUrl(span.Url))
                {
                    var url = span.Url;
                    var link = new Hyperlink
                    {
                        Foreground = palette.LinkFg,
                        UnderlineStyle = UnderlineStyle.Single
                    };
                    link.Inlines.Add(new Run { Text = span.Text });
                    link.Click += (_, __) => OpenSafeWebUrl(url);
                    target.Add(link);
                    continue;
                }

                var run = new Run { Text = span.Text };
                switch (span.Kind)
                {
                    case MarkdownInlineKind.Bold:
                        run.FontWeight = FontWeights.SemiBold;
                        break;
                    case MarkdownInlineKind.Italic:
                        run.FontStyle = FontStyle.Italic;
                        break;
                    case MarkdownInlineKind.BoldItalic:
                        run.FontWeight = FontWeights.SemiBold;
                        run.FontStyle = FontStyle.Italic;
                        break;
                    case MarkdownInlineKind.Strikethrough:
                        run.TextDecorations = TextDecorations.Strikethrough;
                        break;
                    case MarkdownInlineKind.Code:
                        run.FontFamily = MonoFont;
                        run.Foreground = palette.InlineCodeFg;
                        run.FontSize = 13;
                        break;
                    case MarkdownInlineKind.FileReference:
                        // Neutral non-clickable label (never pretends to be a clickable file link)
                        run.FontFamily = MonoFont;
                        run.Foreground = palette.FileRefFg;
                        run.FontWeight = FontWeights.Medium;
                        run.FontSize = 13;
                        break;
                }
                target.Add(run);
            }
        }

        private static TextAlignment GetTextAlignment(List<MarkdownTableAlignment> alignments, int columnIndex)
        {
            if (alignments == null || columnIndex < 0 || columnIndex >= alignments.Count)
            {
                return TextAlignment.Left;
            }
            return alignments[columnIndex] switch
            {
                MarkdownTableAlignment.Center => TextAlignment.Center,
                MarkdownTableAlignment.Right => TextAlignment.Right,
                _ => TextAlignment.Left
            };
        }

        private static bool TryCopyToClipboard(string text)
        {
            try
            {
                var dp = new DataPackage();
                dp.SetText(text ?? string.Empty);
                Clipboard.SetContent(dp);
                Clipboard.Flush();
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void OpenSafeWebUrl(string url)
        {
            if (!MarkdownParser.IsSafeWebUrl(url)) return;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
                // Best-effort external browser launch
            }
        }
    }
}
