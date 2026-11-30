using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PhanLich.Views.Controls;

public enum CalendarEventKind
{
    VehicleSchedule,
    TeacherWorkSchedule
}

public sealed record CalendarEventItem(
    CalendarEventKind Kind,
    string ShortTitle,
    string DetailTooltip,
    DateTime Start,
    DateTime End)
{
    public string JumpLabel => $"{Start:dd/MM/yyyy} → {End:dd/MM/yyyy} · {ShortTitle}";
}

public partial class ScheduleCalendarView : UserControl
{
    private IReadOnlyList<CalendarEventItem> _events = [];
    private DateTime _displayMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private bool _syncingJump;

    public ScheduleCalendarView()
    {
        InitializeComponent();
        RenderCalendar();
    }

    public void SetEvents(IReadOnlyList<CalendarEventItem> events, bool showWorkLegend, DateTime? preferredFocusDate = null, bool autoJumpToRelevantMonth = true)
    {
        _events = events.OrderBy(e => e.Start).ToList();
        WorkLegendBadge.Visibility = showWorkLegend ? Visibility.Visible : Visibility.Collapsed;

        _syncingJump = true;
        try
        {
            JumpScheduleBox.ItemsSource = _events;
            JumpScheduleBox.SelectedIndex = _events.Count > 0 ? 0 : -1;
        }
        finally { _syncingJump = false; }

        if (autoJumpToRelevantMonth)
        {
            if (preferredFocusDate is DateTime pref)
            {
                // If any event overlaps preferredFocusDate's month, use pref; else jump to latest/active event
                var prefMonthStart = new DateTime(pref.Year, pref.Month, 1);
                var prefMonthEnd = prefMonthStart.AddMonths(1);
                if (_events.Any(e => e.Start < prefMonthEnd && e.End >= prefMonthStart))
                {
                    _displayMonth = prefMonthStart;
                }
                else if (_events.Count > 0)
                {
                    var latest = _events[^1].Start;
                    _displayMonth = new DateTime(latest.Year, latest.Month, 1);
                }
                else
                {
                    _displayMonth = prefMonthStart;
                }
            }
            else if (_events.Count > 0)
            {
                var today = DateTime.Today;
                var activeNow = _events.FirstOrDefault(e => e.Start.Date <= today && e.End.Date >= today);
                var anchor = activeNow?.Start ?? _events[^1].Start;
                _displayMonth = new DateTime(anchor.Year, anchor.Month, 1);
            }
        }

        RenderCalendar();
    }

    private void PrevMonth_Click(object sender, RoutedEventArgs e)
    {
        _displayMonth = _displayMonth.AddMonths(-1);
        RenderCalendar();
    }

    private void NextMonth_Click(object sender, RoutedEventArgs e)
    {
        _displayMonth = _displayMonth.AddMonths(1);
        RenderCalendar();
    }

    private void Today_Click(object sender, RoutedEventArgs e)
    {
        _displayMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        RenderCalendar();
    }

    private void JumpScheduleBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingJump) return;
        if (JumpScheduleBox.SelectedItem is CalendarEventItem item)
        {
            _displayMonth = new DateTime(item.Start.Year, item.Start.Month, 1);
            RenderCalendar();
        }
    }

    private void RenderCalendar()
    {
        MonthYearTitle.Text = $"Tháng {_displayMonth.Month:D2} / {_displayMonth.Year}";
        RenderYearStrip();
        RenderMonthGrid();
    }

    private void RenderYearStrip()
    {
        YearMonthsStrip.Children.Clear();
        var year = _displayMonth.Year;

        for (var m = 1; m <= 12; m++)
        {
            var mStart = new DateTime(year, m, 1);
            var mEnd = mStart.AddMonths(1);
            var monthEvents = _events.Where(ev => ev.Start < mEnd && ev.End > mStart).ToList();
            var hasVeh = monthEvents.Any(ev => ev.Kind == CalendarEventKind.VehicleSchedule);
            var hasWork = monthEvents.Any(ev => ev.Kind == CalendarEventKind.TeacherWorkSchedule);
            var isCurrentMonth = m == _displayMonth.Month;

            var card = new Border
            {
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(2, 0, 2, 0),
                Padding = new Thickness(4, 4, 4, 4),
                BorderThickness = new Thickness(isCurrentMonth ? 1.5 : 1),
                Cursor = Cursors.Hand,
                ToolTip = monthEvents.Count == 0
                    ? $"Tháng {m:D2}/{year}: Trống lịch"
                    : $"Tháng {m:D2}/{year}: Có {monthEvents.Count} lịch hoạt động (Nhấp để xem)"
            };
            card.SetResourceReference(Border.BackgroundProperty, isCurrentMonth ? "AccentSubtleBrush" : "SurfaceAltBrush");
            card.SetResourceReference(Border.BorderBrushProperty, isCurrentMonth ? "AccentBrush" : "BorderSubtleBrush");

            var capturedMonth = m;
            card.MouseLeftButtonUp += (_, _) =>
            {
                _displayMonth = new DateTime(year, capturedMonth, 1);
                RenderCalendar();
            };

            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var lbl = new TextBlock
            {
                Text = $"T{m}",
                FontSize = 11.5,
                FontWeight = isCurrentMonth ? FontWeights.Bold : FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, isCurrentMonth ? "AccentBrush" : "TextPrimaryBrush");
            stack.Children.Add(lbl);

            var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0), Height = 6 };
            if (hasVeh)
            {
                var d = new Border { Width = 14, Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(1, 0, 1, 0) };
                d.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
                dots.Children.Add(d);
            }
            if (hasWork)
            {
                var d = new Border { Width = 14, Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(1, 0, 1, 0) };
                d.SetResourceReference(Border.BackgroundProperty, "SuccessBrush");
                dots.Children.Add(d);
            }
            stack.Children.Add(dots);

            card.Child = stack;
            YearMonthsStrip.Children.Add(card);
        }
    }

    private void RenderMonthGrid()
    {
        MonthDaysGrid.Children.Clear();

        // Monday = 0 .. Sunday = 6
        var firstDayOfWeek = ((int)_displayMonth.DayOfWeek + 6) % 7;
        var gridStart = _displayMonth.AddDays(-firstDayOfWeek);
        var today = DateTime.Today;

        for (var i = 0; i < 42; i++)
        {
            var dayStart = gridStart.AddDays(i);
            var dayEnd = dayStart.AddDays(1);
            var inMonth = dayStart.Month == _displayMonth.Month;
            var isToday = dayStart == today;

            var dayEvents = _events
                .Where(ev => ev.Start < dayEnd && ev.End > dayStart)
                .ToList();

            var hasVehicleConflict = HasSameKindOverlap(dayEvents, CalendarEventKind.VehicleSchedule, dayStart, dayEnd);
            var hasWorkConflict = HasSameKindOverlap(dayEvents, CalendarEventKind.TeacherWorkSchedule, dayStart, dayEnd);
            var hasConflict = hasVehicleConflict || hasWorkConflict;

            var cell = new Border
            {
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(2),
                Padding = new Thickness(5, 4, 5, 4),
                BorderThickness = new Thickness(hasConflict ? 1.6 : 1),
                Opacity = inMonth ? 1.0 : 0.42,
                SnapsToDevicePixels = true
            };

            if (hasConflict)
            {
                cell.SetResourceReference(Border.BackgroundProperty, "DangerSubtleBrush");
                cell.SetResourceReference(Border.BorderBrushProperty, "DangerBrush");
            }
            else if (isToday)
            {
                cell.SetResourceReference(Border.BackgroundProperty, "CalendarTodayBrush");
                cell.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            }
            else
            {
                cell.SetResourceReference(Border.BackgroundProperty, dayEvents.Count > 0 ? "SurfaceBrush" : "SurfaceAltBrush");
                cell.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");
            }

            if (dayEvents.Count > 0)
            {
                var tipLines = new List<string> { $"📅 Ngày {dayStart:dd/MM/yyyy} ({dayEvents.Count} lịch):" };
                if (hasConflict) tipLines.Add("⚠ CẢNH BÁO: Có lịch trùng thời gian trong ngày này!");
                foreach (var ev in dayEvents)
                    tipLines.Add($"• {ev.DetailTooltip}");
                cell.ToolTip = string.Join(Environment.NewLine, tipLines);
            }

            var content = new DockPanel();

            // Top day number row
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
            DockPanel.SetDock(header, Dock.Top);

            if (hasConflict)
            {
                var warnTxt = new TextBlock { Text = "⚠ Trùng", FontSize = 10, FontWeight = FontWeights.Bold };
                warnTxt.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
                DockPanel.SetDock(warnTxt, Dock.Right);
                header.Children.Add(warnTxt);
            }
            else if (isToday)
            {
                var todayBadge = new TextBlock { Text = "Hôm nay", FontSize = 10, FontWeight = FontWeights.SemiBold };
                todayBadge.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                DockPanel.SetDock(todayBadge, Dock.Right);
                header.Children.Add(todayBadge);
            }

            var dayNumText = new TextBlock
            {
                Text = dayStart.Day == 1 ? $"{dayStart.Day}/{dayStart.Month}" : dayStart.Day.ToString(),
                FontSize = 11.5,
                FontWeight = isToday || dayEvents.Count > 0 ? FontWeights.Bold : FontWeights.Normal
            };
            dayNumText.SetResourceReference(TextBlock.ForegroundProperty,
                dayStart.DayOfWeek == DayOfWeek.Sunday ? "DangerBrush" : "TextPrimaryBrush");
            header.Children.Add(dayNumText);

            content.Children.Add(header);

            // Event pills (up to 2 pills + overflow counter so 6 rows always fit cleanly)
            var pillStack = new StackPanel();
            const int maxVisiblePills = 2;
            foreach (var ev in dayEvents.Take(maxVisiblePills))
            {
                var isVeh = ev.Kind == CalendarEventKind.VehicleSchedule;
                var pill = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1.5, 5, 1.5),
                    Margin = new Thickness(0, 1, 0, 1)
                };
                pill.SetResourceReference(Border.BackgroundProperty, isVeh ? "CalendarVehicleBarBrush" : "CalendarWorkBarBrush");

                var pillText = new TextBlock
                {
                    Text = ev.ShortTitle,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                pillText.SetResourceReference(TextBlock.ForegroundProperty, isVeh ? "CalendarVehicleTextBrush" : "CalendarWorkTextBrush");
                pill.Child = pillText;
                pillStack.Children.Add(pill);
            }

            if (dayEvents.Count > maxVisiblePills)
            {
                var more = new TextBlock
                {
                    Text = $"+{dayEvents.Count - maxVisiblePills} lịch khác…",
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(2, 1, 0, 0)
                };
                more.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                pillStack.Children.Add(more);
            }

            content.Children.Add(pillStack);
            cell.Child = content;
            MonthDaysGrid.Children.Add(cell);
        }
    }

    private static bool HasSameKindOverlap(List<CalendarEventItem> dayEvents, CalendarEventKind kind, DateTime dayStart, DateTime dayEnd)
    {
        var list = dayEvents.Where(e => e.Kind == kind).ToList();
        if (list.Count < 2) return false;
        for (var a = 0; a < list.Count; a++)
        {
            var s1 = list[a].Start > dayStart ? list[a].Start : dayStart;
            var e1 = list[a].End < dayEnd ? list[a].End : dayEnd;
            for (var b = a + 1; b < list.Count; b++)
            {
                var s2 = list[b].Start > dayStart ? list[b].Start : dayStart;
                var e2 = list[b].End < dayEnd ? list[b].End : dayEnd;
                if (s1 < e2 && e1 > s2) return true;
            }
        }
        return false;
    }
}
