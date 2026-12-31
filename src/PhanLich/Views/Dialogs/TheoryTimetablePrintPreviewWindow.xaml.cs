using System.Diagnostics;
using System.Globalization;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Microsoft.Win32;
using PhanLich.Models;
using PhanLich.Services;

namespace PhanLich.Views.Dialogs;

public partial class TheoryTimetablePrintPreviewWindow : Window
{
    private const double DipsPerCm = 96.0 / 2.54;
    private const double DipsPerPt = 96.0 / 72.0;

    private readonly TheoryTimetableExportOptions _baseOptions;
    private TheoryTimetablePageSetup _setup;
    private bool _syncingUi;

    public TheoryTimetablePageSetup CurrentPageSetup => _setup.Clone();

    public TheoryTimetablePrintPreviewWindow(TheoryTimetableExportOptions options)
    {
        InitializeComponent();
        _baseOptions = options;
        _setup = options.PageSetup?.Clone() ?? new TheoryTimetablePageSetup();
        if (_setup.BaseFontSizePt > 10.5)
            _setup.BaseFontSizePt = 9.5; // Default fits cleanly on 1 A4 page

        SyncControlsFromSetup();
        Loaded += (_, _) => RebuildPreview();
    }

    private void SyncControlsFromSetup()
    {
        _syncingUi = true;
        try
        {
            OrientationBox.SelectedIndex = _setup.IsLandscape ? 1 : 0;
            HorizontalCenterCheck.IsChecked = _setup.HorizontalCenter;

            MarginTopBox.Text = _setup.MarginTopCm.ToString("0.##", CultureInfo.InvariantCulture);
            MarginBottomBox.Text = _setup.MarginBottomCm.ToString("0.##", CultureInfo.InvariantCulture);
            MarginLeftBox.Text = _setup.MarginLeftCm.ToString("0.##", CultureInfo.InvariantCulture);
            MarginRightBox.Text = _setup.MarginRightCm.ToString("0.##", CultureInfo.InvariantCulture);

            TableWidthSlider.Value = Math.Clamp(_setup.TableWidthPercent, 70, 100);
            FontSizeSlider.Value = Math.Clamp(_setup.BaseFontSizePt, 7.5, 13.0);
            CellPaddingSlider.Value = Math.Clamp(_setup.CellPaddingPt, 0.5, 6.0);

            ColTtBox.Text = _setup.ColTtWeight.ToString("0.#", CultureInfo.InvariantCulture);
            ColSubjBox.Text = _setup.ColSubjectWeight.ToString("0.#", CultureInfo.InvariantCulture);
            ColTeacherBox.Text = _setup.ColTeacherWeight.ToString("0.#", CultureInfo.InvariantCulture);
            ColDateBox.Text = _setup.ColDateWeight.ToString("0.#", CultureInfo.InvariantCulture);
            ColDurBox.Text = _setup.ColDurationWeight.ToString("0.#", CultureInfo.InvariantCulture);

            UpdateSliderLabels();
        }
        finally
        {
            _syncingUi = false;
        }
    }

    private void UpdateSliderLabels()
    {
        TableWidthValueText.Text = $"{TableWidthSlider.Value:0}%";
        FontSizeValueText.Text = $"{FontSizeSlider.Value:0.0} pt";
        CellPaddingValueText.Text = $"{CellPaddingSlider.Value:0.0} pt";
        ZoomValueText.Text = $"{ZoomSlider.Value:0}%";
    }

    private void ReadNumericBoxesIntoSetup()
    {
        if (TryParsePositive(MarginTopBox.Text, out var mt)) _setup.MarginTopCm = Math.Clamp(mt, 0.5, 5.0);
        if (TryParsePositive(MarginBottomBox.Text, out var mb)) _setup.MarginBottomCm = Math.Clamp(mb, 0.5, 5.0);
        if (TryParsePositive(MarginLeftBox.Text, out var ml)) _setup.MarginLeftCm = Math.Clamp(ml, 0.5, 5.0);
        if (TryParsePositive(MarginRightBox.Text, out var mr)) _setup.MarginRightCm = Math.Clamp(mr, 0.5, 5.0);

        if (_setup.HorizontalCenter)
        {
            var avg = Math.Round((_setup.MarginLeftCm + _setup.MarginRightCm) / 2.0, 2);
            _setup.MarginLeftCm = avg;
            _setup.MarginRightCm = avg;
        }

        if (TryParsePositive(ColTtBox.Text, out var c0)) _setup.ColTtWeight = Math.Clamp(c0, 2, 40);
        if (TryParsePositive(ColSubjBox.Text, out var c1)) _setup.ColSubjectWeight = Math.Clamp(c1, 8, 60);
        if (TryParsePositive(ColTeacherBox.Text, out var c2)) _setup.ColTeacherWeight = Math.Clamp(c2, 8, 60);
        if (TryParsePositive(ColDateBox.Text, out var c3)) _setup.ColDateWeight = Math.Clamp(c3, 8, 60);
        if (TryParsePositive(ColDurBox.Text, out var c4)) _setup.ColDurationWeight = Math.Clamp(c4, 6, 40);
    }

    private static bool TryParsePositive(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var norm = text.Trim().Replace(',', '.');
        return double.TryParse(norm, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value > 0;
    }

    private void SetupControl_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        _setup.IsLandscape = OrientationBox.SelectedIndex == 1;
        RebuildPreview();
    }

    private void SetupToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        _setup.HorizontalCenter = HorizontalCenterCheck.IsChecked == true;
        if (_setup.HorizontalCenter)
        {
            ReadNumericBoxesIntoSetup();
            SyncControlsFromSetup();
        }
        RebuildPreview();
    }

    private void SetupSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _syncingUi) return;
        _setup.TableWidthPercent = TableWidthSlider.Value;
        _setup.BaseFontSizePt = FontSizeSlider.Value;
        _setup.CellPaddingPt = CellPaddingSlider.Value;
        UpdateSliderLabels();
        RebuildPreview();
    }

    private void ZoomSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || PreviewScaleTransform is null) return;
        var scale = ZoomSlider.Value / 100.0;
        PreviewScaleTransform.ScaleX = scale;
        PreviewScaleTransform.ScaleY = scale;
        ZoomValueText.Text = $"{ZoomSlider.Value:0}%";
    }

    private void NumericBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        ReadNumericBoxesIntoSetup();
        SyncControlsFromSetup();
        RebuildPreview();
    }

    private void NumericBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        ReadNumericBoxesIntoSetup();
        SyncControlsFromSetup();
        RebuildPreview();
    }

    private void ApplyNumericBoxes_Click(object sender, RoutedEventArgs e)
    {
        ReadNumericBoxesIntoSetup();
        SyncControlsFromSetup();
        RebuildPreview();
    }

    private void ResetSetup_Click(object sender, RoutedEventArgs e)
    {
        _setup = new TheoryTimetablePageSetup { BaseFontSizePt = 9.5, CellPaddingPt = 1.5 };
        SyncControlsFromSetup();
        RebuildPreview();
    }

    private Size GetPageSizeDip() =>
        _setup.IsLandscape
            ? new Size(29.7 * DipsPerCm, 21.0 * DipsPerCm)
            : new Size(21.0 * DipsPerCm, 29.7 * DipsPerCm);

    private void RebuildPreview()
    {
        if (!IsLoaded) return;

        var pageSize = GetPageSizeDip();
        var pages = BuildPageElements(pageSize);

        PagesPreviewHost.Children.Clear();
        for (var i = 0; i < pages.Count; i++)
        {
            var sheetCard = new Border
            {
                Background = Brushes.White,
                Margin = new Thickness(0, 0, 0, i < pages.Count - 1 ? 22 : 6),
                BorderBrush = new SolidColorBrush(Color.FromRgb(180, 188, 198)),
                BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect
                {
                    BlurRadius = 16,
                    ShadowDepth = 3,
                    Opacity = 0.22,
                    Color = Colors.Black
                },
                Child = pages[i]
            };
            PagesPreviewHost.Children.Add(sheetCard);
        }

        var orient = _setup.IsLandscape ? "A4 Ngang" : "A4 Dọc";
        var center = _setup.HorizontalCenter ? "Căn giữa ngang" : "Lề tự do";
        PageBadgeText.Text = $"Trang: {pages.Count} · {orient} · {center}";
    }

    private List<FrameworkElement> BuildPageElements(Size pageSizeDip)
    {
        var topDip = Math.Clamp(_setup.MarginTopCm, 0.5, 5.0) * DipsPerCm;
        var bottomDip = Math.Clamp(_setup.MarginBottomCm, 0.5, 5.0) * DipsPerCm;
        var leftDip = Math.Clamp(_setup.MarginLeftCm, 0.5, 5.0) * DipsPerCm;
        var rightDip = Math.Clamp(_setup.MarginRightCm, 0.5, 5.0) * DipsPerCm;

        if (_setup.HorizontalCenter)
        {
            var avg = (leftDip + rightDip) / 2.0;
            leftDip = avg;
            rightDip = avg;
        }

        var printableWidth = Math.Max(300, pageSizeDip.Width - leftDip - rightDip);
        var printableHeight = Math.Max(300, pageSizeDip.Height - topDip - bottomDip);
        var contentWidth = printableWidth * (Math.Clamp(_setup.TableWidthPercent, 70.0, 100.0) / 100.0);

        var fontFamily = new FontFamily("Times New Roman");
        var baseFontDip = _setup.BaseFontSizePt * DipsPerPt;
        var padVert = _setup.CellPaddingPt * DipsPerPt;
        var colFractions = _setup.GetNormalizedColumnFractions();
        var colWidths = colFractions.Select(f => f * contentWidth).ToArray();

        // Build header and footer visuals to measure exact available height for table rows
        var headerProbe = BuildDocumentHeader(fontFamily, baseFontDip, contentWidth);
        headerProbe.Measure(new Size(contentWidth, double.PositiveInfinity));
        var headerHeight = headerProbe.DesiredSize.Height + 6;

        var footerProbe = BuildDocumentFooter(fontFamily, baseFontDip, contentWidth);
        footerProbe.Measure(new Size(contentWidth, double.PositiveInfinity));
        var footerHeight = footerProbe.DesiredSize.Height + 8;

        var tableHeaderProbe = BuildTimetableRowGrid(colWidths, fontFamily, baseFontDip, padVert, headerOnly: true, rows: []);
        tableHeaderProbe.Measure(new Size(contentWidth, double.PositiveInfinity));
        var tableHeaderHeight = tableHeaderProbe.DesiredSize.Height;

        var allRows = _baseOptions.Rows;
        var rowHeights = new double[allRows.Count];
        for (var i = 0; i < allRows.Count; i++)
        {
            var probe = BuildSingleRowMeasureHeight(allRows[i], colWidths, fontFamily, baseFontDip, padVert);
            rowHeights[i] = probe;
        }

        // Partition rows across pages cleanly
        var slices = new List<(int Start, int End, bool IncludeDocHeader, bool IncludeDocFooter)>();
        var cursor = 0;
        var pageIndex = 0;

        while (cursor < allRows.Count)
        {
            var isFirst = pageIndex == 0;
            var available = printableHeight - (isFirst ? headerHeight : 0) - tableHeaderHeight;
            var used = 0.0;
            var start = cursor;

            while (cursor < allRows.Count)
            {
                var nextH = rowHeights[cursor];
                var isLastRow = cursor == allRows.Count - 1;
                var reserveFooter = isLastRow ? footerHeight : 0;

                if (cursor > start && used + nextH + reserveFooter > available)
                    break;

                used += nextH;
                cursor++;
            }

            var includesFooter = cursor >= allRows.Count;
            if (includesFooter && used + footerHeight > available && cursor - start > 1)
            {
                // Push last row onto next page together with footer
                cursor--;
                includesFooter = false;
            }

            slices.Add((start, cursor, isFirst, includesFooter));
            pageIndex++;
        }

        if (slices.Count == 0)
            slices.Add((0, 0, true, true));

        // Build final page visuals
        var pages = new List<FrameworkElement>(slices.Count);
        foreach (var slice in slices)
        {
            var pageContent = new StackPanel
            {
                Width = contentWidth,
                HorizontalAlignment = _setup.HorizontalCenter ? HorizontalAlignment.Center : HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            };

            if (slice.IncludeDocHeader)
                pageContent.Children.Add(BuildDocumentHeader(fontFamily, baseFontDip, contentWidth));

            var sliceRows = allRows.Skip(slice.Start).Take(slice.End - slice.Start).ToList();
            pageContent.Children.Add(BuildTimetableRowGrid(colWidths, fontFamily, baseFontDip, padVert, headerOnly: false, rows: sliceRows));

            if (slice.IncludeDocFooter)
                pageContent.Children.Add(BuildDocumentFooter(fontFamily, baseFontDip, contentWidth));

            var sheet = new Grid
            {
                Width = pageSizeDip.Width,
                Height = pageSizeDip.Height,
                Background = Brushes.White
            };

            var marginHost = new Border
            {
                Padding = new Thickness(leftDip, topDip, rightDip, bottomDip),
                Background = Brushes.White,
                Child = pageContent
            };
            sheet.Children.Add(marginHost);
            pages.Add(sheet);
        }

        return pages;
    }

    private FrameworkElement BuildDocumentHeader(FontFamily fontFamily, double baseFontDip, double width)
    {
        var panel = new StackPanel { Width = width, Margin = new Thickness(0, 0, 0, 6) };

        // Top-left school authority block
        var schoolBlock = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 6)
        };
        schoolBlock.Children.Add(new TextBlock
        {
            Text = "UBND TỈNH QUẢNG TRỊ",
            FontFamily = fontFamily,
            FontSize = baseFontDip * 1.12,
            Foreground = Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        schoolBlock.Children.Add(new TextBlock
        {
            Text = "TRƯỜNG CAO ĐẲNG KỸ THUẬT",
            FontFamily = fontFamily,
            FontSize = baseFontDip * 1.12,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        schoolBlock.Children.Add(new TextBlock
        {
            Text = "CÔNG - NÔNG NGHIỆP",
            FontFamily = fontFamily,
            FontSize = baseFontDip * 1.02,
            FontWeight = FontWeights.Bold,
            TextDecorations = TextDecorations.Underline,
            Foreground = Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        panel.Children.Add(schoolBlock);

        // Centered Title Block
        var cleanHang = _baseOptions.HangClassesText?.Trim() ?? string.Empty;
        var hangLine = string.IsNullOrWhiteSpace(cleanHang)
            ? "HẠNG"
            : (cleanHang.StartsWith("HẠNG", StringComparison.OrdinalIgnoreCase)
                ? cleanHang
                : $"HẠNG {cleanHang}");

        panel.Children.Add(new TextBlock
        {
            Text = "THỜI KHÓA BIỂU LỚP LÁI XE Ô TÔ",
            FontFamily = fontFamily,
            FontSize = baseFontDip * 1.24,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.Black,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch
        });
        panel.Children.Add(new TextBlock
        {
            Text = hangLine,
            FontFamily = fontFamily,
            FontSize = baseFontDip * 1.16,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.Black,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch
        });
        panel.Children.Add(new TextBlock
        {
            Text = "(Hình thức học: Online)",
            FontFamily = fontFamily,
            FontSize = baseFontDip * 1.12,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.Black,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch
        });
        panel.Children.Add(new TextBlock
        {
            Text = $"Thời gian áp dụng: {_baseOptions.AppliedStartDate:dd/MM/yyyy} đến ngày {_baseOptions.AppliedEndDate:dd/MM/yyyy}",
            FontFamily = fontFamily,
            FontSize = baseFontDip * 0.98,
            FontStyle = FontStyles.Italic,
            Foreground = Brushes.Black,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 1, 0, 2)
        });

        return panel;
    }

    private static double BuildSingleRowMeasureHeight(
        TheoryTimetablePreviewRow row,
        double[] colWidths,
        FontFamily fontFamily,
        double baseFontDip,
        double padVert)
    {
        var tb = new TextBlock
        {
            Text = string.IsNullOrEmpty(row.FormattedDateColumn) ? "A" : row.FormattedDateColumn,
            FontFamily = fontFamily,
            FontSize = baseFontDip * 0.92,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(4, padVert, 4, padVert)
        };
        tb.Measure(new Size(Math.Max(20, colWidths[3] - 2), double.PositiveInfinity));
        return Math.Max(14, tb.DesiredSize.Height + 1.0);
    }

    private static Grid BuildTimetableRowGrid(
        double[] colWidths,
        FontFamily fontFamily,
        double baseFontDip,
        double padVert,
        bool headerOnly,
        IReadOnlyList<TheoryTimetablePreviewRow> rows)
    {
        var grid = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Width = colWidths.Sum(),
            SnapsToDevicePixels = true
        };

        foreach (var w in colWidths)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });

        // Row 0: Table Header
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var headers = new[] { "TT", "Môn học", "Họ và tên giáo viên", "Ngày tháng", "Số giờ" };
        for (var c = 0; c < 5; c++)
            AddTableCell(grid, 0, c, 1, headers[c], fontFamily, baseFontDip * 0.96, padVert + 2, FontWeights.Bold, TextAlignment.Center);

        if (headerOnly || rows.Count == 0)
            return grid;

        for (var r = 0; r < rows.Count; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Group contiguous rows belonging to the same SubjectNumber for vertical merging (RowSpan)
        var i = 0;
        while (i < rows.Count)
        {
            var subjNum = rows[i].SubjectNumber;
            var span = 1;
            while (i + span < rows.Count && rows[i + span].SubjectNumber == subjNum)
                span++;

            var firstRow = rows[i];
            var teacherText = !string.IsNullOrWhiteSpace(firstRow.TeacherName)
                ? firstRow.TeacherName
                : rows.Skip(i).Take(span).Select(x => x.TeacherName).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) ?? string.Empty;

            AddTableCell(grid, i + 1, 0, span, subjNum.ToString(CultureInfo.InvariantCulture), fontFamily, baseFontDip * 0.92, padVert, FontWeights.Normal, TextAlignment.Center);
            AddTableCell(grid, i + 1, 1, span, firstRow.SubjectName, fontFamily, baseFontDip * 0.88, padVert, FontWeights.Normal, TextAlignment.Left);
            AddTableCell(grid, i + 1, 2, span, teacherText, fontFamily, baseFontDip * 0.92, padVert, FontWeights.Normal, TextAlignment.Center);

            for (var k = 0; k < span; k++)
            {
                var cur = rows[i + k];
                AddTableCell(grid, i + k + 1, 3, 1, cur.FormattedDateColumn, fontFamily, baseFontDip * 0.90, padVert, FontWeights.Normal, TextAlignment.Left);
                AddTableCell(grid, i + k + 1, 4, 1, cur.DurationText, fontFamily, baseFontDip * 0.90, padVert, FontWeights.Normal, TextAlignment.Center);
            }

            i += span;
        }

        return grid;
    }

    private static void AddTableCell(
        Grid grid,
        int row,
        int col,
        int rowSpan,
        string text,
        FontFamily fontFamily,
        double fontSizeDip,
        double padVert,
        FontWeight fontWeight,
        TextAlignment align)
    {
        var border = new Border
        {
            BorderBrush = Brushes.Black,
            BorderThickness = new Thickness(
                col == 0 ? 0.8 : 0.0,
                row == 0 ? 0.8 : 0.0,
                0.8,
                0.8),
            Padding = new Thickness(4, padVert, 4, padVert),
            Background = Brushes.White,
            Child = new TextBlock
            {
                Text = text,
                FontFamily = fontFamily,
                FontSize = fontSizeDip,
                FontWeight = fontWeight,
                Foreground = Brushes.Black,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = align,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        Grid.SetRow(border, row);
        Grid.SetColumn(border, col);
        if (rowSpan > 1)
            Grid.SetRowSpan(border, rowSpan);
        grid.Children.Add(border);
    }

    private static FrameworkElement BuildDocumentFooter(FontFamily fontFamily, double baseFontDip, double width)
    {
        var panel = new StackPanel { Width = width, Margin = new Thickness(0, 6, 0, 0) };

        panel.Children.Add(new TextBlock
        {
            Text = "Ghi chú: - Buổi sáng bắt đầu từ 7h30’, chiều 13h30’ và buổi tối 19h30’",
            FontFamily = fontFamily,
            FontSize = baseFontDip * 0.86,
            FontStyle = FontStyles.Italic,
            Foreground = Brushes.Black,
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(new TextBlock
        {
            Text = "- Lịch luyện luật GTĐB, mô phỏng và kiểm tra kết thúc môn học, phòng Đào tạo gửi kế hoạch sau.",
            FontFamily = fontFamily,
            FontSize = baseFontDip * 0.86,
            FontStyle = FontStyles.Italic,
            Foreground = Brushes.Black,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 1, 0, 8)
        });

        var sigGrid = new Grid { Width = width };
        sigGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        sigGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

        var leftCol = new StackPanel();
        leftCol.Children.Add(new TextBlock
        {
            Text = "Nơi nhận:",
            FontFamily = fontFamily,
            FontSize = baseFontDip * 0.84,
            FontWeight = FontWeights.Bold,
            TextDecorations = TextDecorations.Underline,
            Foreground = Brushes.Black
        });
        leftCol.Children.Add(new TextBlock
        {
            Text = "- Khoa CK&XDCT; Khoa CB, Phòng TTKT&ĐBCL; Phòng CT HSSV;\n- Ban THLX; Phòng TS&HTDN;\n- Lưu: ĐT.",
            FontFamily = fontFamily,
            FontSize = baseFontDip * 0.80,
            Foreground = Brushes.Black,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        });
        Grid.SetColumn(leftCol, 0);
        sigGrid.Children.Add(leftCol);

        var rightCol = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        rightCol.Children.Add(new TextBlock
        {
            Text = "KT. HIỆU TRƯỞNG",
            FontFamily = fontFamily,
            FontSize = baseFontDip * 0.94,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        rightCol.Children.Add(new Border { Height = 44 });
        rightCol.Children.Add(new TextBlock
        {
            Text = "ThS. Trương Văn Tuấn",
            FontFamily = fontFamily,
            FontSize = baseFontDip * 0.94,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        Grid.SetColumn(rightCol, 1);
        sigGrid.Children.Add(rightCol);

        panel.Children.Add(sigGrid);
        return panel;
    }

    private FixedDocument BuildFreshFixedDocumentForPrint()
    {
        var pageSize = GetPageSizeDip();
        var freshPages = BuildPageElements(pageSize);

        var fixedDoc = new FixedDocument();
        fixedDoc.DocumentPaginator.PageSize = pageSize;

        foreach (var pageVisual in freshPages)
        {
            var fixedPage = new FixedPage
            {
                Width = pageSize.Width,
                Height = pageSize.Height,
                Background = Brushes.White
            };
            FixedPage.SetLeft(pageVisual, 0);
            FixedPage.SetTop(pageVisual, 0);
            fixedPage.Children.Add(pageVisual);

            var content = new PageContent();
            ((IAddChild)content).AddChild(fixedPage);
            fixedDoc.Pages.Add(content);
        }

        return fixedDoc;
    }

    private void PrintNow_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ReadNumericBoxesIntoSetup();
            var printDlg = new PrintDialog();

            try
            {
                if (printDlg.PrintTicket is not null)
                {
                    printDlg.PrintTicket.PageOrientation = _setup.IsLandscape
                        ? PageOrientation.Landscape
                        : PageOrientation.Portrait;
                    printDlg.PrintTicket.PageMediaSize = new PageMediaSize(PageMediaSizeName.ISOA4);
                }
            }
            catch
            {
                // Some virtual printer drivers restrict PrintTicket modifications
            }

            if (printDlg.ShowDialog() != true)
                return;

            var fixedDoc = BuildFreshFixedDocumentForPrint();
            printDlg.PrintDocument(fixedDoc.DocumentPaginator, "Thời khóa biểu Lý thuyết");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không thể in tài liệu:\n{ex.Message}", "Lỗi in ấn", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportWordFromPreview_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ReadNumericBoxesIntoSetup();
            var dlg = new SaveFileDialog
            {
                Title = "Lưu file Thời khóa biểu Word (.docx)",
                Filter = "Word Document (*.docx)|*.docx",
                FileName = $"TKB_LyThuyet_{DateTime.Now:ddMMyyyy_HHmm}.docx"
            };
            if (dlg.ShowDialog(this) != true)
                return;

            var options = _baseOptions with { PageSetup = _setup.Clone() };
            TheoryTimetableWordService.ExportToFile(dlg.FileName, options);

            var ask = MessageBox.Show(
                this,
                $"Đã xuất file Word theo đúng căn chỉnh xem trước (căn giữa ngang):\n{dlg.FileName}\n\nBạn có muốn mở file ngay không?",
                "Xuất Word thành công",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);
            if (ask == MessageBoxResult.Yes)
            {
                try { Process.Start(new ProcessStartInfo { FileName = dlg.FileName, UseShellExecute = true }); }
                catch { }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Xuất file Word thất bại:\n{ex.Message}", "Lỗi xuất Word", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
