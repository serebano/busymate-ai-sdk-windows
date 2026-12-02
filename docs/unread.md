# Follow-ups: the unread badge and the message bubble

When the mate sends a follow-up (or any message while the chat is not in front), your app can show a badge and a short bubble on its own button, even when the WebView is hidden. The chat page already speaks to the app through `window.BusymateEvents` when it exists; this SDK defines it and answers.

## At a glance

- **You get:** a count, the first sentence of the newest message (at most 80 characters) and its time, as `BusymateFollowUps.Unread`; ready-made UI (`BusymateLauncherView` for WPF, `BusymateLauncher` for WinForms) or your own.
- **You do:** create one `BusymateFollowUps`, pass it in `BusymateChatOptions.FollowUps`, show the launcher, and handle `OpenChatRequested`.
- **Security:** only our chat origins can post (`https://busymate.ai`, `https://<assistant>.busymate.ai`, the origin of your chat URL and the exact https origins you list). The app checks the sender's origin on every message, validates the schema (16 KB at most, unknown types dropped) and stores the visitor token with DPAPI. Nothing is logged but state words.

```csharp
using Busymate.AI;

var followUps = new BusymateFollowUps(new BusymateFollowUpsOptions
{
    Assistant = "acme",
    // ChatUrl = "https://busymate.ai/chat/w/acme",   // default; Origins = new[] { "https://chat.acme.com" } for a mapped chat host
});
followUps.OpenChatRequested += (_, _) => ShowChatPanel();

await ChatView.StartAsync(chatUrl, new BusymateChatOptions { FollowUps = followUps /* , Identity, Microphone ... */ });
Launcher.FollowUps = followUps;   // WPF: BusymateLauncherView; WinForms: BusymateLauncher
```

Create `BusymateFollowUps` on the UI thread: its events fire there. Using the SDK without the helper controls: `await followUps.AttachAsync(webView.CoreWebView2)` before the first navigation, and build the chat URL with `followUps.SeedChatUrl(url)`.

## The channel

| Direction | What |
|---|---|
| page to app | `window.BusymateEvents.postMessage(string)`, a plain string through `chrome.webview.postMessage`. Handled: `support.chat.v1.unread` `{n, t, at}` and `support.chat.v1.identity` `{v}` (the visitor token). |
| app to page | `support.chat.v1.open`, sent with `PostWebMessageAsString` and re-dispatched by the injected script as `window.postMessage({type:"support.chat.v1.open"}, location.origin)`. The chat then shows the newest message. If the page is still loading, the open waits for its first valid message. |

The script is injected at document creation, only in the top document and only when `self.origin` is in the allow-list. The identity bridge and the microphone adapter use JSON `{ch,data}` envelopes on the same WebView2 channel; they never see these strings and these never see theirs.

Schema (anything else is dropped): `n` an integer 0 to 9999; `t` a string or absent, cut to 80 characters; `at` an ISO-8601 string (at most 40 characters), null or absent; `v` 16 to 2048 characters of `A-Z a-z 0-9 . _ ~ + / = : -`. An `identity` message without `v` is the host-to-frame sign-in offer, not ours.

## With the WebView out of sight

`RefreshUnreadAsync()` sends `POST <chat origin>/api/chat/unread` with `{"a":"<slug>","v":"<token>"}` (`Content-Type: text/plain`, header `X-Busymate-SDK: windows/<version>`, no cookies, no redirects, 8 seconds). `204` means nothing unread; `200 {"n","t","at"}` updates the badge; anything else leaves it as is. It runs by itself when the chat attaches, and when you call `NotifyResume()` (`BusymateChat.NotifyResume()` does it on window re-activation). One small request, no polling, no background work.

## API

| Member | What it does |
|---|---|
| `Unread` / `UnreadChanged` | `BusymateUnread(Count, Preview, At)`; `BadgeText` is the count or "99+". |
| `Teaser` / `TeaserChanged` | The follow-up bubble (the preview), or null. Dismissing it leaves the message unread; a newer message shows it again. |
| `Badge` / `BadgeChanged` | Unread, or the opener's bubble count when larger. |
| `OpenChat()` | The badge or bubble was tapped: asks the host (`OpenChatRequested`) and tells the page to show the newest message. |
| `DismissTeaser()` | The bubble's close control. |
| `RefreshUnreadAsync()`, `NotifyResume()` | Ask the server now. |
| `Reset()` | Sign-out: deletes the token, clears the badge, forgets opener state. |
| `IBusymateStore` | Replace where the token and the opener caps live. |

## Token storage

The visitor token (`bv1.…`, opaque, no personal data) is protected with DPAPI in the current user's scope, with the assistant slug as entropy, and written to `%LOCALAPPDATA%\Busymate.AI\followups\<assistant>.token`. It is never logged. A file that does not open (another user, damaged) is deleted. `BusymateFollowUps.Reset()` deletes it: call it on sign-out.

## Built-in UI

`BusymateLauncherView` (WPF) and `BusymateLauncher` (WinForms): a round chat button with a count badge, the follow-up bubble with a close control. Light and dark (follows the Windows app theme; `Theme = Light | Dark | System`), keyboard operable (Tab, Enter, Space) with a visible focus ring, UI Automation names for Narrator, no animation. Wording: `Texts` (`BusymateLauncherText`). Place it in a corner of your window; it sizes itself.

## Proof on a real machine

1. Run the example with a workspace whose follow-ups can send; open the chat once (the visitor token is stored).
2. Choose **Hide chat (show the launcher)**. Trigger a follow-up (test) for that visitor. Choose **Refresh unread** or bring the window back: the badge and bubble show.
3. Tap the bubble: the chat shows at the newest message and the badge clears.
