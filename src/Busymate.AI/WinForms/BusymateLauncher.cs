// Busymate AI — WinForms launcher: a chat button with an unread badge, the follow-up bubble and the
// opener bubbles with quick replies. Light and dark (follows Windows by default), keyboard operable,
// with accessible names (UI Automation / Narrator), and no animation. Hosts can ignore it and bind
// their own UI to BusymateFollowUps.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Busymate.AI.WinForms;

/// <summary>
/// The ready-made follow-ups and openers UI for WinForms. Dock or anchor it to a corner of your window; it sizes
/// itself to what it shows. Set <see cref="FollowUps"/>; tapping the chat button, a bubble or a quick reply calls the
/// matching <see cref="BusymateFollowUps"/> method, which raises <see cref="BusymateFollowUps.OpenChatRequested"/>.
/// </summary>
public sealed class BusymateLauncher : UserControl
{
    private readonly FlowLayoutPanel stack = new()
    {
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Margin = Padding.Empty,
        Padding = Padding.Empty,
        BackColor = Color.Transparent,
    };

    private BusymateFollowUps? followUps;
    private BusymateLauncherTheme theme = BusymateLauncherTheme.System;
    private BusymateLauncherText text = new();

    /// <summary>Creates the launcher.</summary>
    public BusymateLauncher()
    {
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Color.Transparent;
        SetStyle(ControlStyles.SupportsTransparentBackColor, true);
        Controls.Add(stack);
        AccessibleName = "Busymate chat";
        Rebuild();
    }

    /// <summary>The follow-ups this launcher shows.</summary>
    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public BusymateFollowUps? FollowUps
    {
        get => followUps;
        set
        {
            if (ReferenceEquals(followUps, value)) return;
            Unsubscribe();
            followUps = value;
            if (followUps is not null)
            {
                followUps.BadgeChanged += OnChanged;
                followUps.TeaserChanged += OnChanged;
                followUps.OpenerChanged += OnChanged;
                ReportWidth();
            }
            Rebuild();
        }
    }

    /// <summary>Light, dark or follow Windows (default).</summary>
    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public BusymateLauncherTheme Theme
    {
        get => theme;
        set { theme = value; Rebuild(); }
    }

    /// <summary>The launcher's strings (override for localization).</summary>
    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public BusymateLauncherText Texts
    {
        get => text;
        set { text = value ?? new BusymateLauncherText(); Rebuild(); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Unsubscribe();
        base.Dispose(disposing);
    }

    protected override void OnParentChanged(EventArgs e)
    {
        base.OnParentChanged(e);
        var form = FindForm();
        if (!ReferenceEquals(form, hostForm))
        {
            if (hostForm is not null) hostForm.SizeChanged -= OnFormSized;
            hostForm = form;
            if (hostForm is not null) hostForm.SizeChanged += OnFormSized;
        }
        ReportWidth();
    }

    private Form? hostForm;

    private void OnFormSized(object? sender, EventArgs e) => ReportWidth();

    // The host window's client width in device-independent pixels decides whether a badge-only opener shows its bubbles (under 480).
    private void ReportWidth()
    {
        var form = hostForm ?? FindForm();
        if (form is null || followUps is null) return;
        followUps.SetWindowWidth(form.ClientSize.Width * 96.0 / Math.Max(96, form.DeviceDpi));
    }

    private void Unsubscribe()
    {
        if (followUps is null) return;
        followUps.BadgeChanged -= OnChanged;
        followUps.TeaserChanged -= OnChanged;
        followUps.OpenerChanged -= OnChanged;
        if (hostForm is not null) hostForm.SizeChanged -= OnFormSized;
    }

    private void OnChanged(object? sender, object? e)
    {
        // Never rebuild (dispose) inside the click handler of the part that raised the change.
        if (IsHandleCreated) BeginInvoke(new Action(Rebuild));
        else Rebuild();
    }

    private void Rebuild()
    {
        var palette = BusymatePalette.For(theme);
        var model = followUps is null
            ? new BusymateLauncherModel(null, Array.Empty<string>(), Array.Empty<string>(), 0, "", text.OpenChat)
            : BusymateLauncherModel.From(followUps, text);
        stack.SuspendLayout();
        foreach (Control old in new List<Control>(System.Linq.Enumerable.Cast<Control>(stack.Controls))) { stack.Controls.Remove(old); old.Dispose(); }

        if (model.FollowUpText is { } preview)
        {
            Add(new LauncherPart(LauncherPart.PartKind.Dismiss, text.Dismiss, palette, () => followUps?.DismissTeaser()));
            Add(new LauncherPart(LauncherPart.PartKind.Message, preview, palette, () => followUps?.OpenChat(), text.FollowUp + ": " + preview));
        }
        else if (model.HasOpener)
        {
            Add(new LauncherPart(LauncherPart.PartKind.Dismiss, text.Dismiss, palette, () => followUps?.DismissOpener()));
            foreach (var message in model.OpenerMessages)
                Add(new LauncherPart(LauncherPart.PartKind.Message, message, palette, () => followUps?.OpenOpener(), text.OpenerMessage + ": " + message));
            for (var i = 0; i < model.OpenerReplies.Count; i++)
            {
                var index = i;
                Add(new LauncherPart(LauncherPart.PartKind.Reply, model.OpenerReplies[i], palette, () => followUps?.OpenOpener(index), text.OpenerReply + ": " + model.OpenerReplies[i]));
            }
        }
        Add(new LauncherPart(LauncherPart.PartKind.ChatButton, model.BadgeText, palette, () => followUps?.OpenChat(), model.ChatButtonName));
        stack.ResumeLayout(true);
    }

    private void Add(LauncherPart part)
    {
        part.Anchor = AnchorStyles.Right;
        part.Margin = new Padding(0, 0, 0, part.Kind == LauncherPart.PartKind.ChatButton ? 0 : 6);
        stack.Controls.Add(part);
    }

    /// <summary>One drawn, focusable, accessible part of the launcher.</summary>
    private sealed class LauncherPart : Control
    {
        internal enum PartKind { Message, Reply, Dismiss, ChatButton }

        private const int MaxWidth = 300;
        private readonly BusymatePalette palette;
        private readonly Action activate;
        private bool hot;

        internal LauncherPart(PartKind kind, string label, BusymatePalette palette, Action activate, string? accessibleName = null)
        {
            Kind = kind;
            this.palette = palette;
            this.activate = activate;
            Text = label;
            AccessibleName = accessibleName ?? (kind == PartKind.Dismiss ? label : label);
            AccessibleRole = AccessibleRole.PushButton;
            TabStop = true;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = SystemFonts.MessageBoxFont ?? Control.DefaultFont;
            Size = PreferredSize;
        }

        internal PartKind Kind { get; }

        public override Size GetPreferredSize(Size proposedSize)
        {
            switch (Kind)
            {
                case PartKind.ChatButton: return new Size(64, 64);
                case PartKind.Dismiss: return new Size(32, 32);
                default:
                    var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.Left;
                    var size = TextRenderer.MeasureText(Text, Font, new Size(MaxWidth - 28, 0), flags);
                    return new Size(Math.Min(MaxWidth, size.Width + 28), Math.Max(40, size.Height + 20));
            }
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }

        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }

        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            activate();
        }

        protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Space || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode is Keys.Enter or Keys.Space)
            {
                e.Handled = true;
                activate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(1, 1, Width - 3, Height - 3);
            Color Argb(uint v) => Color.FromArgb(unchecked((int)v));
            switch (Kind)
            {
                case PartKind.ChatButton:
                    using (var fill = new SolidBrush(hot ? ControlPaint.Light(Argb(palette.Accent), 0.1f) : Argb(palette.Accent)))
                        g.FillEllipse(fill, rect);
                    DrawChatGlyph(g, rect, Argb(palette.OnAccent));
                    if (Text.Length > 0) DrawBadge(g, Argb(palette.Badge), Argb(palette.OnBadge));
                    break;
                case PartKind.Dismiss:
                    using (var fill = new SolidBrush(Argb(palette.Surface)))
                    using (var border = new Pen(Argb(palette.Border)))
                    {
                        g.FillEllipse(fill, new Rectangle(4, 4, Width - 9, Height - 9));
                        g.DrawEllipse(border, new Rectangle(4, 4, Width - 9, Height - 9));
                    }
                    using (var pen = new Pen(Argb(palette.Muted), 2f))
                    {
                        g.DrawLine(pen, 12, 12, Width - 13, Height - 13);
                        g.DrawLine(pen, Width - 13, 12, 12, Height - 13);
                    }
                    break;
                default:
                    var reply = Kind == PartKind.Reply;
                    using (var path = Rounded(rect, reply ? rect.Height / 2 : 14))
                    {
                        using (var fill = new SolidBrush(hot ? Mix(Argb(palette.Surface), Argb(palette.Accent), 0.08f) : Argb(palette.Surface)))
                            g.FillPath(fill, path);
                        using var border = new Pen(reply ? Argb(palette.Accent) : Argb(palette.Border));
                        g.DrawPath(border, path);
                    }
                    var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | (reply ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left);
                    TextRenderer.DrawText(g, Text, Font, new Rectangle(14, 4, Width - 28, Height - 8), reply ? Argb(palette.Accent) : Argb(palette.OnSurface), flags);
                    break;
            }
            if (Focused && ShowFocusCues)
            {
                using var pen = new Pen(Argb(palette.Focus), 2f);
                if (Kind == PartKind.ChatButton || Kind == PartKind.Dismiss) g.DrawEllipse(pen, new Rectangle(0, 0, Width - 2, Height - 2));
                else
                {
                    using var path = Rounded(new Rectangle(0, 0, Width - 2, Height - 2), Kind == PartKind.Reply ? Height / 2 : 14);
                    g.DrawPath(pen, path);
                }
            }
        }

        private void DrawBadge(Graphics g, Color fill, Color on)
        {
            using var font = new Font(Font.FontFamily, 8.5f, FontStyle.Bold);
            var width = Math.Max(22, TextRenderer.MeasureText(Text, font).Width + 8);
            var badge = new Rectangle(Width - width - 1, 1, width, 22);
            using (var path = Rounded(badge, 11))
            using (var brush = new SolidBrush(fill))
                g.FillPath(brush, path);
            TextRenderer.DrawText(g, Text, font, badge, on, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        private static void DrawChatGlyph(Graphics g, Rectangle rect, Color color)
        {
            var cx = rect.X + rect.Width / 2;
            var cy = rect.Y + rect.Height / 2;
            var body = new Rectangle(cx - 12, cy - 11, 24, 17);
            using var brush = new SolidBrush(color);
            using (var path = Rounded(body, 6)) g.FillPath(brush, path);
            g.FillPolygon(brush, new[] { new Point(cx - 6, cy + 5), new Point(cx - 8, cy + 12), new Point(cx + 1, cy + 5) });
        }

        private static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var d = Math.Max(2, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static Color Mix(Color a, Color b, float t) =>
            Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }
}
