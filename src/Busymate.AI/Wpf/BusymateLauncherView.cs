// Busymate AI — WPF launcher: a chat button with an unread badge, the follow-up bubble and the
// opener bubbles with quick replies. Light and dark (follows Windows by default), keyboard operable,
// UI Automation names, honours system high contrast through the focus visual. Code-only (no XAML).

using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Busymate.AI.Wpf;

/// <summary>
/// The ready-made follow-ups and openers UI for WPF. Place it in a corner of your window (HorizontalAlignment /
/// VerticalAlignment Right / Bottom); it sizes itself to what it shows. Set <see cref="FollowUps"/>.
/// </summary>
public sealed class BusymateLauncherView : ContentControl
{
    private readonly StackPanel stack = new() { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Right };
    private BusymateFollowUps? followUps;
    private BusymateLauncherTheme theme = BusymateLauncherTheme.System;
    private BusymateLauncherText text = new();

    /// <summary>Creates the launcher.</summary>
    public BusymateLauncherView()
    {
        Content = stack;
        IsTabStop = false;
        Unloaded += (_, _) => Unsubscribe();
        Loaded += (_, _) => Subscribe();
        Rebuild();
    }

    /// <summary>The follow-ups this launcher shows.</summary>
    public BusymateFollowUps? FollowUps
    {
        get => followUps;
        set
        {
            if (ReferenceEquals(followUps, value)) return;
            Unsubscribe();
            followUps = value;
            Subscribe();
            Rebuild();
        }
    }

    /// <summary>Light, dark or follow Windows (default).</summary>
    public BusymateLauncherTheme Theme
    {
        get => theme;
        set { theme = value; Rebuild(); }
    }

    /// <summary>The launcher's strings (override for localization).</summary>
    public BusymateLauncherText Texts
    {
        get => text;
        set { text = value ?? new BusymateLauncherText(); Rebuild(); }
    }

    private void Subscribe()
    {
        if (followUps is null) return;
        Unsubscribe();
        followUps.BadgeChanged += OnChanged;
        followUps.TeaserChanged += OnChanged;
        followUps.OpenerChanged += OnChanged;
        // The window's width decides whether a badge-only opener shows its bubbles (under 480 DIPs).
        window = System.Windows.Window.GetWindow(this);
        if (window is not null)
        {
            window.SizeChanged += OnWindowSized;
            followUps.SetWindowWidth(window.ActualWidth);
        }
    }

    private System.Windows.Window? window;

    private void OnWindowSized(object sender, SizeChangedEventArgs e) => followUps?.SetWindowWidth(e.NewSize.Width);

    private void Unsubscribe()
    {
        if (followUps is null) return;
        followUps.BadgeChanged -= OnChanged;
        followUps.TeaserChanged -= OnChanged;
        followUps.OpenerChanged -= OnChanged;
        if (window is not null) window.SizeChanged -= OnWindowSized;
        window = null;
    }

    private void OnChanged(object? sender, object? e)
    {
        if (Dispatcher.CheckAccess()) Rebuild();
        else Dispatcher.BeginInvoke(new Action(Rebuild));
    }

    private void Rebuild()
    {
        var p = BusymatePalette.For(theme);
        var model = followUps is null
            ? new BusymateLauncherModel(null, Array.Empty<string>(), Array.Empty<string>(), 0, "", text.OpenChat)
            : BusymateLauncherModel.From(followUps, text);
        stack.Children.Clear();
        if (model.FollowUpText is { } preview)
        {
            stack.Children.Add(Dismiss(p, () => followUps?.DismissTeaser()));
            stack.Children.Add(Bubble(p, preview, text.FollowUp + ": " + preview, false, () => followUps?.OpenChat()));
        }
        else if (model.HasOpener)
        {
            stack.Children.Add(Dismiss(p, () => followUps?.DismissOpener()));
            foreach (var message in model.OpenerMessages)
                stack.Children.Add(Bubble(p, message, text.OpenerMessage + ": " + message, false, () => followUps?.OpenOpener()));
            for (var i = 0; i < model.OpenerReplies.Count; i++)
            {
                var index = i;
                stack.Children.Add(Bubble(p, model.OpenerReplies[i], text.OpenerReply + ": " + model.OpenerReplies[i], true, () => followUps?.OpenOpener(index)));
            }
        }
        stack.Children.Add(ChatButton(p, model));
    }

    private static Color C(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static SolidColorBrush B(uint argb)
    {
        var brush = new SolidColorBrush(C(argb));
        brush.Freeze();
        return brush;
    }

    /// <summary>A flat button template: a rounded Border with a visible keyboard-focus ring.</summary>
    private static ControlTemplate ButtonTemplate(BusymatePalette p, CornerRadius radius, Brush fill, Brush stroke)
    {
        var border = new FrameworkElementFactory(typeof(Border), "chrome");
        border.SetValue(Border.CornerRadiusProperty, radius);
        border.SetValue(Border.BackgroundProperty, fill);
        border.SetValue(Border.BorderBrushProperty, stroke);
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
        border.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderBrushProperty, B(p.Focus), "chrome"));
        focus.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2), "chrome"));
        template.Triggers.Add(focus);
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.OpacityProperty, 0.92, "chrome"));
        template.Triggers.Add(hover);
        return template;
    }

    private Button Bubble(BusymatePalette p, string label, string name, bool reply, Action activate)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Foreground = B(reply ? p.Accent : p.OnSurface), MaxWidth = 272, TextAlignment = reply ? TextAlignment.Center : TextAlignment.Left },
            Template = ButtonTemplate(p, new CornerRadius(reply ? 18 : 14), B(p.Surface), B(reply ? p.Accent : p.Border)),
            Padding = new Thickness(14, 9, 14, 9),
            Margin = new Thickness(0, 0, 0, 6),
            HorizontalAlignment = HorizontalAlignment.Right,
            MinHeight = 40,
            Cursor = System.Windows.Input.Cursors.Hand,
            Focusable = true,
        };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => activate();
        return button;
    }

    private Button Dismiss(BusymatePalette p, Action activate)
    {
        var glyph = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 0,0 L 10,10 M 10,0 L 0,10"),
            Stroke = B(p.Muted),
            StrokeThickness = 2,
            Width = 10,
            Height = 10,
            Stretch = Stretch.None,
        };
        var button = new Button
        {
            Content = glyph,
            Template = ButtonTemplate(p, new CornerRadius(16), B(p.Surface), B(p.Border)),
            Width = 32,
            Height = 32,
            Margin = new Thickness(0, 0, 0, 6),
            HorizontalAlignment = HorizontalAlignment.Right,
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        AutomationProperties.SetName(button, text.Dismiss);
        button.Click += (_, _) => activate();
        return button;
    }

    private Button ChatButton(BusymatePalette p, BusymateLauncherModel model)
    {
        var glyph = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 3,0 H 21 A 3,3 0 0 1 24,3 V 14 A 3,3 0 0 1 21,17 H 10 L 4,23 V 17 H 3 A 3,3 0 0 1 0,14 V 3 A 3,3 0 0 1 3,0 Z"),
            Fill = B(p.OnAccent),
            Stretch = Stretch.None,
        };
        var content = new Grid { Width = 64, Height = 64 };
        content.Children.Add(new Viewbox { Width = 26, Height = 26, Child = glyph, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        if (model.BadgeCount > 0)
        {
            var badge = new Border
            {
                Background = B(p.Badge),
                CornerRadius = new CornerRadius(11),
                MinWidth = 22,
                Height = 22,
                Padding = new Thickness(5, 0, 5, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock
                {
                    Text = model.BadgeText,
                    Foreground = B(p.OnBadge),
                    FontWeight = FontWeights.Bold,
                    FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            content.Children.Add(badge);
        }
        var button = new Button
        {
            Content = content,
            Template = ButtonTemplate(p, new CornerRadius(32), B(p.Accent), B(p.Accent)),
            Width = 64,
            Height = 64,
            HorizontalAlignment = HorizontalAlignment.Right,
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        AutomationProperties.SetName(button, model.ChatButtonName);
        button.Click += (_, _) => followUps?.OpenChat();
        return button;
    }
}
