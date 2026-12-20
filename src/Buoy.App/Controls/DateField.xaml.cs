using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Buoy.App.Controls;

public partial class DateField : UserControl
{
    private static readonly Brush HoverBrush = Frozen("#FFEFF3F8");
    private static readonly Brush SelectedBrush = Frozen("#FF3B7BEA");
    private static readonly Brush TodayBorderBrush = Frozen("#8C3B7BEA");
    private static readonly Brush TodayTextBrush = Frozen("#FF2F6FE4");
    private static readonly Brush OutMonthBrush = Frozen("#FFB6C0CE");
    private static readonly Brush ValueBrush = Frozen("#FF1B2430");
    private static readonly Brush PlaceholderBrush = Frozen("#FF9AA5B5");
    private static readonly Brush OpenBorderBrush = Frozen("#B34C8DFF");

    private readonly List<Button> _dayButtons = new();
    private DateTime _visibleMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private long _closedTick;

    public DateField()
    {
        InitializeComponent();
        BuildDayButtons();
        RefreshField();
    }

    public static readonly DependencyProperty DateProperty = DependencyProperty.Register(
        nameof(Date),
        typeof(DateTime?),
        typeof(DateField),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnDatePropertyChanged));

    public DateTime? Date
    {
        get => (DateTime?)GetValue(DateProperty);
        set => SetValue(DateProperty, value);
    }

    public static readonly DependencyProperty EmbeddedProperty = DependencyProperty.Register(
        nameof(Embedded),
        typeof(bool),
        typeof(DateField),
        new PropertyMetadata(false));

    public static readonly DependencyProperty ShowIconProperty = DependencyProperty.Register(
        nameof(ShowIcon),
        typeof(bool),
        typeof(DateField),
        new PropertyMetadata(true));

    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(
        nameof(Placeholder),
        typeof(string),
        typeof(DateField),
        new PropertyMetadata("未设置", OnPlaceholderChanged));

    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
        nameof(IsOpen),
        typeof(bool),
        typeof(DateField),
        new PropertyMetadata(false));

    public bool Embedded
    {
        get => (bool)GetValue(EmbeddedProperty);
        set => SetValue(EmbeddedProperty, value);
    }

    public bool ShowIcon
    {
        get => (bool)GetValue(ShowIconProperty);
        set => SetValue(ShowIconProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public event EventHandler? DateChanged;

    public bool IsPopupOpen => CalendarPopup.IsOpen;

    private static void OnPlaceholderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((DateField)d).RefreshField();

    private static void OnDatePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var field = (DateField)d;
        field.RefreshField();
        if (field.CalendarPopup.IsOpen)
        {
            field._visibleMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            if (field.Date is not null)
            {
                field._visibleMonth = new DateTime(field.Date.Value.Year, field.Date.Value.Month, 1);
            }

            field.RenderMonth();
        }

        field.DateChanged?.Invoke(field, EventArgs.Empty);
    }

    private void RefreshField()
    {
        var hasValue = Date is not null;
        ValueText.Text = hasValue
            ? Date!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : string.IsNullOrWhiteSpace(Placeholder) ? "未设置" : Placeholder;
        ValueText.Foreground = hasValue ? ValueBrush : PlaceholderBrush;
        ClearButton.Visibility = hasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildDayButtons()
    {
        DayGrid.Children.Clear();
        _dayButtons.Clear();
        for (var i = 0; i < 42; i++)
        {
            var button = new Button { Style = (Style)FindResource("DayButton") };
            button.Click += Day_Click;
            button.MouseEnter += Day_MouseEnter;
            button.MouseLeave += Day_MouseLeave;
            _dayButtons.Add(button);
            DayGrid.Children.Add(button);
        }
    }

    private void RenderMonth()
    {
        MonthText.Text = $"{_visibleMonth.Year} 年 {_visibleMonth.Month} 月";
        var first = new DateTime(_visibleMonth.Year, _visibleMonth.Month, 1);
        var start = first.AddDays(-(((int)first.DayOfWeek + 6) % 7));
        var today = DateTime.Today;
        var selected = Date?.Date;

        for (var i = 0; i < _dayButtons.Count; i++)
        {
            var date = start.AddDays(i);
            var button = _dayButtons[i];
            var isSelected = selected == date;
            var isToday = date == today;
            var inMonth = date.Month == _visibleMonth.Month;

            button.Tag = date;
            button.Content = date.Day.ToString(CultureInfo.InvariantCulture);
            button.Background = isSelected ? SelectedBrush : Brushes.Transparent;
            button.BorderBrush = isToday && !isSelected ? TodayBorderBrush : Brushes.Transparent;
            button.BorderThickness = new Thickness(isToday && !isSelected ? 1 : 0);
            button.Foreground = isSelected
                ? Brushes.White
                : !inMonth ? OutMonthBrush : isToday ? TodayTextBrush : ValueBrush;
        }
    }

    private void Day_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is Button button && button.Tag is DateTime date && Date?.Date != date)
        {
            button.Background = HoverBrush;
        }
    }

    private void Day_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is Button button && button.Tag is DateTime date && Date?.Date != date)
        {
            button.Background = Brushes.Transparent;
        }
    }

    private void Day_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DateTime date })
        {
            Date = date;
            ClosePopup();
        }
    }

    private void PrevMonth_Click(object sender, RoutedEventArgs e)
    {
        _visibleMonth = _visibleMonth.AddMonths(-1);
        RenderMonth();
    }

    private void NextMonth_Click(object sender, RoutedEventArgs e)
    {
        _visibleMonth = _visibleMonth.AddMonths(1);
        RenderMonth();
    }

    private void Today_Click(object sender, RoutedEventArgs e)
    {
        Date = DateTime.Today;
        ClosePopup();
    }

    private void ClearPopup_Click(object sender, RoutedEventArgs e)
    {
        Date = null;
        ClosePopup();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        Date = null;
        ClosePopup();
    }

    private void Field_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (CalendarPopup.IsOpen)
        {
            ClosePopup();
            return;
        }

        // StaysOpen=False 会先因外部点击关闭弹层，此处的 MouseUp 会紧随其后，避免瞬间重开。
        if (Environment.TickCount64 - _closedTick < 200)
        {
            return;
        }

        var anchor = Date ?? DateTime.Today;
        _visibleMonth = new DateTime(anchor.Year, anchor.Month, 1);
        RenderMonth();
        CalendarPopup.IsOpen = true;
    }

    public void ClosePopup() => CalendarPopup.IsOpen = false;

    private void CalendarPopup_Opened(object? sender, EventArgs e)
    {
        IsOpen = true;
        // 嵌在日期范围容器里时，由外层统一画焦点环，避免双环
        RingBorder.BorderBrush = Embedded ? Brushes.Transparent : OpenBorderBrush;
    }

    private void CalendarPopup_Closed(object? sender, EventArgs e)
    {
        _closedTick = Environment.TickCount64;
        IsOpen = false;
        RingBorder.BorderBrush = Brushes.Transparent;
    }

    private void Popup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            ClosePopup();
            e.Handled = true;
        }
    }

    private static Brush Frozen(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }
}
