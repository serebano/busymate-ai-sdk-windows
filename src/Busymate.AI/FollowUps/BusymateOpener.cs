// Busymate AI — proactive openers: the public types.

using System;
using System.Collections.Generic;

namespace Busymate.AI;

/// <summary>
/// When an opener appears: <see cref="Kind"/> is <c>delay</c>, <c>scroll</c> or <c>exit</c>; <see cref="Value"/> is
/// seconds (0..60) for a delay. A desktop chat has no scroll or exit signal of its own, so every kind shows as soon as
/// the screen is on (after <c>delay</c> seconds for a delay).
/// </summary>
public sealed record BusymateOpenerTrigger(string Kind, int Value);

/// <summary>How often the SDK may show an opener. Counted on this PC and remembered across launches.</summary>
/// <param name="PerVisit">Openers shown per app launch (default 1).</param>
/// <param name="PerWeek">Openers shown in any rolling 7 days (default 3).</param>
/// <param name="QuietDaysAfterDismiss">Days without an opener after the person dismisses one (default 7).</param>
public sealed record BusymateOpenerCaps(int PerVisit = 1, int PerWeek = 3, int QuietDaysAfterDismiss = 7);

/// <summary>
/// A proactive opener for the current screen: one to three short messages from the mate and up to four quick replies,
/// chosen by the workspace in the Console (Openers). Shown by the ready-made launcher or by your own UI.
/// </summary>
public sealed record BusymateOpener(
    string Id,
    string Render,
    string? VariantId,
    IReadOnlyList<string> Messages,
    IReadOnlyList<string> QuickReplies,
    BusymateOpenerTrigger Trigger,
    string Screen,
    BusymateOpenerCaps? Caps = null,
    bool FollowUpsWin = true,
    bool SmallScreenBadgeOnly = false,
    bool IsTest = false,
    bool Sound = false);
