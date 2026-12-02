// Busymate AI — colors, strings and layout rules shared by the WinForms and WPF launchers.

using System;
using System.Collections.Generic;

namespace Busymate.AI;

/// <summary>Light, dark, or follow Windows (the "apps use light theme" setting).</summary>
public enum BusymateLauncherTheme
{
    /// <summary>Follow the Windows app theme.</summary>
    System,
    /// <summary>Always light.</summary>
    Light,
    /// <summary>Always dark.</summary>
    Dark,
}

/// <summary>Strings of the ready-made launchers. Override any of them (localization).</summary>
public sealed class BusymateLauncherText
{
    /// <summary>The chat button's accessible name when nothing is unread.</summary>
    public string OpenChat { get; set; } = "Open chat";

    /// <summary>The chat button's accessible name with a count; {0} is the count.</summary>
    public string OpenChatUnread { get; set; } = "Open chat, {0} unread";

    /// <summary>The follow-up bubble's accessible name prefix.</summary>
    public string FollowUp { get; set; } = "New message";

    /// <summary>The dismiss control's accessible name.</summary>
    public string Dismiss { get; set; } = "Dismiss";

    /// <summary>The opener bubble's accessible name prefix.</summary>
    public string OpenerMessage { get; set; } = "Message from the assistant";

    /// <summary>A quick reply's accessible name prefix.</summary>
    public string OpenerReply { get; set; } = "Reply";
}

/// <summary>An ARGB palette for one theme.</summary>
internal sealed record BusymatePalette(uint Accent, uint OnAccent, uint Surface, uint OnSurface, uint Border, uint Muted, uint Badge, uint OnBadge, uint Focus)
{
    internal static readonly BusymatePalette Light = new(0xFF1F5FD6, 0xFFFFFFFF, 0xFFFFFFFF, 0xFF1B1F24, 0xFFD0D7DE, 0xFF57606A, 0xFFD1242F, 0xFFFFFFFF, 0xFF0B3FA8);
    internal static readonly BusymatePalette Dark = new(0xFF4C8DFF, 0xFF0B1220, 0xFF242A33, 0xFFF0F3F6, 0xFF3D444D, 0xFFA8B1BB, 0xFFFF6B6B, 0xFF1B0B0B, 0xFF9CC2FF);

    internal static BusymatePalette For(BusymateLauncherTheme theme) =>
        theme == BusymateLauncherTheme.Dark || (theme == BusymateLauncherTheme.System && SystemIsDark()) ? Dark : Light;

    /// <summary>HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize AppsUseLightTheme == 0.</summary>
    internal static bool SystemIsDark()
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return false;
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

/// <summary>What the launcher draws, as plain data: the same decisions for WinForms and WPF.</summary>
internal sealed record BusymateLauncherModel(
    string? FollowUpText,
    IReadOnlyList<string> OpenerMessages,
    IReadOnlyList<string> OpenerReplies,
    int BadgeCount,
    string BadgeText,
    string ChatButtonName)
{
    internal bool HasOpener => OpenerMessages.Count > 0;

    /// <summary>Follow-up wins: while a follow-up bubble shows, the opener bubbles are not drawn.</summary>
    internal static BusymateLauncherModel From(BusymateFollowUps followUps, BusymateLauncherText text)
    {
        var teaser = followUps.Teaser;
        var opener = teaser is null ? followUps.Opener : null;
        var badge = followUps.Badge;
        var name = badge.Count > 0 ? string.Format(System.Globalization.CultureInfo.CurrentCulture, text.OpenChatUnread, badge.BadgeText) : text.OpenChat;
        return new BusymateLauncherModel(
            teaser?.Preview,
            opener?.Messages ?? Array.Empty<string>(),
            opener?.QuickReplies ?? Array.Empty<string>(),
            badge.Count,
            badge.BadgeText,
            name);
    }
}
