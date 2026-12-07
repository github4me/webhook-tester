# Webhook Tester

**Last reviewed:** 2 December 2026

A desktop app for seeing exactly what a webhook sender posts. Start it, copy the public
URL, give that URL to any webhook source, and inspect each request as it arrives.

The public URL comes from a Cloudflare quick tunnel. No Cloudflare account is needed.
The `cloudflared` program is bundled inside the app.

## What it does

- Opens a public `https://<random>.trycloudflare.com` URL on launch and shows it with a Copy button.
- Lists every incoming request, newest at the top, collapsed, with a NEW badge until first opened.
- Expands a request to show parsed fields (method, path, sender, query, headers, body) and a Raw section.
- Formats JSON bodies, shows form posts as name and value pairs, and reports binary bodies by size.
- **Respond with:** choose the status code (200 to 599) and an optional JSON body sent back to every sender.
- **Pause listening / Start listening:** while paused, senders get `503` and nothing is recorded. The URL stays the same.
- **Forward to:** enter a local address such as `http://localhost:8123`, then click **Forward** on any request to send it there and see what comes back. Turn on **Auto forward** at the end of the row to send every incoming request there as it arrives.
- **Expand all / Collapse all**, **Clear all**, and **Save** (one request) or **Save all** to a JSON file.

## Run it

Windows: double-click `WebhookTester.exe`. No installer and no .NET install needed.

The app is not code-signed, so Windows SmartScreen may show "Windows protected your PC"
the first time. Choose **More info**, then **Run anyway**.

On first launch the bundled cloudflared is unpacked to
`%LOCALAPPDATA%\WebhookTester\cloudflared\<version>\`. Later launches reuse it.

## Build it

Requires the .NET 10 SDK and an internet connection for the first build.

```
dotnet build
dotnet run --project src/WebhookTester.App
```

The first build downloads the pinned cloudflared into `artifacts/`, checks its SHA-256
against the value in `build/Cloudflared.props`, and embeds it in the app. `artifacts/` is
not committed.

### Publish for Windows

```
pwsh build/publish-win.ps1
```

Produces `artifacts/publish/win-x64/WebhookTester.exe`.

### Publish for Mac (not verified)

`build/publish-mac.sh` builds an Apple Silicon `.app`. It must be run on a Mac and has
**not been tested**, because it was written without access to one. The app code itself
is cross-platform, but treat the Mac build as untried until someone runs it.

## Update the bundled cloudflared

1. Open `build/Cloudflared.props` and change `CloudflaredVersion`.
2. Replace both checksums with the values in that version's release notes at
   <https://github.com/cloudflare/cloudflared/releases>. The Mac value published there
   is the checksum of the `cloudflared` file inside the `.tgz`, which is what the build checks.
3. Delete `artifacts/cloudflared` and build.
4. Run the app and confirm it still reaches **Connected**. The status is read from the
   lines cloudflared prints (see `CloudflaredOutputParser.cs`), and that wording can
   change between versions.

## Things to know

- **The URL changes** every time the tunnel starts. That is how Cloudflare quick tunnels work.
- **Quick tunnels are for testing.** Cloudflare gives no uptime guarantee and limits concurrent requests.
- **Anyone with the URL can post to it.** There is no authentication. Do not leave it running unattended.
- **Nothing is kept between launches.** Requests live in memory until saved or the app closes.
- **Saved files are not redacted.** They contain whatever senders put in headers and bodies, which can include signatures, tokens, and personal information. Handle them accordingly.
- **Header order** is the order the listener delivers, not necessarily the order the sender wrote. Cloudflare adds its own headers (`Cf-Ray`, `Cf-Connecting-Ip`, and others).
- **The Raw section is rebuilt** from what the listener received. It is not a byte-for-byte copy of what was on the wire.
- **Limits:** request bodies over 10 MB are refused with `413`. The list keeps the most recent 1,000 requests or 200 MB of bodies. Only the first 256 KB of a body is shown in the window; Copy raw and Save include all of it.
- **Forwarding** is manual unless **Auto forward** is on, and never changes what the original sender received. Auto forward starts off on every launch, sends requests as they arrive without waiting for earlier ones to finish, and is unavailable when the address is the app's own URL. For `https` addresses on this machine the certificate is not checked. Forwarded requests add an `Accept-Encoding` header so compressed responses can be unpacked for display. A forward gives up after 30 seconds.
- **A cloudflared config file blocks quick tunnels.** If `config.yml` or `config.yaml` exists in `~/.cloudflared`, the app reports it. Rename or move the file.
- **Reconnecting** means the network dropped and cloudflared is retrying with the same URL. This state was confirmed from cloudflared's source, not by cutting a real connection.
- There are no automated tests in this repository.

## Layout

```
src/WebhookTester.Core   request model, listener, forwarder, tunnel management (no UI)
src/WebhookTester.App    Avalonia window and view models
build/                   pinned cloudflared version, build targets, publish scripts
```

## Third-party software

cloudflared is copyright Cloudflare, Inc. and licensed under the Apache License 2.0.
The full notice is in the app under **About** and in
`src/WebhookTester.App/Assets/THIRD-PARTY-NOTICES.txt`.
