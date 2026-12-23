# Webhook Tester

**Last reviewed:** 7 December 2026

A desktop app for seeing exactly what a webhook sender posts. Start it, copy the public
URL, give that URL to any webhook source, and inspect each request as it arrives. It can
also pass requests on to a service running on your own machine.

The public URL comes from a Cloudflare quick tunnel. No Cloudflare account is needed, and
the `cloudflared` program is bundled inside the app.

## Contents

- [Platform support](#platform-support)
- [Quick start](#quick-start)
- [Using the app](#using-the-app)
- [Forwarding](#forwarding)
- [Saved files](#saved-files)
- [Build and publish](#build-and-publish)
- [Update the bundled cloudflared](#update-the-bundled-cloudflared)
- [Security and privacy](#security-and-privacy)
- [Limits and other things to know](#limits-and-other-things-to-know)
- [Project layout](#project-layout)
- [Third-party software](#third-party-software)

## Platform support

| Platform | Status |
|---|---|
| Windows x64 | Supported. This is the platform the app has been built and run on. |
| Mac, Apple Silicon (arm64) | Supported by the code and the build, but **not verified**. Nobody has built or run it on a Mac yet. |
| Linux, Intel Mac, Windows on ARM | Not supported. The build stops with an error, because cloudflared is bundled only for the two platforms above. |

## Quick start

There are no prebuilt downloads yet, so build the app from source. You need the
[.NET 10 SDK](https://dotnet.microsoft.com/download) and an internet connection for the
first build.

```
git clone https://github.com/github4me/webhook-tester.git
cd webhook-tester
dotnet run --project src/WebhookTester.App
```

Then:

1. Wait for the status to show **Connected**. A public
   `https://<random>.trycloudflare.com` URL appears next to it.
2. Click **Copy** and give the URL to your webhook sender.
3. Watch requests appear in the list, newest at the top. Click one to expand it.

To send a test request yourself:

```
curl -X POST "https://<random>.trycloudflare.com/orders?source=test" \
  -H "Content-Type: application/json" \
  -d '{"hello":"world"}'
```

To make a single-file `WebhookTester.exe` that runs without the SDK, see
[Build and publish](#build-and-publish).

## Using the app

### Tunnel bar

The top row shows the tunnel status, the public URL, and the **Copy**, **Restart tunnel**,
and **About** buttons. The local address the app listens on is shown underneath. Requests
sent straight to the local address are captured too.

| Status | Meaning |
|---|---|
| Starting | cloudflared is being unpacked or is opening the tunnel. |
| Connected | The public URL is live. |
| Reconnecting | The network dropped. cloudflared is retrying and keeps the same URL. |
| Disconnected | cloudflared exited after the tunnel had been up. Restarting gives a new URL. |
| Failed | The tunnel never came up. The reason is shown, and the button reads **Retry**. |

### Response sent to senders

- **Respond with:** the status code sent back to every sender, from 200 to 599.
- **Response body:** an optional JSON body sent with that status code. Text that is not
  valid JSON is flagged and sent exactly as typed. No body is sent with status codes
  that do not allow one, such as `204`.

### Request list

- Every request is listed collapsed, with the time, method, path, content type, size,
  and the status code the app replied with.
- A **NEW** badge stays on a request until it is first expanded.
- Expanding a request shows the parsed fields (method, path, sender, query, headers,
  body) and a **Raw** section.
- JSON bodies are formatted, form posts are shown as name and value pairs, and binary
  bodies are reported by size.
- Long lines in the body and **Raw** boxes wrap, so a one-line body can be read and
  selected without scrolling sideways. Copying a selection adds no line breaks where the
  text wraps.

### List actions

| Button | What it does |
|---|---|
| **Pause listening** / **Start listening** | While paused, senders get `503` and nothing is recorded. The URL stays the same. |
| **Expand all** / **Collapse all** | Opens or closes every request. |
| **Clear all** | Removes every captured request, after a confirmation. |
| **Save all...** | Saves every captured request to one JSON file. |
| **Copy raw** and **Save...** (inside a request) | Copies the raw request text, or saves that one request to a JSON file. |

## Forwarding

Forwarding sends a captured request on to another address, usually a service running on
your own machine, and shows what that service returned.

1. Enter an address in the **Forward to** box, for example `http://localhost:8123`.
2. Click **Forward** on any request to send that one request, or turn on **Auto forward**
   at the end of the row to send every request as it arrives.

The result (status code and time taken, or the error) appears on the request. Expanding
the request shows the response headers and body.

What to expect:

- **The original sender is never affected.** It always gets the **Respond with** reply,
  not the reply from the forward address.
- **The method, path, query, headers, and body are kept.** The request path is added
  after any path in the address: `http://localhost:8123/api` plus a request to
  `/hook?x=1` is sent to `http://localhost:8123/api/hook?x=1`. A request to the root
  adds nothing, so it reaches the address exactly as typed: `http://localhost:8123/api/hook`
  plus a request to `/` is sent to `http://localhost:8123/api/hook`, with no `/` added at
  the end. A slash the sender put at the end of its own path is kept.
- **Some headers change.** Connection-level headers such as `Connection` and
  `Transfer-Encoding` are dropped. `Host` becomes the forward address, and the original
  host is sent as `X-Forwarded-Host`. An `Accept-Encoding` header is added so compressed
  responses can be unpacked for display.
- **Redirects are not followed.** A `3xx` response is shown as it was returned.
- **A forward gives up after 30 seconds.** A response body over 10 MB is reported as an
  error.
- **Certificates are not checked for `https` addresses on this machine,** because local
  development certificates are usually untrusted. They are checked for every other host.
- **A request can be forwarded again.** The request keeps the latest result only.
- **A request whose body was refused for size cannot be forwarded.**

About **Auto forward**:

- It is off every time the app starts.
- It is available only while the **Forward to** box holds a valid `http` or `https`
  address, and it switches itself off if the address is cleared or becomes invalid.
- It is unavailable when the address is the app's own local or public URL. Otherwise
  every forward would be captured and forwarded again without end.
- Requests are sent as they arrive, without waiting for earlier ones to finish. During a
  burst, the forward address may receive them out of order.
- Nothing is forwarded while listening is paused, because nothing is captured.

## Saved files

**Save...** writes one request to a file named like `webhook-20261207-204122-POST.json`.
**Save all...** writes every request, oldest first, to a file named like
`webhooks-20261207-204500.json`.

A saved request looks like this (shortened):

```json
{
  "id": "0b6f1f0e-6a52-4c58-9d0c-3f2a9a1c7e41",
  "receivedAt": "2026-12-07T20:41:22.123+11:00",
  "method": "POST",
  "path": "/orders",
  "queryString": "?source=test",
  "query": [{ "name": "source", "value": "test" }],
  "headers": [{ "name": "Content-Type", "value": "application/json" }],
  "senderAddress": "203.0.113.10",
  "contentType": "application/json",
  "bodySize": 17,
  "body": "{\"hello\":\"world\"}",
  "bodyTooLarge": false,
  "raw": "POST /orders?source=test HTTP/1.1 ...",
  "response": { "statusCode": 200, "body": "" },
  "forward": {
    "targetUrl": "http://localhost:8123/orders?source=test",
    "statusCode": 204,
    "durationMs": 12,
    "responseHeaders": [],
    "responseBody": ""
  }
}
```

- Text bodies are saved in `body`. Anything else is saved as base64 in `bodyBase64`.
- `forward` is present only when the request has been forwarded. A failed forward has an
  `error` and no `statusCode`.
- **Save all...** wraps the requests as `{ "exportedAt", "tunnelUrl", "count", "requests" }`.
- Nothing is redacted. See [Security and privacy](#security-and-privacy).

## Build and publish

Requires the .NET 10 SDK and an internet connection for the first build.

```
dotnet build
dotnet run --project src/WebhookTester.App
```

The first build downloads the pinned cloudflared into `artifacts/`, checks its SHA-256
against the value in `build/Cloudflared.props`, and embeds it in the app. `artifacts/` is
not committed.

### Publish for Windows

Requires PowerShell 7 (`pwsh`).

```
pwsh build/publish-win.ps1
```

Produces `artifacts/publish/win-x64/WebhookTester.exe`: one file, with no installer and
no .NET install needed on the machine that runs it. Double-click it to start.

The app is not code-signed, so Windows SmartScreen may show "Windows protected your PC"
the first time. Choose **More info**, then **Run anyway**.

On first launch the bundled cloudflared is unpacked to
`%LOCALAPPDATA%\WebhookTester\cloudflared\<version>\`. Later launches reuse it.

### Publish for Mac (not verified)

```
build/publish-mac.sh
```

Builds an Apple Silicon `.app` and zips it to
`artifacts/publish/osx-arm64/WebhookTester-osx-arm64.zip`. It must be run on a Mac and has
**not been tested**, because it was written without access to one. Expect to adjust it.

The app is signed ad hoc and is not notarised, so the first launch needs right-click,
then **Open**.

## Update the bundled cloudflared

1. Open `build/Cloudflared.props` and change `CloudflaredVersion`.
2. Replace both checksums with the values in that version's release notes at
   <https://github.com/cloudflare/cloudflared/releases>. The Mac value published there
   is the checksum of the `cloudflared` file inside the `.tgz`, which is what the build checks.
3. Delete `artifacts/cloudflared` and build.
4. Run the app and confirm it still reaches **Connected**. The status is read from the
   lines cloudflared prints (see `CloudflaredOutputParser.cs`), and that wording can
   change between versions.

## Security and privacy

- **Anyone with the URL can post to it.** There is no authentication. Do not leave the
  app running unattended.
- **Auto forward passes those requests to your local service.** While it is on, anyone
  with the URL can reach the forward address through the app. Turn it off when you are
  not using it.
- **Saved files are not redacted.** They contain whatever senders put in headers and
  bodies, which can include signatures, tokens, and personal information. Handle them
  accordingly.
- **Nothing is kept between launches.** Requests live in memory until saved or the app
  closes. The forward address and the Auto forward setting are not remembered either.
- **The local listener accepts connections from this machine only.** The tunnel is the
  only way in from outside.

## Limits and other things to know

- **The URL changes** every time the tunnel starts. That is how Cloudflare quick tunnels work.
- **Quick tunnels are for testing.** Cloudflare gives no uptime guarantee and limits
  concurrent requests.
- **Request bodies over 10 MB are refused** with `413`.
- **The list keeps the most recent 1,000 requests or 200 MB of bodies.** Older requests
  are dropped, and the app says so when that happens.
- **Only the first 256 KB of a body is shown** in the window. **Copy raw** and the save
  buttons include all of it.
- **Header order** is the order the listener delivers, not necessarily the order the
  sender wrote. Cloudflare adds its own headers (`Cf-Ray`, `Cf-Connecting-Ip`, and others).
- **The Raw section is rebuilt** from what the listener received. It is not a
  byte-for-byte copy of what was on the wire.
- **A cloudflared config file blocks quick tunnels.** If `config.yml` or `config.yaml`
  exists in `~/.cloudflared`, the app reports it. Rename or move the file.
- **Reconnecting** was confirmed from cloudflared's source, not by cutting a real connection.
- **There are no automated tests** in this repository.

## Project layout

```
src/WebhookTester.Core   request model, listener, forwarder, tunnel management (no UI)
src/WebhookTester.App    Avalonia window and view models
build/                   pinned cloudflared version, build targets, publish scripts
```

## Third-party software

cloudflared is copyright Cloudflare, Inc. and licensed under the Apache License 2.0. It
is included unmodified. The app is built with Avalonia, the .NET Community Toolkit, and
.NET, all under the MIT licence.

The full notice is in the app under **About** and in
`src/WebhookTester.App/Assets/THIRD-PARTY-NOTICES.txt`.
