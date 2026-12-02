# Openers: a first message for the screen the person is on

A proactive opener is a short message (one to three bubbles) with up to four quick replies that your workspace sets for a screen in the Console, for example "Questions about the plans?" on your Plans screen. The SDK fetches the one for the current screen, shows it by the chat button and, when the person taps it, opens the chat with that opener attached.

## At a glance

- **You get:** bubbles, quick replies, a badge and a close control above your chat button, only on screens that have an opener, and only as often as the caps allow (one per launch, three a week, none for seven days after a dismiss).
- **You do:** nothing to turn it on (openers are **on by default**; `Openers = false` opts out), and call `SetScreen(...)` when the visible screen changes.
- **Follow-ups first:** while an unread follow-up shows, the opener waits (it is not shown and not counted).
- **Opted out:** with `Openers = false` the SDK makes no request, starts no timer and keeps no state for this feature. A workspace without openers costs one small request per screen at most (a `204`).

```csharp
var followUps = new BusymateFollowUps(new BusymateFollowUpsOptions { Assistant = "acme" /* Openers = false to opt out */ });
// BusymateChatOptions { FollowUps = followUps } and Launcher.FollowUps = followUps, as in unread.md

followUps.SetScreen("Plans");   // whenever the visible screen changes
```

## Screens

`SetScreen` takes a key you choose ("Plans", "Checkout", "Order/123"). It is trimmed and must be at most 120 characters of letters, digits and ` _ . / : -`; anything else counts as "" (no opener). The same key twice does nothing; a new key cancels the pending request or timer and hides an opener still showing for the old screen. Named screens go to the server as `screen:Plans` (target them that way in the Console); a path such as `/pricing` stays a path.

## What the SDK does

1. `GET <chat origin>/api/openers/v1?a=<assistant>&p=<screen>&l=<locale>&r=<0|1 returning>&s=windows&n=<visits>[&v=<visitor token>]` with `X-Busymate-SDK: windows/<version>` and `If-None-Match`. No cookies, no redirects, 8 seconds, at most 8 KB. `204` means no opener; anything malformed means no opener.
2. Reusable public answers are cached in memory per screen, locale and visit (with the ETag) for five minutes, at most 32 entries. `private` answers (`private: true`, `Cache-Control: private` / `no-store`) are never cached; message text is never written to disk.
3. The trigger decides when: `delay` waits that many seconds (0 to 60) on the screen; `scroll` and `exit` have no desktop signal and show at once.
4. When the bubbles are drawn: `POST /api/openers/v1/event` (`text/plain`, fire and forget, no retry) with `e = shown`. A tap on a bubble or reply sends `tapped` (with the reply index), the close control `dismissed`, a control-group visit `held`; each once, with the server's `variant_id`. The server alone records accepted replies.
5. Badge: while an opener shows, the badge is the larger of the unread count and the number of bubbles. After a dismiss the bubbles go and the badge stays until the chat opens.
6. A tap consumes the opener (not shown again this launch) and asks the host to show the chat (`OpenChatRequested`). The next chat URL (`BusymateChat.Navigate`, or `SeedChatUrl`) carries `opener=<id>.<render>` (and `reply=<index>`, `opener_variant`, `opener_page`) once, then the SDK forgets it. When `HasPendingSeed` is true on `OpenChatRequested`, navigate the chat again so the seed rides along.

Caps are kept per assistant in `%LOCALAPPDATA%\Busymate.AI\followups\<assistant>.caps` (not secret): `BusymateOpenerCaps(PerVisit: 1, PerWeek: 3, QuietDaysAfterDismiss: 7)`, set through `BusymateFollowUpsOptions.OpenerCaps`. Limits the Console sends with an opener take precedence.

## Your own UI

```csharp
followUps.OpenerChanged += (_, opener) => { /* BusymateOpener? ; null hides it */ };
followUps.BadgeChanged += (_, badge) => { /* BusymateUnread */ };
```

`BusymateOpener(Id, Render, VariantId, Messages, QuickReplies, Trigger, Screen, ...)`. Draw it, then call `OpenOpener()` for a bubble tap or `OpenOpener(index)` for a reply (records the event, consumes the opener and asks the host to open the chat) and `DismissOpener()` for the close control.

## API

| Member | What it does |
|---|---|
| `BusymateFollowUpsOptions.Openers` | Default true; false opts out. |
| `BusymateFollowUpsOptions.OpenerCaps` / `OpenersTesting` / `Locale` | Caps, Testing-mode preview, the locale sent (default the UI culture). |
| `SetScreen(key)` | Tells the SDK which screen is showing. |
| `Opener` / `OpenerChanged` | The opener to show, or null. |
| `OpenOpener(replyIndex = null)` | Bubble or reply tapped: event, consume, open the chat. |
| `DismissOpener()` | The close control: event, quiet period, the badge stays. |
| `Badge` / `BadgeChanged` | Unread, or the opener's bubble count when larger. |
| `SeedChatUrl(url)` | Appends the pending seed once (called by `BusymateChat.Navigate`). |
| `BusymateLauncherView` / `BusymateLauncher` | The ready-made launchers (WPF / WinForms). |

## Proof on a real machine

1. In the Console, switch Openers on for a TEST workspace and add an opener for the screen key `Plans` (delay 0).
2. Run the example with that assistant; choose **Hide chat (show the launcher)**, then **Plans**: the bubbles and quick replies show above the chat button with a badge.
3. Tap a quick reply: the chat shows, reloaded with `opener=<id>.<render>&reply=<index>`; the server records `tapped`, and `replied` once the chat accepts it.
4. Close it with the x on another run: no opener for seven days.
