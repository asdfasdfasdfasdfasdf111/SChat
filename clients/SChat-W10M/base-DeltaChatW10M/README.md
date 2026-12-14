# DeltaChat for Windows 10 Mobile

A [Delta Chat](https://delta.chat) client for Windows 10 Mobile (Lumia and friends,
build 14393 and later), written in C# as a UWP app.

The starting point was the Miranda NG
[DeltaChat protocol plugin](https://github.com/miranda-ng/miranda-ng/tree/master/protocols/DeltaChat).
That plugin is a thin wrapper over the Rust `deltachat-core` C library, and there is no
build of that library for ARM32 Windows 10 Mobile. So this repository contains two
things:

* **`src/DeltaChat.Core`** — the plugin's logic translated to C#, plus a from-scratch
  implementation of the part of deltachat-core it calls: IMAP, SMTP, MIME, OpenPGP with
  Autocrypt, the Delta Chat chat-mail header protocol, SecureJoin, the Autocrypt Setup
  Message, read receipts, reactions, editing and deleting, and a small JSON store.
  It targets `netstandard1.4`, the ceiling for Windows 10 Mobile, and has no dependency
  apart from Portable.BouncyCastle (used only for SHA/AES/RSA/X25519/Ed25519 primitives;
  all OpenPGP packet handling is in `Pgp/`).
* **`src/DeltaChat.W10M`** — the phone UI: chat list, chat view with bubbles, reply,
  reactions, files, groups, contact verification with QR codes (shown and scanned),
  settings, live tiles, toasts and background fetching.

It talks to current Delta Chat (tested against Delta Chat core 2.60 through
`deltachat-rpc-server`) and to GnuPG.

## Status

Working, verified end to end against a genuine Delta Chat peer over a chatmail relay
(`nine.testrun.org`) with a Gmail account on this side:

* sign in with address and password, or with a `DCACCOUNT:` / `DCLOGIN:` code
* first contact via SecureJoin (paste or scan the other side's invite link / QR, or show
  your own) — the contact ends up *verified* on both sides
* end-to-end encrypted 1:1 and group chats in both directions, with padlocks and
  read receipts
* reactions, edits, "delete for everyone", forwarding, files and images
* Autocrypt Setup Message export/import (key transfer to/from another Delta Chat)
* **"Add second device"**: import a whole account — address, key, contacts and chats —
  from another Delta Chat over the local Wi-Fi, by scanning or pasting its
  Settings → Add Second Device code (`DCBACKUP…`). Verified end to end against genuine
  Delta Chat 2.60, including a real Android phone as the source.
* background fetching (15-minute timer, or a held extended-execution session on
  "always")
* **Interface languages**: English, Russian, Ukrainian and Hebrew — the last mirrors the
  whole layout right-to-left. Chosen in Settings → Language.

Not done: calls, webxdc apps, multi-account, IMAP folder configuration beyond INBOX
and the spam folder, and anything else the Miranda plugin does not do either.

### Add second device — what it involves

Delta Chat transfers the backup over **iroh** (a QUIC connection authenticated by the
device's node key, with an iroh "disco" ping first), and Windows 10 Mobile has none of
that stack — no QUIC, no TLS 1.3, and no SQLite to read the account it hands over. So
`DeltaChat.Core/Transfer` and `DeltaChat.Core/Tls` implement, on top of a UDP/TCP socket
and BouncyCastle primitives:

* **TLS 1.3** (RFC 8446) — the full 1-RTT handshake with X25519, AES-GCM records and
  certificate verification, used both for the QUIC transfer and (see below) for chatmail
  relays that no longer accept TLS 1.2;
* **QUIC** (RFC 9000/9001) — enough of a client to fetch one stream: the handshake over
  Initial/Handshake packets, 1-RTT with header protection, ACKs, loss recovery and
  flow-control pacing so a phone-sized receiver is not overrun;
* **iroh** node identity — the libp2p-style self-signed node-key certificate and the
  "disco" crypto_box ping/pong (X25519 + HChaCha20 + XChaCha20-Poly1305, all by hand);
* a read-only **SQLite** file reader, to turn the `dc_database_backup.sqlite` the peer
  sends into this app's own store (contacts with their keys and verification, chats,
  messages, reactions).

Both devices must be on the same Wi-Fi with client-to-client traffic allowed (no AP
isolation). The manifest declares `privateNetworkClientServer` for it.

## Building

You build on a Windows PC with Visual Studio 2022; the phone only ever runs the finished
package. In short:

```
git clone <this repo>  &&  cd DeltaChat-W10M
build.cmd                     Release ARM  -> the .appx for the phone
build.cmd Debug x86           Debug x86    -> run it on the desktop for a quick look
```

That's the whole build. The rest of this section is the detail behind it.

### 1. Prerequisites

* **Windows 10 or 11** (x64).
* **Visual Studio 2022** (Community is fine). In the VS Installer, on the **Workloads**
  tab enable **Universal Windows Platform development**. Then on the **Individual
  components** tab make sure these are ticked:
  * **Windows 10 SDK (10.0.19041.0)** — the target SDK the project builds against.
  * **Windows 10 SDK (10.0.14393.0)** — the minimum version the app supports; its headers
    must be present even though the build targets 19041.
  * **C++ (v143) Universal Windows Platform tools** and **.NET Native** — needed for the
    Release ARM build (.NET Native compiles the ARM package ahead-of-time).
  `build.cmd` finds MSBuild automatically under any 2022 edition (Enterprise,
  Professional, Community or Build Tools).
* **.NET SDK 9.0** (`dotnet`), only if you want to run the tests in `tools/CoreTests`.
  Not needed to build the app itself.
* **PowerShell** (built in) — `build.cmd` uses it to generate the icons and the signing
  certificate on the first run.

### 2. First build

From a normal command prompt in the repo root:

```
build.cmd
```

The first time, `build.cmd` does two one-off setup steps automatically:

* **Icons** — runs `tools/make-assets.ps1` to draw the app tiles/logos into
  `src/DeltaChat.W10M/Assets/*.png`.
* **Signing certificate** — runs `tools/make-cert.ps1` to create a self-signed
  certificate (subject `CN=DeltaChatW10M`, matching the manifest's `Publisher`) and save
  it as `src/DeltaChat.W10M/DeltaChat.W10M_TemporaryKey.pfx`. This is what signs the
  sideload package; keep it out of source control (it is in `.gitignore`).

Then it restores NuGet packages and builds. When it finishes you'll see:

```
Package is under ...\src\DeltaChat.W10M\AppPackages\
```

and the package itself at:

```
src\DeltaChat.W10M\AppPackages\DeltaChat.W10M_<version>_ARM_Test\
    DeltaChat.W10M_<version>_ARM.appx          <- the app
    DeltaChat.W10M_<version>_ARM.cer           <- the signing certificate to trust
    Dependencies\ARM\Microsoft.NET.Native.*.appx   <- .NET Native runtime (install once)
    Add-AppDevPackage.ps1 / Install.ps1        <- helper installers
```

### 3. Choosing configuration and platform

```
build.cmd [Configuration] [Platform]
```

| Command | Output | Use |
|---|---|---|
| `build.cmd` | Release **ARM**, .NET Native | the real package for a Lumia / Windows 10 Mobile phone |
| `build.cmd Debug x86` | Debug **x86** | run and debug on the desktop (fastest edit-run loop) |
| `build.cmd Release x64` | Release **x64** | a desktop package |

Defaults are `Release ARM`. Phones are ARM32, so the phone package must be **ARM**.

### 4. Versioning

Every build **auto-increments the patch (third) digit** of the version in
`Package.appxmanifest` (`1.0.1.0`, `1.0.2.0`, …). This is deliberate: Windows refuses to
re-register a sideloaded package at a version it already has, so a fresh number each build
lets you upgrade in place without uninstalling (which would wipe the account and key).
To build **without** changing the version, prefix the command:

```
set NOBUMP=1 && build.cmd
```

You can also set the version by hand in `src/DeltaChat.W10M/Package.appxmanifest`
(`<Identity … Version="x.y.z.0">`) — `tools/bump-version.ps1` only ever touches that one
`<Identity>` attribute, never the `MinVersion`/`MaxVersionTested` numbers.

### 5. Installing on the phone

On the phone, once:

1. **Settings → Update & security → For developers → Developer mode.**

Then, either from the phone or from the PC:

**From the phone (copy the files over):**
1. Copy the whole `DeltaChat.W10M_<version>_ARM_Test` folder to the phone (USB / SD card).
2. Open the **`.cer`** file and install it to *Local Machine → Trusted Root/People* so the
   phone trusts the sideload signature.
3. If this is the first .NET Native 1.7 app on the device, open each file in
   `Dependencies\ARM\` once.
4. Open the **`.appx`** to install. Later versions install straight over the old one and
   keep your data — do **not** uninstall first, or you lose the encryption key.

**From the PC (recommended, no file juggling):** with the phone connected and unlocked,

```
WinAppDeployCmd install -file "src\DeltaChat.W10M\AppPackages\DeltaChat.W10M_<version>_ARM_Test\DeltaChat.W10M_<version>_ARM.appx" -ip <phone-ip>
```

(`WinAppDeployCmd` ships with the Windows 10 SDK; the phone's IP is under Settings →
Update & security → For developers → Device discovery / Device Portal.) Or use the phone's
**Device Portal** web UI (*Apps → Install app*) to upload the `.appx` and its
dependencies.

### 6. Running on the desktop (quick look)

`build.cmd Debug x86` produces a package you can register and run on the PC without a
phone. The fastest loop is to open `DeltaChat.W10M.sln` in Visual Studio, set the startup
project to **DeltaChat.W10M**, the configuration to **Debug / x86**, and press F5 — it
deploys to the local machine and attaches the debugger. (It's a UWP app, so it runs in the
desktop's app container; networking, background tasks and the QR camera behave as on the
phone.)

### 7. Troubleshooting

* **"Could not find MSBuild"** — the *Universal Windows Platform development* workload
  isn't installed, or you have a non-2022 Visual Studio. Install the workload.
* **Errors mentioning `10.0.14393`** — the 14393 SDK component is missing (see
  Prerequisites); the build needs its headers for the minimum-version target.
* **The ARM build fails only in the ".NET Native" / "Generating native code" step** —
  the .NET Native and C++ UWP components aren't installed. x86/x64 builds don't need them.
* **`Add-AppxPackage … 0x80073CFB (already installed)`** when re-registering the same
  version on the desktop — bump the version (just run `build.cmd` again) or
  `Remove-AppxPackage` first. Removing wipes the app's data.
* **File locked / "being used by another process"** during build — the app is still
  running; close it (`taskkill /IM DeltaChat.W10M.exe /F`) and rebuild.

## Notes on talking to today's Delta Chat

Things learned the hard way while making this interoperate with Delta Chat 2.x; they
explain some choices in `Sync/`:

* Chatmail relays refuse unencrypted mail. The only plaintext they let through is the
  SecureJoin `vc-request`, and only in the exact shape Delta Chat sends it (a
  `multipart/mixed` with a single `text/plain` part). Delta Chat 2.x will also not
  write an unencrypted message to a contact whose key it does not have. So the first
  contact between two accounts practically has to be a QR/invite-link SecureJoin,
  which is why the app pushes the "Verify contact" flow before "New chat by address".
* Delta Chat 2.x puts its `Autocrypt` header only inside the encrypted part. The
  receiver has to try the inner header's key for signature verification.
* On SecureJoin steps Delta Chat looks in `Autocrypt-Gossip` for the recipient's own
  key and checks the OpenPGP *Intended Recipient* signature subpacket; both are
  therefore always produced.
* Gmail files the relay's handshake and first messages under Spam. The IMAP loop
  looks for the `\Junk` folder (LIST special-use, falling back to names) and moves
  chat mail it finds there back to INBOX. A Gmail filter "from contains
  `nine.testrun.org` → never send to spam" avoids the round trip entirely.
* Root certificates: Windows 10 Mobile's store predates Let's Encrypt's ISRG roots,
  so both are declared in the manifest (`Assets/Certificates`) and installed with the
  app.
* TLS 1.3: chatmail relays (`nine.testrun.org` and others) no longer accept TLS 1.2,
  which is all Windows 10 Mobile's Schannel speaks. When the system handshake fails the
  connection is remade in the clear and the library's own TLS 1.3 (`Tls/`) runs over it;
  a Settings toggle forces it. The trust decision is still the phone's certificate store
  (plus the built-in ISRG anchors) via `PlatformCertificateVerifier`.
* The UDP receive loop must survive a Windows ICMP "connection reset" (WSAECONNRESET
  from a port-unreachable): left unhandled it kills the socket read and the QUIC transfer
  stalls silently. Disable `SIO_UDP_CONNRESET` and keep reading.

## Layout

```
src/DeltaChat.Core/
  Pgp/        OpenPGP: packets, keys (Ed25519 + Cv25519), signatures, PKESK/SEIPD/MDC, armor, S2K
  Mime/       MIME parser and writer, charsets, RFC 2047/2231, addresses
  Imap/       IMAP session (STARTTLS, IDLE, UID FETCH/STORE/MOVE, LIST special-use)
  Smtp/       SMTP session (STARTTLS, AUTH PLAIN/LOGIN)
  Autocrypt/  Autocrypt header, peerstate rules, gossip
  Sync/       MimeFactory (outgoing), ParsedMail + Receiver (incoming), SecureJoin, Scheduler
  Tls/        TLS 1.3 client + record layer, certificate checks, bundled ISRG anchors
  Transfer/   "Add second device": iroh disco + node-key TLS, QUIC, backup receive + import
  Storage/    JSON files per table in the account directory, blobs, SQLite reader
  Model/      Contact / Chat / Msg / Peerstate with deltachat-core's numeric constants
  DcContext*  the public API, one method per dc_* function the Miranda plugin used
  Net/        connection abstractions (the UWP head supplies StreamSocket and DatagramSocket)
src/DeltaChat.W10M/
  Views/      Login, Main (chat list), Chat, NewChat, Group, Qr, QrScan, Settings
  Platform/   Session, StreamSocket/DatagramSocket factories, cert verifier, toasts, tiles, ...
  Strings/    en-US, ru, uk (Ukrainian), he (Hebrew, right-to-left) resources
tools/
  CoreTests/  self-contained tests (dotnet run --project tools/CoreTests), plus modes:
              online / invite / mutual (SecureJoin against a genuine peer, all directions),
              backup (Add-Second-Device receive+import), tls, inspect, keytest, keydecrypt
  interop/    the genuine-Delta-Chat side of each test (deltachat-rpc-client):
              dc_peer.py (online), dc_join.py / dc_mutual.py (SecureJoin), dc_provide.py (backup)
  bump-version.ps1, make-cert.ps1, make-assets.ps1, make-strings.py
```

## Tests

```
dotnet run --project tools/CoreTests            # OpenPGP + loopback protocol tests
```

The interop tests need two accounts (chatmail accounts from `nine.testrun.org` work well —
`curl -X POST https://nine.testrun.org/new` gives one), plus `deltachat-rpc-server` on
`PATH` (or in `$DELTACHAT_RPC_SERVER`) and `pip install deltachat-rpc-client`. Run the
genuine-Delta-Chat side and our side together, e.g. the everyday message/receipt/group test:

```
python tools/interop/dc_peer.py <accountsDir> <dcAddr> <dcPassword> <ourAddr> <handoffDir>
dotnet run --project tools/CoreTests -- online <dataDir> <ourAddr> <ourPassword> <dcAddr>
```

SecureJoin in every direction (our app as joiner, inviter, and both scanning at once):

```
# our app is the inviter, genuine Delta Chat scans our QR:
python tools/interop/dc_join.py   <accDir> <dcAddr> <dcPw> <ourAddr> <handoff>
dotnet run --project tools/CoreTests -- invite  <dataDir> <ourAddr> <ourPw> <dcAddr> <handoff>

# both invite and scan each other simultaneously:
python tools/interop/dc_mutual.py <accDir> <dcAddr> <dcPw> <ourAddr> <handoff>
dotnet run --project tools/CoreTests -- mutual  <dataDir> <ourAddr> <ourPw> <dcAddr> <handoff>
```

The "Add second device" transfer can be exercised against a genuine Delta Chat too:

```
python tools/interop/dc_provide.py <accountsDir> qr.txt      # prints a DCBACKUP code to qr.txt
dotnet run --project tools/CoreTests -- backup <outDir> @qr.txt
```

`backup` receives the account and imports it, then connects with the imported settings.
The managed TLS 1.3 client alone can be checked against any server with
`CoreTests tls <host> <port> [starttls-imap|starttls-smtp]`. When both the provider and
the receiver run on one multi-homed machine, loopback packet loss makes the QUIC transfer
flaky; set `DCBACKUP_PIN_HOST=<addr>` to pin the receiver to one clean address, or (the
real scenario) run the two sides on separate devices on the same Wi-Fi.

## License

GPL-2.0-or-later, like the Miranda NG plugin it is derived from. See `LICENSE`.
