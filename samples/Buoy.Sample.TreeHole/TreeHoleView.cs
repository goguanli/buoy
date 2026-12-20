using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Buoy.Plugins;

namespace Buoy.Sample.TreeHole;

internal sealed class TreeHoleView : UserControl
{
    private const int MaskDelayMs = 3000;

    private readonly IPluginContext _context;
    private readonly ScrollViewer _chatScroll;
    private readonly StackPanel _messages;
    private readonly TextBlock _dayLabel;
    private readonly TextBox _input;
    private readonly TextBlock _placeholder;
    private readonly Button _sendButton;
    private readonly StackPanel _emptyState;

    private Brush _text = Brushes.Black;
    private Brush _muted = Brushes.Gray;
    private Brush _faint = Brushes.Gray;

    private readonly Brush _chatBackground = Freeze("#FFEDEDED");
    private readonly Brush _userBubble = Freeze("#FF95EC69");
    private readonly Brush _bubbleText = Freeze("#FF111111");
    private readonly Brush _maskedText = Freeze("#FF8A8A8A");
    private readonly Brush _userAvatar = Freeze("#FF4E7BD8");
    private readonly Brush _sendGreen = Freeze("#FF07C160");
    private readonly Brush _sendHover = Freeze("#FF06AD56");
    private readonly Brush _sendPressed = Freeze("#FF059B4C");

    private bool _viewActive = true;
    private bool _hasMessages;
    private int _userCount;

    public TreeHoleView(IPluginContext context)
    {
        _context = context;

        _text = Brush("TextBrush", Brushes.Black);
        _muted = Brush("MutedBrush", Brushes.Gray);
        _faint = Brush("FaintTextBrush", Brushes.Gray);

        var surface = Brush("SurfaceBrush", Brushes.White);
        var divider = Brush("DividerBrush", Brushes.Gainsboro);
        var window = Brush("WindowBrush", Brushes.White);

        // ---- 顶部：仿微信会话标题栏，只有你和树洞 ----
        var titleBlock = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleBlock.Children.Add(new TextBlock
        {
            Text = "树洞",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = _text,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        titleBlock.Children.Add(new TextBlock
        {
            Text = "说完就忘",
            FontSize = 10,
            Foreground = _faint,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 1, 0, 0)
        });

        var header = new Grid { Height = 54, Background = surface };
        header.Children.Add(titleBlock);

        var headerBorder = new Border
        {
            Background = surface,
            BorderBrush = divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = header
        };

        // ---- 聊天区 ----
        _messages = new StackPanel { Margin = new Thickness(12, 10, 12, 8) };

        _dayLabel = new TextBlock
        {
            Text = "今天",
            FontSize = 10,
            Foreground = Freeze("#FF9A9A9A"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 12),
            Visibility = Visibility.Collapsed
        };

        _messages.Children.Add(_dayLabel);

        _chatScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Background = _chatBackground,
            Content = _messages
        };

        // 还没有消息时，给一句安静的提示，不假装对面有人。
        _emptyState = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        _emptyState.Children.Add(new TextBlock
        {
            Text = "这里只有你",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = _muted,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        _emptyState.Children.Add(new TextBlock
        {
            Text = "慢慢说，不用等回应",
            FontSize = 11,
            Foreground = _faint,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 5, 0, 0)
        });

        var chatArea = new Grid();
        chatArea.Children.Add(_chatScroll);
        chatArea.Children.Add(_emptyState);

        // ---- 底部输入栏 ----
        _input = new TextBox
        {
            MinHeight = 40,
            MaxHeight = 96,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(10, 8, 10, 8),
            FontSize = 13
        };
        _input.PreviewKeyDown += Input_PreviewKeyDown;
        _input.TextChanged += (_, _) => UpdateInputState();
        AutomationProperties.SetAutomationId(_input, "TreeInput");
        AutomationProperties.SetName(_input, "树洞输入");

        _placeholder = new TextBlock
        {
            Text = "说点什么，反正只有树洞知道…",
            FontSize = 13,
            Foreground = Brush("HintTextBrush", Brushes.Gray),
            Margin = new Thickness(11, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };

        var inputHost = new Grid();
        inputHost.Children.Add(_input);
        inputHost.Children.Add(_placeholder);

        _sendButton = new Button
        {
            Content = "发送",
            Width = 64,
            Height = 40,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsEnabled = false,
            Cursor = Cursors.Hand
        };
        _sendButton.Style = BuildGreenStyle(8);
        _sendButton.Click += (_, _) => Send();
        AutomationProperties.SetAutomationId(_sendButton, "TreeSend");

        var inputRow = new Grid();
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(inputHost, 0);
        Grid.SetColumn(_sendButton, 1);
        inputRow.Children.Add(inputHost);
        inputRow.Children.Add(_sendButton);

        var inputBorder = new Border
        {
            Background = surface,
            BorderBrush = divider,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(10, 8, 10, 10),
            Child = inputRow
        };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(headerBorder, 0);
        Grid.SetRow(chatArea, 1);
        Grid.SetRow(inputBorder, 2);
        root.Children.Add(headerBorder);
        root.Children.Add(chatArea);
        root.Children.Add(inputBorder);

        Content = new Border { Background = window, Child = root };

        Loaded += (_, _) =>
        {
            _viewActive = true;
            _input.Focus();
        };
        Unloaded += (_, _) => _viewActive = false;
    }

    private void Input_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            Send();
            e.Handled = true;
        }
    }

    private void UpdateInputState()
    {
        var empty = _input.Text.Trim().Length == 0;
        _placeholder.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _sendButton.IsEnabled = !empty;
    }

    // 树洞不再回应，只负责接住你说的话。
    private void Send()
    {
        var text = _input.Text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        _input.Clear();
        AppendUserMessage(text);
        _input.Focus();
    }

    private void AppendUserMessage(string text)
    {
        _emptyState.Visibility = Visibility.Collapsed;
        ShowDayLabel();

        var bubbleText = new TextBlock
        {
            Text = text,
            FontSize = 13.5,
            Foreground = _bubbleText,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 20
        };
        AutomationProperties.SetAutomationId(bubbleText, "TreeUser" + _userCount);

        var bubble = new Border
        {
            Background = _userBubble,
            CornerRadius = new CornerRadius(8, 3, 8, 8),
            Padding = new Thickness(10, 8, 10, 8),
            MaxWidth = 260,
            HorizontalAlignment = HorizontalAlignment.Right,
            Child = bubbleText
        };

        var avatar = BuildTextAvatar("我", _userAvatar);
        avatar.Margin = new Thickness(8, 0, 0, 0);
        avatar.VerticalAlignment = VerticalAlignment.Top;

        var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(bubble, 0);
        Grid.SetColumn(avatar, 1);
        row.Children.Add(bubble);
        row.Children.Add(avatar);

        _messages.Children.Add(row);
        _userCount++;
        ScrollToEnd();

        _ = MaskAsync(bubbleText);
    }

    private async Task MaskAsync(TextBlock bubbleText)
    {
        try
        {
            await Task.Delay(MaskDelayMs);
        }
        catch (Exception)
        {
            return;
        }

        if (!_viewActive)
        {
            return;
        }

        MaskBubble(bubbleText);
    }

    private void MaskBubble(TextBlock bubbleText)
    {
        bubbleText.Text = "*****";
        bubbleText.Foreground = _maskedText;
        bubbleText.ToolTip = "已自动打码";
    }

    private Border BuildTextAvatar(string text, Brush background)
    {
        return new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(8),
            Background = background,
            Child = new TextBlock
            {
                Text = text,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
    }

    private void ShowDayLabel()
    {
        if (_hasMessages)
        {
            return;
        }

        _hasMessages = true;
        _dayLabel.Visibility = Visibility.Visible;
    }

    private void ScrollToEnd()
    {
        Dispatcher.BeginInvoke(new Action(() => _chatScroll.ScrollToEnd()), DispatcherPriority.Background);
    }

    // ---- 样式 ----

    private Style BuildGreenStyle(double radius)
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(ForegroundProperty, Brushes.White));
        style.Setters.Add(new Setter(BackgroundProperty, _sendGreen));
        style.Setters.Add(new Setter(FontFamilyProperty, new FontFamily("Microsoft YaHei UI")));
        style.Setters.Add(new Setter(CursorProperty, Cursors.Hand));

        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border), "Bd");
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        template.VisualTree = border;

        var hoverTrigger = new Trigger { Property = IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, _sendHover, "Bd"));
        template.Triggers.Add(hoverTrigger);

        var pressedTrigger = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, _sendPressed, "Bd"));
        template.Triggers.Add(pressedTrigger);

        var disabledTrigger = new Trigger { Property = IsEnabledProperty, Value = false };
        disabledTrigger.Setters.Add(new Setter(OpacityProperty, 0.45));
        template.Triggers.Add(disabledTrigger);

        style.Setters.Add(new Setter(TemplateProperty, template));
        return style;
    }

    private Brush Brush(string key, Brush fallback) => _context.Theme[key] as Brush ?? fallback;

    private static Brush Freeze(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }
}
