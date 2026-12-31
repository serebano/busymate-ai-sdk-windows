# Busymate AI SDK for Windows — 1.1.0

## What it is for

This repository is for developers of **Windows apps in .NET** (WPF or WinForms). With it, your app shows your Busymate AI assistant's chat inside its own window. People ask in your app; the assistant answers from what you gave it about your business, and your team can take over the conversation. If your users sign in to your app, the chat can know who they are.

You need a Busymate AI workspace. [Try it with your website address](https://busymate.ai/try?utm_source=github&utm_medium=readme&utm_campaign=busymate-ai-sdk-windows), without signing up.

## What is in it

Official independent Windows library for Busymate AI hosted chat in Microsoft Edge WebView2. `Busymate.AI` is a .NET 10 (`net10.0-windows`) library with `BusymateBridge` (identity wire v2, immutable build 2.0.0), `BusymateMicrophone` (wire 1, adapter 1.0.0), follow-ups (unread badge and message bubble) and proactive openers, exact origin allowlisting, WebView2 process-failure recovery, and WPF / WinForms helper controls. Windows has no legacy v1 identity bridge; use v2.

## Install

The versioned package is the `Busymate.AI.1.1.0.nupkg` attached to the [1.1.0 GitHub release](https://github.com/serebano/busymate-ai-sdk-windows/releases/tag/1.1.0). It is not published to nuget.org. Use it from a local package source:

```sh
mkdir packages
# download Busymate.AI.1.1.0.nupkg from the release into ./packages
dotnet nuget add source ./packages --name busymate-local
dotnet add package Busymate.AI --version 1.1.0
```

You can also reference the source: clone this repository at the **1.1.0** tag and add a `ProjectReference` to `src/Busymate.AI/Busymate.AI.csproj`.

Requirements: Windows 10/11 desktop app targeting `net10.0-windows`; the [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) installed (Windows 11 ships it); package dependency `Microsoft.Web.WebView2` 1.0.2903.40 or a compatible newer version.

## Integrate

The quickest path is the WPF helper control (`Busymate.AI.Wpf.BusymateChatView`) or the WinForms one (`Busymate.AI.WinForms.BusymateChatPanel`):

```csharp
using Busymate.AI;

await ChatView.StartAsync(
    new Uri("https://busymate.ai/chat/w/acme?channel=desktop_sdk&locale=en"),
    new BusymateChatOptions
    {
        // null = guest chat, no identity bridge
        Identity = new BusymateBridge.Config
        {
            Assistant = "acme",
            Origins = new[] { "https://busymate.ai", "https://support.acme.com" },
            Account = () => session.UserIdOrNull,
            Mint = (request, ct) => backend.MintBusymateAsync(request, ct), // YOUR authenticated backend
            OnClose = () => HideChat(),
        },
        Microphone = new BusymateMicrophone.Options
        {
            Origins = BusymateOrigins.ForAssistant("acme", new[] { "https://busymate.ai", "https://support.acme.com" }),
        },
    });
```

The control creates the WebView2 with a per-user data folder, installs both bridges **before the first navigation**, keeps top-level navigation on trusted origins, denies camera, recovers from renderer and browser process failures, and reports window re-activation as `resume`. On an existing `CoreWebView2`, call `BusymateChat.AttachAsync(core, options)` before `Navigate`, or install the pieces yourself with `BusymateBridge.InstallAsync` and `BusymateMicrophone.InstallAsync`.

1. Read [identity and authentication](docs/identity.md).
2. Configure the [complete SDK reference](docs/configuration.md).
3. Follow [microphone and voice integration](docs/microphone.md).
4. Validate on real Windows machines using the acceptance checklist.

The default guest route is `https://busymate.ai/chat/w/busyproxy?channel=desktop_sdk&locale=en`. `desktop_sdk` is the hosted product's channel for third-party desktop apps built on the official desktop SDKs: the chat loads as the window's top-level page with no parent frame, uses the normal chat layout (no Busymate Console title-bar inset), applies `locale` on the first frame, and Inbox sessions are labelled "Desktop app (SDK)". Do not use `desktop`, which is reserved for Busymate's own Console app, or `embed`, which requires an allow-listed parent web page and refuses a top-level window. Human integration guide: [busymate.ai/docs/guides/windows-sdk](https://busymate.ai/docs/guides/windows-sdk?utm_source=github&utm_medium=readme&utm_campaign=busymate-ai-sdk-windows).

## Follow-ups and openers

A follow-up from the mate shows as a badge and a message bubble on your app's own button, even while the chat is not on screen; an opener is a proactive first message for the screen the person is on, set in the Console. Both are on by default (`Openers = false` opts out of openers) and use one object:

```csharp
var followUps = new BusymateFollowUps(new BusymateFollowUpsOptions { Assistant = "acme" });
// BusymateChatOptions { FollowUps = followUps, ... } attaches it with the chat.
Launcher.FollowUps = followUps;            // BusymateLauncherView (WPF) or BusymateLauncher (WinForms)
followUps.OpenChatRequested += (_, _) => ShowChat();
followUps.SetScreen("Plans");              // when the visible screen changes
```

Guides: [docs/unread.md](docs/unread.md) and [docs/openers.md](docs/openers.md). Hosts can bind their own UI to `followUps.Badge`, `Teaser` and `Opener`.

## Run the example

[`example-app/Busymate.AI.Example.Wpf`](example-app/README.md) is a WPF app with a settings panel (chat URL, locale, origins, guest vs identity mint callback, microphone on/off, native consent dialog, close/ready handlers, navigation restriction) and a callbacks log. On Windows with the .NET 10 SDK:

```sh
dotnet run --project example-app/Busymate.AI.Example.Wpf
```

## Download the adapter

`BusymateMicrophone.cs` (microphone adapter 1.0.0, wire 1) ships in this SDK and is attached to every GitHub release, with `SHA256SUMS.txt`:

- Latest release: https://github.com/serebano/busymate-ai-sdk-windows/releases/latest/download/BusymateMicrophone.cs
- Pinned, SDK 1.0.4: https://github.com/serebano/busymate-ai-sdk-windows/releases/download/1.0.4/BusymateMicrophone.cs
- Checksums: https://github.com/serebano/busymate-ai-sdk-windows/releases/download/1.0.4/SHA256SUMS.txt (`shasum -a 256 -c SHA256SUMS.txt --ignore-missing`)

This repository and its releases are the only source of the adapter. busymate.ai no longer publishes adapter copies; its legacy `https://busymate.ai/sdk/microphone/1.0.0/` files stay frozen for existing integrations.

The SDK installs the adapter itself; the standalone file is for audit and vendoring.

## Build and versions

On Windows with the .NET 10 SDK: `python scripts/verify-release.py`, then `dotnet build src/Busymate.AI/Busymate.AI.csproj -c Release`, `dotnet build example-app/Busymate.AI.Example.Wpf/Busymate.AI.Example.Wpf.csproj -c Release`, `dotnet test tests/Busymate.AI.Tests/Busymate.AI.Tests.csproj -c Release` and `dotnet pack src/Busymate.AI/Busymate.AI.csproj -c Release -o artifacts`. The `sdk-check` CI job runs on our own Linux runner (there is no Windows runner, and GitHub-hosted runners are not used): it cross-builds the same projects with `EnableWindowsTargeting`, compiles the unit tests without executing them (they need the Windows Desktop runtime), packs and uploads the `.nupkg` and the published example. Run `dotnet test` on a Windows machine before every release. CI does not unit-test the bridge logic at run time; it does not drive a live WebView2, the Windows microphone privacy switches or a microphone. Those need a real Windows machine (see the checklist in [docs/microphone.md](docs/microphone.md)).

Distribution 1.1.0 differs from identity wire 2/build 2.0.0 and microphone wire 1/adapter 1.0.0. The [release manifest](release-manifest.json) pins the source hashes of the wire files and the contract. This repo owns Windows SDK releases. See the [changelog](CHANGELOG.md) and the [v2 wire contract](CONTRACT-v2.md).

**Release process.** Every release attaches each `adapterAssets` file of the [release manifest](release-manifest.json) under its basename, plus `SHA256SUMS.txt` covering every attached asset; `scripts/verify-release.py` checks the adapter hashes.

## Part of Busymate AI

[Busymate AI](https://busymate.ai?utm_source=github&utm_medium=readme&utm_campaign=busymate-ai-sdk-windows) gives a business its own AI assistant. It answers customers on the website, in messaging apps, by email and inside the business's own apps, and hands over to a person when one is needed. The product itself is closed source; these are its public repositories:

- **Start here:** [busymate-ai](https://github.com/serebano/busymate-ai), with what the product is, issues and discussions
- **SDKs:** [Web](https://github.com/serebano/busymate-ai-sdk-web) · [iOS](https://github.com/serebano/busymate-ai-sdk-ios) · [Android](https://github.com/serebano/busymate-ai-sdk-android) · [macOS](https://github.com/serebano/busymate-ai-sdk-macos) · **Windows** (this one) · [Linux](https://github.com/serebano/busymate-ai-sdk-linux) · [Electron](https://github.com/serebano/busymate-ai-sdk-electron) · [Tauri](https://github.com/serebano/busymate-ai-sdk-tauri) · [Verify](https://github.com/serebano/busymate-ai-sdk-verify)
- **Plugins for AI apps:** [Claude](https://github.com/serebano/busymate-ai-plugin-anthropic) · [ChatGPT and Codex](https://github.com/serebano/busymate-ai-plugin-openai)
- **Integrations and apps:** [Shopify app](https://github.com/serebano/busymate-ai-connector-shopify) · [Desktop app downloads](https://github.com/serebano/busymate-ai-desktop)

[Documentation](https://busymate.ai/docs?utm_source=github&utm_medium=readme&utm_campaign=busymate-ai-sdk-windows) · [SDK overview](https://busymate.ai/docs/guides/sdks?utm_source=github&utm_medium=readme&utm_campaign=busymate-ai-sdk-windows) · [Report a problem](https://github.com/serebano/busymate-ai/issues/new/choose)

## License

[MIT](LICENSE)
