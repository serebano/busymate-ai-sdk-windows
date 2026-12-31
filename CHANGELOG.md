# Changelog

## Unreleased

- License: the SDK is now MIT. Adds a `LICENSE` file; packages carry it from the next release. No SDK code or wire change.

## 1.1.0

Follow-ups and Openers on Windows (serebano/busymate-ai-src#7676, owner ask 2026-12-02: "The opener must be available for all sdks as followups so any integration will can use it native and web."). Additive: the identity wire v2 (build 2.0.0), the microphone adapter 1.0.0, the contract and every hashed wire file are byte-identical to 1.0.4. Docs: `docs/unread.md`, `docs/openers.md`.

- **Platform.** Target framework moves from `net8.0-windows` (.NET 8 reaches end of support 2026-11-10) to `net10.0-windows` (.NET 10 LTS); CI and `global.json` use the .NET 10 SDK.
- **Channel.** `BusymateFollowUps.AttachAsync(core)` (or `BusymateChatOptions.FollowUps`) adds a document-created script that defines `window.BusymateEvents = { postMessage }` (a plain string over `chrome.webview.postMessage`) in the chat's own origins only (`https://busymate.ai`, `https://<assistant>.busymate.ai`, your chat URL's origin and the exact https origins you list), top document only. The app re-checks the sender's origin from WebView2's `Source`, caps messages at 16 KB, validates the schema and drops unknown types. Handled: `support.chat.v1.unread` `{n, t, at}` and `support.chat.v1.identity` `{v}`. App to page: `support.chat.v1.open` (`PostWebMessageAsString`, re-dispatched by the same script as `window.postMessage({type:"support.chat.v1.open"}, location.origin)`), queued until the page's first valid message of that load. The identity bridge and the microphone adapter keep their JSON `{ch,data}` envelopes on the same WebView2 channel and never see these strings.
- **API.** `BusymateFollowUps` (`Unread`, `Teaser`, `Opener`, `Badge`, events, `RefreshUnreadAsync()`, `NotifyResume()`, `OpenChat()`, `DismissTeaser()`, `SetScreen(key)`, `OpenOpener(replyIndex)`, `DismissOpener()`, `SeedChatUrl(url)`, `Reset()`), `BusymateUnread`, `BusymateOpener`, `BusymateOpenerCaps`.
- **With the WebView out of sight.** `RefreshUnreadAsync()` sends `POST <chat origin>/api/chat/unread` (`text/plain`, `{a, v}`, `X-Busymate-SDK: windows/1.1.0`, no cookies, no redirects, 8 s) on attach and on `NotifyResume()`. No polling, no background work.
- **Token.** The visitor token is protected with DPAPI (current user, bound to the assistant slug), kept in `%LOCALAPPDATA%\Busymate.AI\followups\<assistant>.token`, never logged; a value that does not open is deleted. `IBusymateStore` replaces the storage. New dependency: `System.Security.Cryptography.ProtectedData`.
- **Openers (on by default; `Openers = false` opts out).** `GET <chat origin>/api/openers/v1?a&p&l&r&s=windows&n[&v]` with `If-None-Match`, 200 / 204 / 304, at most 8 KB, no cookies, no redirects; in-memory cache per screen, locale and visit (5 minutes, private answers never cached); caps (one per launch, three a week, none for seven days after a dismiss, the Console's caps win) kept in `%LOCALAPPDATA%\Busymate.AI\followups\<assistant>.caps`; follow-up wins; `delay` trigger (`scroll` and `exit` show at once); events `held`, `shown`, `tapped`, `dismissed` to `POST /api/openers/v1/event`; the next chat URL is seeded with `opener=<id>.<render>` (and `reply=<index>`) once; Testing mode via `OpenersTesting`.
- **Built-in UI.** `Busymate.AI.WinForms.BusymateLauncher` and `Busymate.AI.Wpf.BusymateLauncherView`: chat button with count badge, follow-up bubble with dismiss, one to three opener bubbles with up to four quick replies; light and dark (follows Windows, or `Theme`), keyboard operable with a focus ring, UI Automation names, no animation, strings in `BusymateLauncherText`. Hosts can bind their own UI to `BusymateFollowUps` instead.
- **Example app.** Follow-ups and Openers checkboxes, Home / Plans / Checkout screen buttons, "Hide chat (show the launcher)" and "Refresh unread".
- **Tests.** About 100 new unit tests (message schema and origins, token rules, unread and opener client answers over a fake HTTP handler, opener wire rules, caps, the engine state machine). Windows only: the DPAPI file store round trip.

## 1.0.4

The default hosted chat address is now `https://busymate.ai/chat/w/<assistant>` (default guest chat `https://busymate.ai/chat/w/busyproxy?channel=desktop_sdk&locale=en`), the single chat path across busymate.ai. Existing `/support/<assistant>` addresses keep working: Busymate redirects them permanently and the SDK only checks the origin, so a stored URL needs no migration. The identity wire v2 (build 2.0.0) and the microphone adapter 1.0.0 are unchanged (serebano/busymate-ai-src#6080). Distribution 1.0.3 is skipped on this platform so every Busymate SDK shares one 1.0.4 release.

## 1.0.2

Release packaging: the microphone adapter source (`src/Busymate.AI/BusymateMicrophone.cs` sha256 `4d5d98dd99bfb4c9d92396cf0b413463f3c65d82658ffeaaf285e2d271c2cb89`; adapter 1.0.0, wire 1) is attached to every GitHub release and listed in `SHA256SUMS.txt`; docs link the release (serebano/busymate-ai-src#2156). This repository and its releases are the single source of the adapter; busymate.ai no longer hosts adapter copies. No adapter or bridge code change: the identity wire v2 (build 2.0.0), the microphone adapter 1.0.0, the contract and every hashed wire file are byte-identical to 1.0.1.

## 1.0.1

The default hosted chat URL now uses `channel=desktop_sdk` (`https://busymate.ai/support/busyproxy?channel=desktop_sdk&locale=en`), Busymate's channel for third-party desktop SDK apps (serebano/busymate-ai-src#1849): the chat loads top-level with the normal chat layout, without the Busymate Console title-bar inset, and with the locale applied on the first frame. `desktop` stays reserved for Busymate's own Console app. Documentation, the WPF example defaults and tests are updated. The identity wire (v2, build 2.0.0), the microphone adapter (1.0.0), the contract and every hashed wire file are byte-identical to 1.0.0.

## 1.0.0

First independent Windows distribution: the `Busymate.AI` .NET 8 library on WebView2 with the identity v2 bridge (wire 2, build 2.0.0), the microphone adapter (wire 1, adapter 1.0.0), exact origin allowlisting, WebView2 process-failure recovery and WPF / WinForms helper controls, plus a WPF example app. The wire messages match the iOS and Android SDKs and the hosted chat's bridge client. No legacy v1 identity bridge is provided on Windows. Hosted chat receives updates separately; your desktop app release is needed to install or upgrade native SDK code.
