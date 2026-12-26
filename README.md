# Raven for Windows

The native Windows app of [Raven](https://raven-messager.com), a private messenger with no central
server: C#, .NET 8, Windows App SDK 2.5.1 (WinUI 3, Fluent controls). It follows the shared design in
`core/desktop/design/` (`DESIGN.md`, `tokens.json`, `strings.en.json`, mockup) and talks to Raven's
engine only through the JSON contract in `core/desktop/api/API.md`.

The engine (`raven-client`), the background program `raven-node`, the protocol and the shared design
live in the [`raven-core`](https://github.com/Raven-ASHCO/raven-core) repository, included here as a
git submodule at `core/`. Get the code with:

```powershell
git clone --recurse-submodules https://github.com/Raven-ASHCO/raven-windows.git
cd raven-windows
# or, in an existing clone:
git submodule update --init
```

> **Status: in development, version 0.1.0, not independently reviewed, not released yet.**
> `tools/make-release.ps1` (on Windows, or the "Windows package" workflow on GitHub's Windows
> runner) makes `Raven-windows-x64-<version>.zip`: self-contained, installed per user by a script,
> **not signed** (see "Install from the zip"). The `core` submodule is the core's release candidate
> (555be27, raven-core 0.1.1), whose
> release engine has the field-tested ways to reach friends switched on (see `core/README.md`):
> friends on the same network are reached directly, and friends on other networks through Tor by
> default (the first Tor start can take a minute or two), or directly once one of you turns on
> Internet direct or peer-to-peer listening (Windows Firewall may then ask about raven-node again);
> friends keep sealed mail for each other, and groups are on. Raven for Windows has no Bluetooth
> (that is Mac only), and a card's Internet and peer-to-peer addresses are left out (nothing signs
> them; Add a friend says so). CI (`.github/workflows/windows.yml`) builds Raven's engine, the app
> and the tests, and runs them (including the engine tests); the package was built once on Windows
> 11, with the core before 0.1.0, and installed and removed there, but the app has not been tried by
> hand yet (see "Unverified" below).

**Release candidate, round W1 (2026-11-30).** This round was written on a Mac and **was not
compiled or run**: no build, no test run, no screenshots. It was checked by reading and by Python
scripts only; CI's Windows job is its first build.

**Release candidate, round W2 (2026-11-30): the photo and picture screens.** Also written on a Mac
and **not compiled or run** (see "Unverified"). It fixes the findings of an independent review of
round W1 and adds the screens below.

- **Photos in chats:** on in the published version (voice notes and files stay off). The shared
  library has them: the models and API calls, the mock, the strict check every friend's photo
  passes before any decoder (a plain baseline JPEG of at most 1,048,576 bytes and 4,096 px a side,
  the same walk as the Linux and Mac apps), the pixel count of a photo to send read from its header
  (at most 120,000,000 pixels, every frame counted), the rules, and the view models, with tests.
  The screens (round W2): a photo bubble with its states, decoded only near the visible area; the
  photo's own window with Save (a copy drawn again from the pixels, named Photo, the lock checked
  right before writing); sending with the + button, a drop or a paste of a file of this computer or
  of image data only (a link is refused and nothing is fetched), counted from its header before
  any decoder, and a send sheet with a caption.
- **Profile pictures:** on in the published version. The shared library has the check of a
  friend's picture, the store of decoded pictures, Move and zoom's measures and the view model of
  Settings > Your picture. The screens (round W2): friends' pictures and yours in the avatars
  (preview first, then the picture), and Settings > General > Your picture with Choose photo, Move
  and zoom (drag, the wheel, the arrow keys, plus and minus, a Zoom slider, a focus ring and a line
  that says the keys) and Remove picture, asked first.
- **Images in memory:** every decoded photo and picture is kept by one keeper
  (`RavenSession.Media`, a `MediaKeeper`) whose limits count every image kept; every lock drops
  them all at once and closes every photo window and dialog.
- **Tor in the package:** `raven-tor-helper.exe` ships next to `raven-node.exe` (raven-node built
  with its `tor` feature), so friends on other networks are reached through Tor. The package has not
  been built on Windows since.
- **Lock:** a lock from any source shows the Locked screen before the app asks the engine anything
  more: Lock now, the tray, Settings, the terminal app or another program (the poll says locked),
  or a call answered `PROFILE_LOCKED`. Every open dialog and popup closes first. The Locked screen
  then asks which lock holds Raven: under Lock v2 (`profile.state` says `lock_v2`; lab builds only
  so far, the gate is shut in release builds) its Unlock is `lock.unlock`, with the Raven
  passphrase, never `privacy.unlock`, and an Unlock that leaves Raven locked says so.

## Layout

| Path | What |
|---|---|
| `Raven.Windows.sln` | Solution: app, core library, tests (platforms x64 / x86 / ARM64) |
| `Directory.Build.props` | Shared settings (nullable on, C# 12, English-only satellites) |
| `Directory.Packages.props` | **All package versions, pinned**: Microsoft.WindowsAppSDK 2.5.1, Microsoft.Windows.SDK.BuildTools 10.0.28000.2705; tests: Microsoft.NET.Test.Sdk 17.14.1, MSTest.TestAdapter / MSTest.TestFramework 3.11.1. Nothing else. |
| `src/Raven.Windows.Core/` | UI-free core (plain `net8.0`, so its tests run on any OS): `IRavenEngine` + typed wrappers (`RavenApi`), `BackgroundEngine` (keeps engine calls off the UI thread), the JSON envelope, models, `RavenClientEngine` (Raven's engine, `raven_client.dll`, through P/Invoke), `EngineChoice` (engine or demo), `MockRaven` + `SecurityWords` (debug only), string table (`Loc`), sanitiser, relative times, presenters (avatar rule, status line, tick text, ticker), the tray menu and its breathing (`TrayMenu`, `TrayBreath`), check-words session (words or old code), typed-word tokenizer and the old code in groups of four, motion tokens, `AppIdentity` (the app id), the open source licences the package carries (`Licences/`: `LicenceFolder`, the list, the runtimes' `.nuspec`), photos and profile pictures without WinUI (`Media/`: the strict JPEG check, the header count of a photo to send, the rules, `MediaKeeper`, `PhotoSender`; their view models in `ViewModels/`; their texts in `Text/strings.windows.json`) |
| `src/Raven.Windows/` | The WinUI 3 app (`Raven.exe`): `Program.cs` (single instance, AppUserModelID), `App`, `MainWindow`, `Views/` (Welcome, Setup, Shell, Chat with sending a photo in `ChatView.SendPhoto.cs`, a photo's own window `PhotoWindow.cs`, Network, Check network, Security, Settings with About's open source licences in `SettingsPage.Licences.cs`, Locked, Error), `Dialogs/` (Add a friend, Check words, Message details, Erase, Quit, Consent, Restart the background program, a friend's Routes, New group, Members, Security words, a piece's licence texts, the photo send sheet, Move and zoom), `Controls/` (friend and group rows, avatar, path chip, tick and group ring, Calm switch, segmented control, lock glyph, steps bar, word grid, photo bubble, the Your picture card), `Views/GroupChatView.cs`, `Helpers/` (motion, tray icon, Win32 window helpers, `{h:Str}` markup extension, `Pixels`: decoding, encoding and the upright photo), `Services/RavenSession` (event pump, cached settings, node, privacy and Lock v2 state, the image keeper, Your picture), `Services/AvatarPictures` (the pictures in the avatars), `Themes/` |
| `src/Raven.Windows.Core/ViewModels/` | UI-free view models of the Network screens (`NetworkViewModel`, `NetworkCheckViewModel`, `ContactRoutesViewModel`, `SecurityViewModel`, `LockViewModel`); the pages render their state, the tests drive them on MockRaven |
| `src/Raven.Windows/Themes/` | `Light.xaml`, `Dark.xaml` (colours from `tokens.json`), `Raven.xaml` (theme dictionaries incl. high contrast, spacing, radii, layout, Segoe UI Variable / Cascadia Mono type, named styles) |
| `src/Raven.Windows/Assets/` | From `core/desktop/design/assets/`: `RavenMark.png` (= raven-mark-1024), `RavenLogo.png` (= raven-logo-192); generated from them: `Raven.ico` (app/window), `RavenTray.ico` (tray), MSIX tiles; `RavenTrayDim1.ico` / `RavenTrayDim2.ico` (the tray's breathing frames, 80% and 60%, made by `tools/make-tray-frames.py`) |
| `tools/make-tray-frames.py` | Makes the breathing frames from `RavenTray.ico` (Python standard library only) |
| `tools/make-release.ps1` | Builds the downloadable package, `Raven-windows-x64-<version>.zip` and its `.sha256` (see "Install from the zip") |
| `tools/package/` | `install.ps1` and `uninstall.ps1`, the per-user install and removal that go into the zip |
| `INSTALL-Windows.md` | The install guide for people who never installed an unsigned app (also in the zip) |
| `.github/workflows/package.yml` | Builds the package on GitHub's Windows runner (run by hand, or on a `v*` tag) and keeps the zip and the `.sha256` as an artifact |
| `tests/Raven.Windows.Tests/` | MSTest: the real engine (`EngineTests`: `raven_client.dll` on a throwaway profile, incl. the Network, Check and Security view models), the engine wrapper without its library, MockRaven (incl. the privacy operations, error texts and the network ops in release and lab mode), the Network screens' view models (`NetworkViewModelTests`, `NetworkScreensTests`: every way state, consent, restart, NOT_AVAILABLE_YET / CONSENT_NEEDED, Lock v2, routes), path chips and network presenters, verify words and old code (match / typo / mismatch, groups of four, the old-code intro), string keys, sanitiser, envelope, background engine, app id, the files next to Raven.exe (`PackagingTests`), only documentation addresses in this repository (`AddressesTests`), theme tokens, presenters and time phrases, the tray menu and breathing, the page of open source licences (`LicencePageTests`) and the licence files the package carries (`LicencesTests`) |

## Build and run (Windows 10 1809+ / Windows 11)

Needs the .NET 8 SDK (any recent 8.0.x feature band). Visual Studio 2022 17.10+ with the
"Windows application development" workload also works (open `Raven.Windows.sln`, pick x64, F5).

Raven's engine comes from `core/node/` (Rust 1.98, MSVC; see `core/node/crates/raven-client/README.md`):

```powershell
cd core\node
cargo build --release -p raven-client -p raven-node --features raven-node/tor   # raven_client.dll, raven-node.exe, raven-tor-helper.exe for the app
cargo build -p raven-client                                                     # debug raven_client.dll for the engine tests
cd ..\..
dotnet build Raven.Windows.sln -c Debug -p:Platform=x64
$app = ".\src\Raven.Windows\bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\Raven.exe"
& $app                 # Raven's engine on the CLI's profile (%USERPROFILE%\.raven, or RAVEN_DATA_DIR)
& $app --demo          # Debug only: the demo engine (MockRaven), first-run flow
& $app --mock-ready    # Debug only: the demo, straight to the main window
& $app --mock-locked   # Debug only: the demo on the Locked screen (review only)
& $app --mock-lab      # Debug only: the demo, ready, answering the network ops as a developer build with lab switches (and groups)
dotnet test tests\Raven.Windows.Tests\Raven.Windows.Tests.csproj
```

- **The engine next to Raven.exe.** `Raven.Windows.csproj` copies `raven_client.dll`, `raven-node.exe` and
  `raven-tor-helper.exe` (Tor in its own process, built only by raven-node's `tor` feature,
  `--features raven-node/tor`) from `core\node\target\release\` (ARM64:
  `core\node\target\aarch64-pc-windows-msvc\release\`, x86: `core\node\target\i686-pc-windows-msvc\release\`;
  another folder: `-p:RavenEngineDir=<folder>\`) when they exist, to the build output and to a publish alike
  (`PackagingTests`). `RavenClientEngine` loads the library only from its own folder and the safe system
  folders (never the current directory or PATH); without it, or with one of another architecture, every
  call answers `NOT_INITIALIZED` and the app opens on its error screen. The engine starts `raven-node.exe`
  from next to `Raven.exe` (or `RAVEN_NODE_BIN`) when the app needs the background program, and raven-node
  starts `raven-tor-helper.exe` only from its own folder, so the three stay together (without the helper
  raven-node says Tor is not built in this raven). The engine uses the CLI's
  profile, so the app, `raven` and `ash` share one identity and one friends list; a run without
  `RAVEN_DATA_DIR` opens your real profile, exactly as the CLI does.
- **Engine tests.** `EngineTests` call the real `raven_client.dll` with a throwaway profile
  (`RAVEN_DATA_DIR` in the temp folder) and the file-backed secret stores (`RAVEN_*_BACKEND=locked-file`,
  `RAVEN_ALLOW_EPHEMERAL_DATA_DIR=1`, set before the first call), a raven-node pipe name of their own and
  `receive` off: `app.info`, `profile.state`, `identity.create`, `identity.me`, the settings round trip,
  `privacy.*`, `events.poll` beside a call, `BAD_REQUEST`. Release builds of the engine refuse the
  file-backed stores, so the test project copies the **debug** library from `core\node\target\debug\`
  (`-p:RavenEngineTestDir=<folder>\`). Without it the engine tests are inconclusive (skipped);
  `RAVEN_REQUIRE_ENGINE_TESTS=1` (CI) makes that a failure.

- The app builds **unpackaged and self-contained** by default (`WindowsPackageType=None`,
  `WindowsAppSDKSelfContained=true`): nothing to install, `Raven.exe` runs from the output folder.
- **MSIX:** `dotnet build ... -p:Platform=x64 -p:WindowsPackageType=MSIX`, or the "Raven (MSIX
  package)" launch profile in Visual Studio. `Package.appxmanifest` is ready (English resources,
  `runFullTrust`, tiles from the logo); `Publisher="CN=Raven"` is a placeholder that must match the
  signing certificate.
- **App id:** `io.github.raven-ashco.Raven` (`core/desktop/README.md`, "App identity";
  `Raven.Windows.Core/AppIdentity.cs`): the MSIX `Identity Name`, the `app.manifest` assembly
  identity, the single-instance key (`AppInstance.FindOrRegisterForKey`) and, for the unpackaged
  build, the AppUserModelID (`SetCurrentProcessExplicitAppUserModelID`; an MSIX package gets its
  own from the manifest). `AppIdentityTests` checks it against the README table and both manifests.
- The tests (`net8.0`) also run on macOS and Linux: `dotnet test tests/Raven.Windows.Tests` (the engine
  tests need Windows and are skipped there).
- Without `-p:Platform=...` the app project defaults to x64 (WinUI has no AnyCPU build).

## Install from the zip

The package is `Raven-windows-x64-<version>.zip`, with `Raven-windows-x64-<version>.zip.sha256` next
to it. The step-by-step guide for people who never installed an unsigned app is
[`INSTALL-Windows.md`](INSTALL-Windows.md) (also in the zip). In short:

1. Check the SHA-256 (one PowerShell line in the guide), then unzip (Extract All).
2. Right-click `install.ps1` > Run with PowerShell (or `powershell -ExecutionPolicy Bypass -File
   .\install.ps1`). It copies `Raven\` to `%LOCALAPPDATA%\Programs\Raven` and adds Raven to the Start
   menu: no administrator rights, no registry entries, no service, no firewall rule.
3. First start: SmartScreen says "Windows protected your PC" (the app is not signed): More info >
   Run anyway. When Windows Firewall asks about raven-node: Private networks only, Allow access.
4. To remove it: right-click the tray icon > Quit and stop the background program, then run
   `uninstall.ps1` in `%LOCALAPPDATA%\Programs\Raven`. It removes the app and the Start menu entry and
   never deletes Raven's data (`%USERPROFILE%\.raven`); it says where that is and how to erase it.

What the zip holds:

| Path | What |
|---|---|
| `Raven\Raven.exe` | The app, with the .NET 8 and Windows App SDK runtimes next to it (self-contained, unpackaged: nothing else to install, no MSIX) |
| `Raven\raven_client.dll` | Raven's engine (release build) |
| `Raven\raven-node.exe` | The background program. The engine starts the one `RAVEN_NODE_BIN` names, else the one next to `Raven.exe` (its own lookup, `core/node/crates/raven-client/src/node.rs`), so the app needs no setting for it |
| `Raven\raven-tor-helper.exe` | Tor (Arti), which raven-node starts from its own folder |
| `Raven\BUILD-INFO.txt`, `LICENSE`, `NOTICE` | The app and core commits it was built from, and the license |
| `Raven\THIRD-PARTY-LICENSES.txt` | The software of other authors in the engine's three files (several hundred crates, the Rust standard library, SQLite), each piece with its licence text |
| `Raven\third-party-licences.json` | The same list as data, which Settings > About > Open source licences shows (the iPhone, Mac and Linux apps read the same shape) |
| `Raven\third-party-licences\` | The licence files of the Microsoft runtimes next to `Raven.exe` (.NET 8, the Windows App SDK), one folder per package, with the package's `.nuspec` (its id, version, licence and source, which the page names it by) |
| `install.ps1`, `uninstall.ps1`, `INSTALL-Windows.md` | Per-user install and removal (`tools/package/`) and the guide |

There is no Bluetooth in it: raven-node is built without `nearby-radio`, so there is no nearby radio
and no `raven-nearby-helper`, and the build stops if Bluetooth radio code turns up in the engine.

**Making the package** (Windows 10/11 x64 with Rust and its MSVC toolchain, the Visual Studio Build
Tools with C++, the .NET 8 SDK, Python 3 and Git; Windows PowerShell 5.1 or PowerShell 7):

```powershell
git clone --recurse-submodules https://github.com/Raven-ASHCO/raven-windows.git
cd raven-windows
powershell -ExecutionPolicy Bypass -File tools\make-release.ps1   # dist\Raven-windows-x64-<version>.zip + .sha256
```

Or on GitHub: Actions > "Windows package" > Run workflow (or push a `v*` tag); the zip and the
`.sha256` come as the artifact `Raven-windows-x64`. `tools/make-release.ps1`:

- builds the engine with `cargo build --release --locked --target x86_64-pc-windows-msvc
  -p raven-client -p raven-node --features raven-node/tor`, with the C runtime linked statically
  (`+crt-static`: nothing needs `vcruntime140.dll`; `-DynamicCrt` turns that off) and build-machine
  paths rewritten (`--remap-path-prefix` for the user folder, `CARGO_HOME`, `RUSTUP_HOME`, the
  repository and the target folder; MSVC's `/d1trimfile:` for the C code's `__FILE__`);
- writes `THIRD-PARTY-LICENSES.txt`, and the same list as data (`third-party-licences.json`), for
  that engine with raven-core's
  `scripts/release/third_party_licences.py` (Python 3: `py -3`, `python3` or `python`): what cargo
  compiled for the very packages and feature of the build, each piece with its licence text. The
  script stops when a crate has no licence text, and then reads the three built files: every crate
  they name must be in the list. A `core` from before that script stops the build
  (`RAVEN_LICENCES_TOOL` names another copy of it);
- publishes the app self-contained and unpackaged for win-x64 (`WindowsPackageType=None` and
  `WindowsAppSDKSelfContained` as the project already sets them, `--self-contained`, no debug
  symbols), with the engine copied next to `Raven.exe` through `-p:RavenEngineDir`, and keeps only the
  en-US texts of the Windows App SDK runtime: its other language folders (`de-DE\*.mui` and so on,
  which `SatelliteResourceLanguages=en` does not cover) are removed, because Raven is English only and
  Windows falls back to the en-US texts (`-AllLanguages` keeps them all);
- copies the licence files of the Microsoft runtimes that are now next to `Raven.exe` into
  `Raven\third-party-licences\`, each package's `.nuspec` beside them, from the packages
  `Raven.deps.json` names (the NuGet cache or the .NET SDK's `packs` folder), and stops when the
  .NET runtime or the Windows App SDK has none;
- checks the payload and stops on a problem: a missing file, MockRaven, Bluetooth radio code, a
  `.pdb`, an engine binary that is not x64 or needs a Visual C++ runtime DLL, or any file that names
  a folder of the build machine (the user folder or user name, `CARGO_HOME`, `RUSTUP_HOME`, the NuGet
  cache, `TEMP`, the repository); it warns when another file needs a Visual C++ runtime DLL the
  package does not carry;
- writes the zip and `<zip>.sha256` (`<hash>  <name>`); the work folder with the release `Raven.exe`
  is removed afterwards. It runs no Raven program.

The version is `<Version>` in `Directory.Build.props` (a `v*` tag must match it). The engine comes
from the raven-core commit that the `core` submodule points to: to package another raven-core, move
the submodule (`git -C core checkout <commit>`, `git add core`, commit) and build again;
`BUILD-INFO.txt` names both commits. The MSIX option stays for later: an MSIX installs only with a
trusted signature, and there is no code-signing certificate yet.

## What is mocked

- **The engine.** Every build runs on Raven's engine (`RavenClientEngine`: `raven_call` / `raven_free`
  through P/Invoke, UTF-8 both ways, every response freed with `raven_free`, calls on the thread pool
  through `BackgroundEngine`). Debug builds started with `--demo`, `--mock-ready`, `--mock-locked` or `--mock-lab`
  (`EngineChoice`) run on `MockRaven` instead (in-memory, API.md "Mocks"): it answers every operation of
  contract v1 through the real JSON envelope (`Handle(string) -> string`, the shape of `raven_call`).
  Release builds do not contain MockRaven (CI checks the Release core library for its namespace).
- **Demo data:** Ali (verified, in touch), Mina (verified, one waiting message), Rena (not
  verified, old code `Tq7m-29Xa-hKe4`, the same in the macOS and Linux mocks). Your security words
  are the design's demo words (`turtle frog bread wolf paper laptop funnel mango honey wagon`, old
  code `If4x-36FU-omFi`).
- **Demo events,** once, from the first `events.poll` (as in the concept mockup): 1.2 s Ali
  writes; 2.6 s Rena writes; 6 s Raven tries Mina again (retry ring); 10.5 s Mina is back and her
  waiting message gets a signed receipt. A status check (`status_ok`) every 2 s drives the heart.
  Sending to Ali: `send_started` at once, "Sent, not confirmed yet" at 0.7 s, receipt at 1.1 s.
  Sending to someone not in touch: it waits (24 h).
- **Trying Add a friend:** paste any invite or card of the mock format (a card's fields one per line
  or on one line, as Copy gives your own), for example
  `raven:rvn1qnewfriendaddress0123456789abcdefgh:00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff@192.0.2.50:7420`.
  A card in lines (`RAVEN CARD v1`, `address=rvn1...`, optionally `lan=`, `inet=`, `p2p=`) with an
  `inet=` or `p2p=` line answers as a 0.1.0 release engine does: those routes are left out
  (`ignored_routes`), with the engine's `note`, and the dialog shows `add.paste.ignoredRoutes`
  under the card's summary (the engine's own words under Technical details); `--mock-lab` reads
  them as routes, like a debug build with `RAVEN_LAB_TEST_A=1`.
- **Trying Check words** (the app never shows a friend's words; these are demo data):
  Rena's words are `river lime cactus eagle harp potato puzzle elephant fish bracelet` → match.
  Swap two of them or mishear one → "one word doesn't fit" (typo). Type your own words → mismatch.
  The mock uses Raven's draft 256-word list (linked from
  `core/desktop/design/raven-security-words-v1.txt`, debug builds only, SHA-256 pinned by a test).
  **Old code:** "Older Raven? Use the old code instead", then Rena's `Tq7m-29Xa-hKe4` → match
  (Rena is verified, as with the words); anything else → mismatch. Like the engine, the mock ignores
  spaces, separators and invisible characters, folds Persian, Arabic-Indic and full-width digits,
  and compares case-sensitively. Other friends have no old code in the mock (always mismatch).
- **Network** (`Mock/MockRaven.Network.cs`): by default a release build's answers as API.md "Mocks"
  describes them, which is still the state before version 0.1.0 (the real 0.1.0 release engine
  reports Tor, Internet direct, peer-to-peer and the other field-tested ways on):
  LAN direct on, every other way `preview`, a held way refused with `NOT_AVAILABLE_YET`, Lock v2,
  security notices and updates not in this version. `--mock-lab` (tests: `labNetwork: true`) answers
  as a developer build with `RAVEN_LAB_TEST_A`, `..._FRIEND_RELAY`, `..._CUSTODY_HANDOFF`,
  `..._NEARBY`, `..._ROUTE_HINTS`, `..._LOCAL_PROTECTION`, `..._SECURITY_EVENTS` and `..._ADVISORY` set:
  those ways read `off` / `lab` and switch on (WebSocket, proxy, letters, beacon and the other
  protections stay `preview`), `carry_for_friends`, `friends_carry_mine` and `handoff` need
  `agreed: true` (`CONSENT_NEEDED`), Internet direct, p2p, port mapping and the proxy apply at the
  next start (`restart_needed`), and `node.stop` follows the engine's Windows rules: `stopped` for a
  background program this app started, `advice` (`taskkill /F /PID 4242`) for the demo's, which was
  started earlier, `managed` for a login service (tests). Lock v2's demo passphrase is
  `open sesame` (three wrong ones: wait 30 s); Ali's routes in lab mode show what Ali told this
  computer and Mina as a mail friend; there is one demo security notice. Bluetooth nearby reads
  `lab` once switched on, with the Windows note (inactive: public address).
- **Privacy:** `privacy.state` answers `available: false`, and `privacy.lock`, `privacy.unlock`,
  `privacy.encrypt` and `privacy.erase` answer `NOT_AVAILABLE_YET` (erase first checks
  `confirm: "erase"`: `BAD_REQUEST` otherwise). An unknown operation or a missing argument is
  `BAD_REQUEST`.
- **Error messages** in the mock use the wording of `strings.en.json` (`error.*`); a few cases only the
  mock has (your own invite pasted, a friend added twice, a message that no longer exists) keep a mock
  text.
- **Groups** (`Mock/MockRaven.Groups.cs`, API.md "Groups"): lab only, as in the engine. A release mock
  answers `groups.list` with `available: false` (no Groups section) and every other `groups.*` op with
  `NOT_AVAILABLE_YET`. `--mock-lab` has one demo group, "Weekend trip": admin Ali, members you, Mina,
  Rena and Lena (not your friend; her messages are passed on by Ali and say `from_friend: false`, and
  `last_from_friend` follows the newest message, as the engine's). Your messages carry one receipt
  per member: Ali confirms within about a second, Rena a little later, Lena's copy is passed on by Ali
  (`via: relay`) and confirmed after that, Mina's waits (she is away). Four seconds after the first
  look Lena writes once (`group_message`). Create, add, remove, leave, history, send and mark read
  follow the engine's rules and words: 16 members at most, you included (owner decision 2026-10-28);
  only your friends can be added; only the admin adds and removes; the admin can't leave; 8,192 bytes
  of text; `GROUP_*` errors. The lab mock also lists `RAVEN_LAB_GROUPS` and `RAVEN_LAB_HORIZON`.

## How the design is implemented

### Calm (the design chosen on 2026-10-28)

The prototype `concept-1-calm.html` is the spec for look and motion, adapted to WinUI 3 where it
would feel foreign. What changed from the earlier look, and how:

- **Tokens v2** (`tokens.json`): every colour, radius, layout size and the Calm type ramp is a XAML
  resource in `Themes/` (`ThemeTokensTests`, `CalmTokensTests`); the Calm durations are `CalmMs` and
  the CSS curves `MotionCurves` (Core). XAML's `KeySpline` can't overshoot, so `Helpers/Motion.cs`
  samples each curve into linear key frames: the springs overshoot as in the prototype. Animations
  release their values when done (FillBehavior Stop); each recipe sets the end value first.
- **Theme-aware from code:** every element built in code takes a named style from `Raven.xaml`
  whose setters use `ThemeResource`, never a brush looked up in code, so Settings > Appearance >
  Theme (System / Light / Dark: `Root.RequestedTheme`; dialogs get it in `Ui.ShowDialogAsync`)
  re-colours everything. Every brush has a light, a dark and a high-contrast value
  (`CalmStylesTests`).
- **Fluent adaptations:** shadows are Fluent's 1-pixel strokes (cards, incoming bubbles, the
  composer, the selected sidebar row) rather than drop shadows; the sidebar is a `NavigationView`
  restyled through its lightweight resources (keyboard, Narrator and the E1 fixes stay native);
  Mica shows behind the translucent sidebar on Windows 11 (not in high contrast; the pages keep the
  Calm background); dialogs are `ContentDialog`s with their own Fluent entrance; "When I quit" uses
  `RadioButtons`; the friends' and groups' unread counts use `InfoBadge`; icons are Segoe Fluent
  Icons (Tor's onion is two ellipses: there is no glyph for it).
- **New controls** (`Controls/`): `CalmSwitch` (a ToggleButton: Narrator "toggle switch", Space
  toggles; the knob springs on the person's toggle, values from the engine show quietly),
  `Segmented` (radio buttons on a track with a sliding, resizing thumb; arrow keys choose),
  `Avatar` (avatarRule colours, the presence dot, a breathing halo, the retry ring), `PathChip`,
  `TickView`, `GroupRing`, `LockGlyph` (a shackle that closes before Raven locks), `StepsBar`.
- **Sidebar:** brand row with the heartbeat (the dot beats once per real `status_ok`), search, You,
  FRIENDS, GROUPS (only when `groups.list` says available), New group, Add a friend; Network ("3 ways
  on" from `node.status` carriers), Security words, Security, Settings. Below 760 DIP it takes the
  tokens' minimum width (220).
- **Chat:** the header (40 pt avatar, Verified, status and path, the path pill, Routes: the E1 header
  fit kept), the route line (packets on `send_started`, `receipt`, `incoming`), day lines, Calm
  bubbles (yours on the gradient; a waiting one as an outline), the tick with its icon (the filled
  check pops with a ripple only on the receipt), Calm path chips ("LAN direct", "Bluetooth", "via
  Tor", "Direct", "Held by a friend": the engine never names the friend who holds a copy), your
  bubble lifting out of the composer, the away card (the engine's deadline; a friend holding a copy
  only when a waiting message's path kind says so; Try now, Details with the engine's own status /
  why / what to do, Stop trying), the toast (announced politely to Narrator) and the "new messages"
  pill. Still one Tab stop for the whole chat (E1).
- **Group chat** (`Views/GroupChatView.cs`, API.md "Groups"): members' names in their avatar colour,
  except a member who is not your friend: named by the admin's label, which can be any text, a
  friend's name too, so the name goes with "not your friend" and name and avatar take one neutral
  colour, never one from the address, in the chat and in the toast (`GroupPresenter.AuthorIsFriend`:
  the engine's `from_friend`, else the author's key from the members or your friends, never the name),
  "Passed on by Ali", your messages with the ring that fills as members confirm and "Delivered to 3
  of 5" from the engine's counts, Details with each member's copy (a member who is not your friend
  named with "not your friend" beside a neutral avatar, by key: `GroupPresenter.ReceiptNames`);
  Members (admin: add, remove; a member: Leave; the admin never gets Leave), New group (up to 15
  friends and you). The stacked member avatars of the sidebar row and the header, and Members, draw
  a member who is not your friend in the neutral colour too (`Avatar.SetMember`,
  `GroupPresenter.MemberIsFriend`). After leaving or removal the history stays and the composer says
  so.
- **Settings:** seven sections with the gliding selection and sections that slide in the direction of
  travel; Lock (the sheet whose shackle closes, then the locked window that fades in and shakes on a
  wrong passphrase) and Updates moved here from the Security page, which keeps the notices. The theme
  and "Show technical details" (the engine's exact path words under messages; the Network page's
  technical lines) are this app's own, kept in `%LOCALAPPDATA%\Raven\desktop-ui.json` (they name no
  one; never in Raven's profile). About has Open source licences (Show): a page of About, as on the
  iPhone, the Mac and Linux, with Raven's own licence and where its source is, then every piece of
  software of other authors in the package (the engine's list and the Microsoft runtimes next to
  `Raven.exe`) with a search by name or licence; a piece opens its texts, word for word, in a sheet.
  The back button, Alt+Left or About in the section list goes back to About. The page reads the
  licence files of the package ("What the zip holds"): a build from `dotnet build` has none, and About
  then has no such row; `RAVEN_LICENCES_DIR` names a folder that has them (an unzipped package's
  `Raven\`), so a Debug build shows the page too.
- **Network page:** This computer with a radar that pulses on each real status check, ways as Calm
  cards (two columns when there is room) with their path family's tile and a Calm switch; every
  behaviour of the previous page stays.

### Earlier notes (still true)

- **Texts:** `strings.en.json` is embedded into `Raven.Windows.Core` at build time (linked, single
  source) and read at runtime by `Loc`; XAML uses `{h:Str Key=...}`. There is no fallback table:
  `StringKeysTests` fails when C# or XAML uses a key that is not in `strings.en.json` (a missing key
  would show as `[key]`). Time phrases follow the same rules as the macOS and Linux apps
  (`RelativeTime`: "now", "7 s", "just now", "5 min ago", "3 h ago", "1 day ago", "about 35 min",
  "about 1 hour", "about 22 hours", "about 3 days", "Tue 14:05" with the day from
  `time.weekdays`, and a deadline 6 or more days away with its date, "Sun 1 Nov 17:15"); a waiting
  message says "{left} left" when less than 2 hours remain.
- **Events `reset`:** when `events.poll` answers `reset: true`, `RavenSession` raises `Resynced` after
  the batch and `ShellPage` reads the node status, the friends and the open chat again (API.md, "Events").
- **Threading:** `raven_call` may block (API.md), so `App` wraps the engine in
  `BackgroundEngine`: every call runs on the thread pool, in the order the app made it, and
  `events.poll` (which never blocks) runs beside that queue so a slow `node.start` cannot stall the
  event pump. Pages simply `await`; `Program.Main` installs the DispatcherQueue synchronization
  context, so every continuation (and every `RavenSession` event) comes back on the UI thread.
  MockRaven serialises its state behind a lock, so it behaves as before.
- **Theme:** `Light.xaml` / `Dark.xaml` were written from `tokens.json` (CSS `#RRGGBBAA` becomes
  XAML `#AARRGGBB`); a test compares every colour, spacing, radius, layout size, font size and
  motion duration with `tokens.json`. Fluent accent resources point at Raven's accent. High
  contrast uses the system colours.
- **Honest motion** (`Helpers/Motion.cs`): heartbeat on `status_ok` (500 ms), packet out on
  `send_started` (700 ms), receipt back on `receipt` (600 ms, and only then "Delivered"), packet in
  + bubble rise/fade (350 ms) + a soft ring for 1.5 s on `incoming`, dot blink on `presence`, slow breathing
  of "in touch" dots (3 s), retry ring on `retry` (1 s), spinner while the node is starting, logo
  reveal once on Welcome (600 ms). Nothing moves when Windows "Animation effects" is off
  (`UISettings.AnimationsEnabled`) or Raven's "Reduced motion" is on; events older than 3 s update
  texts only. Idle: a 1-second clock for relative times; `events.poll` every 500 ms while the window
  is shown and every 5 s when only the tray icon is left (`RavenSession.SetWindowVisible`, API.md).
- **Sanitising:** every string in every engine response is cleaned in the envelope (control,
  bidi, zero-width and other invisible characters removed, stacked combining marks capped,
  newlines normalised); names use a single-line form. A response with a field named like a secret
  (`seed`, `private_key`, `plaintext`, `recovery`) is refused unread.
- **Add a friend:** Share yours shows your card, your key and your Tor address (an invite has no Tor
  address), and Copy copies exactly the line shown, as You does (`YouPresenter.CardLine`: one line
  with nothing hidden in it, so it pastes whole into a message, an email or a terminal). Never the
  network address of this computer (see Open issues).
- **Security words:** your words with read-aloud highlight (800 ms steps, click to pick a word,
  "Say: {word}"), word 10 marked as the check word, old code shown. Check words: typed words become
  neutral chips (tooltip "Raven word"), completion after 3 letters (`verify.word_hint`), Enter
  completes and never submits, no per-word right/wrong, one result at the end (match / typo /
  mismatch), Check withdrawn after 3 mismatches. The friend's words are never shown. A small link,
  "Older Raven? Use the old code instead", switches to the old code: the intro talks about the
  code (`check.oldCode.intro`), your old code (Cascadia Mono, in groups of four as in the design:
  `If4x 36FU omFi`, also on the Setup words page) to read aloud and one plain field for theirs
  (spaces and separators ignored, letter case matters), no per-character marks, Check gives match (the
  friend is verified exactly as with the words) or mismatch (`verify.check_old_code`); "Use the
  10 words instead" switches back. Mismatches of words and code share the limit of 3.
- **Privacy settings:** what the engine cannot do is not shown (`PrivacyPresenter`,
  `SettingsSections.Shown`). While `privacy.state` says `available: false` (this release) there is no
  "Encrypt everything stored on this computer" and no "Erase Raven from this computer…"; without
  Lock v2 (`lock.state`) there is no Lock section, and without either lock no "Lock now" in the tray.
  Where they are available, Encrypt calls `privacy.encrypt`, and Erase opens a dialog
  (`Dialogs/EraseDialog.cs`) whose Erase button is enabled only after typing "erase", then calls
  `privacy.erase` and returns to Welcome. "Lock Raven when the computer sleeps" is not there: the app
  does not listen for sleep yet. Forgetting friends' addresses is always on, so it is said, not switched.
- **Tray:** `Helpers/TrayIcon.cs`, a small `Shell_NotifyIcon` P/Invoke helper (no package), with
  the menu from `Core/Presentation/TrayMenu.cs`, the same as on macOS and Linux: the status
  ("Raven is listening on Wi-Fi" / "Raven isn't receiving", then "♥ background program ok" or
  "Raven's background program isn't responding"), the friends in the sidebar's order ("Ali · In
  touch 5 min ago", "2 new from Rena"; choosing one opens that chat), Open Raven, Add a friend…,
  Lock now (only in a build that can lock), Quit window (keeps receiving), Quit and stop the
  background program. Closing the window hides Raven to the tray; quitting follows Settings >
  "When I quit" (keep / stop if started here / ask with the Quit dialog).
- **Breathing tray icon:** while Raven listens (and only then), the icon swaps prepared frames
  once a second, 100%, 80%, 60%, 80% opacity, like the macOS menu-bar mark (`TrayBreath`; a
  1-second `DispatcherQueueTimer` that runs only while listening). Each step checks Windows
  "Animation effects" and Raven's "Reduced motion": with either, the icon stays still on the
  normal frame. Windows tray icons cannot animate by themselves, hence the frames.
- **English control texts:** `Program.Main` sets the .NET UI culture to en-US for every thread and
  `Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = "en-US"` (Windows
  App SDK, packaged and unpackaged) before the first window; a packaged (MSIX) Raven also sets
  `Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride` (it throws when unpackaged).
  So WinUI's own control texts (for example the text box context menu, control tooltips) should be
  English. What still follows the Windows display language is drawn by Windows itself: the title
  bar's button tooltips and window (Alt+Space) menu, the notification area around the icon, the
  firewall prompt and other system dialogs, and the MSIX installer.

- **Network screens** (desktop brief "Network screens"; API.md "Network"; NETWORK_PARITY.md):
  - *Network* (sidebar footer): the listening chip and background program, then one row per way
    from `network.status` with a state chip (On / Off / Preview, not in this release / Lab only /
    Not on this computer), one plain line of what it does (`network.way.*`) and the engine's reason,
    "In use now" where the background program says, Details (the CLI's row, the gate, its lab
    switch) and a switch where `can_set` (turning on needs the gate open; turning off always works).
    Below: ports and addresses, LAN on for a while (`lan_for`), router port opening, relays in use
    (with the friend who lends one), the web proxy (auto / off / `http://host:port`, never a user
    name), Bluetooth nearby, who carries mail for you and for whom you carry (with the "Carry mail
    for friends" switch), the bridge / store / relay flags with their honest effects, hide IP,
    and the protections. A "Lab switches on" banner names the switches when a developer engine lists
    any (a release engine lists none, so never in release).
  - *Windows:* the Bluetooth nearby row and card say plainly that nearby is inactive on Windows for
    now (NETWORK_PARITY.md row N7w: Windows doesn't say which Bluetooth address it uses, so Raven
    treats it as the PC's fixed address), with the lab switch `RAVEN_LAB_NEARBY_ALLOW_PUBLIC_ADDR=1`
    in developer builds, and never say "In use now" for it. While Internet direct or p2p is switched
    on, a Windows Firewall note names the prompt (Private networks, Allow; never Public) and the
    ports: Internet direct TCP (`internet_listen`, default 7422), p2p TCP and UDP (`p2p_listen`,
    default 7423), and the manual Private-profile rule; the restart dialog repeats it.
  - *Consent sheets* (`Dialogs/ConsentDialog.cs`) before `carry_for_friends`, `friends_carry_mine`
    and `handoff`: exactly the three the engine refuses without `agreed` (API.md, the consent
    rule). Each shows the engine's own question (`texts.<setting>`, the terminal's "[y/N]"
    removed), what it does, what it costs (bandwidth, disk, being online), what others can and
    can't see. Nothing is sent before "I agree, turn it on"; then `agreed: true`. Enter and Esc
    mean "Not now". A `CONSENT_NEEDED` from a newer engine opens the same sheet. Lending a relay
    (`relay_for_friends`) and the bridge/store/relay flags have no sheet: their honest effect
    stands beside the switch (`network.relayForFriends.effect`, the engine's `help.effects`).
  - *Restart the background program* (`Dialogs/RestartDialog.cs`) when `network.set` says
    `restart_needed`: `node.stop` then `node.start`; a login service is left running (`managed`), a
    background program this app didn't start gets the engine's `advice` (how to stop it by hand),
    and "Later" keeps a note on the page until a restart.
  - *Check network* (from the Network page): `network.check`'s summary, next step and network lines
    (Raven's sentence first, the doctor's words below); "Ask the router" runs the read-only router
    probe only on request.
  - *A friend's Routes* (Routes button in the chat header, `Dialogs/ContactRoutesDialog.cs`): saved
    routes with chips, route hints, what the friend told this computer, who carries its mail; change
    the Internet / p2p route (with relays), remove a route, choose up to two verified mail friends,
    hide this computer's IP from that friend.
  - *Path chip* on every message from `path_kind` (LAN, Internet, p2p, Relay, Relay · 443, Nearby,
    Friend, Handoff, Letter...; the engine's words when it has no kind), Narrator: "Delivery path: …".
  - *Security* (sidebar footer): security notices (read-only; resolving stays in the terminal) and
    the background program's counts; Lock (Lock v2: Lock now keeps the background program running
    without its keys, then the Locked screen asks for the Raven passphrase; `PASSPHRASE_WRONG`,
    `PASSPHRASE_NEEDED`, `UNLOCK_WAIT` show the engine's words); Updates (read-only; installing stays
    in the terminal). The app opens on the Locked screen when `profile.state` says locked
    (with `lock_v2` for Lock v2) or `lock.state` says locked, and the tray's "Lock now" uses Lock
    v2 when the running background program serves it.
  - Every text is in `strings.en.json` (`network.*`, `security.*`, `lock.*`, `updates.*`); every
    control has a Narrator name; nothing animates except a progress ring while the engine answers
    (hidden with reduced motion).

## Unverified (could not be checked on the Mac this was written on)

- **Round W3 (the small findings of the review of round W2, 2026-11-30) was never compiled or
  run either.** Checked by reading the diff as a compiler would and by Python mirrors of the
  header reader (the format each head names) and of the upright turn. CI's Windows job is the
  first run of its two new tests (`ImageHeaderTests`). To see on Windows: a Save stopped by a lock
  or a failed encode leaves no empty file, and a file chosen to be replaced keeps its bytes; a
  drop on the message box; a photo with EXIF orientation 5 or 7 goes upright; an AVIF photo is
  read by the HEIF decoder or refused with the existing sentence; a right to left caption in the
  send sheet; Enter in Move and zoom is Use this picture.
- **Round W2 (the photo and picture screens, 2026-11-30) was never compiled or run.** No .NET
  SDK on the Mac it was written on: no build, no test run, no screenshots. Checked by reading the
  diff as a compiler would (names, types, nullability, usings, styles), by Python scripts (brackets,
  the mock only inside `#if DEBUG`, the JPEG check's guards with each one removed, the viewer's
  sizes at 1366 by 768 with large text, each EXIF orientation, Move and zoom's numbers, the texts
  against the Linux app's) and by `xmllint`. CI's Windows job is the first build and the first run
  of the new tests. To see on Windows: the viewer and the send sheet at 1366 by 768 with text at
  225 percent; a lock while the viewer, the save dialog, the send sheet or Move and zoom is open
  (nothing is written or sent, all of it closes); a 20,000 by 20,000 PNG refused before decoding;
  a dropped web link doing nothing; whether a drop on the composer reaches the chat; that a browser
  image pasted brings its bitmap; whether WIC's JPEGs pass the strict check as they are (a plain
  JFIF header is added when missing); Narrator on the bubbles, the viewer, the card and Move and
  zoom; reduced motion; right to left captions; high contrast. WinUI APIs used for the first time:
  `FileSavePicker` and `FileOpenPicker` with `InitializeWithWindow`, `BitmapEncoder` with
  `ImageQuality` and its `BitmapTransform`, `BitmapDecoder.GetSoftwareBitmapAsync` with
  `ColorManageToSRgb`, `WriteableBitmap`, a second `Window` owned by the main one
  (`GWLP_HWNDPARENT`), `DragOperationDeferral`, `Clipboard.GetContent` in a `TextBox.Paste`
  handler, `EllipseGeometry` radii animated (dependent), `Slider.ThumbToolTipValueConverter`,
  pointer capture and the wheel in a `ContentDialog`.
- **Round W1 (photos and pictures in the shared code, 2026-11-30) was never compiled or run.**
  Checked by reading and by Python scripts: the strict JPEG walk, the header count, the layout and
  Move and zoom numbers and the picture checks emulated line for line with the Linux app's test
  cases; the photo and picture texts equal the Linux app's; the core's `check_strings.py`;
  brackets balance. New tests that CI runs first: `JpegCheckTests`, `ImageHeaderTests`,
  `PhotoRulesTests`, `PictureRulesTests`, `MediaViewModelTests`, `MockMediaTests`,
  `WindowsTextTests`. The two WinUI changes of this round (the Locked screen when the poll says
  locked, a photo row's words) were never run.

- **The Calm restyle (2026-10-28) was never run.** Written on a Mac without .NET; since then it
  was compiled on Windows (CI, and the Release build of the package), but no screenshots. It was checked by reading, by an independent read-only review
  for compile errors (two found and fixed: `Grid.SetColumn` on a `UIElement`, an `x:Double` resource
  given to `ColumnDefinition.Width`), by `xmllint` on every XAML file and by scripts (brackets,
  `using`s, every style/ThemeResource key in every theme, every `x:Name` the code-behind uses, the
  strings checker). WinUI APIs used for the first time here: `Window.SystemBackdrop` with
  `MicaBackdrop` and `MicaController.IsSupported()`, `DoubleAnimationUsingKeyFrames` with
  `LinearDoubleKeyFrame`/`KeyTime.FromTimeSpan` (and `EnableDependentAnimation` for the segmented
  thumb's width), `FillBehavior.Stop`, `ToggleButtonAutomationPeer.GetLocalizedControlTypeCore`,
  `AutomationProperties.SetLiveSetting` with a `LiveRegionChanged` event, `RadioButtons`,
  `PathGeometry`/`ArcSegment` for the group ring, `NavigationView.PaneHeader` and the
  NavigationView lightweight resources (`NavigationViewContentGridCornerRadius` and friends: an
  unknown key is simply unused), `TextBox` lightweight resources set in code, `ContentDialog`
  primary-click deferral for the shackle.
- Look: whether the NavigationView overrides give the Calm sidebar (selected row on the surface, no
  selection pill, the fine line beside the content), the translucent pane over Mica, the
  `CalmSwitch` template, the composer's borderless text box and the radio-button templates look as
  intended; dark and high-contrast rendering; DPI.
- Theme switching at runtime: styles set from code follow `RequestedTheme` through their
  `ThemeResource` setters (as the earlier screens relied on); flyouts (the friends' right-click menu)
  and the title bar may keep the Windows theme.
- Groups were never run against the real engine (the lab switches `RAVEN_LAB_TEST_A=1
  RAVEN_LAB_HORIZON=1 RAVEN_LAB_GROUPS=1` on a debug engine); only the mock and the contract.

- **The Network screens were never compiled or run.** This round was written on a Mac without the
  .NET SDK or Windows: no build, no test run, no screenshots. They were checked by reading, by
  `xmllint` on every XAML and project file, and by Python scripts (every string key used in C#
  and XAML exists, every `Loc.Format` passes exactly its text's placeholders, brackets balance,
  XAML handlers and names exist in the code-behind). CI's Windows job is the first build and the
  first run of `NetworkViewModelTests`, `NetworkScreensTests`, `NetworkPresenterTests` and the new
  engine test. WinUI APIs used for the first time here: `DropDownButton` with a code-built
  `MenuFlyout`, `InfoBar.Closed`, `InfoBar.ActionButton` set in code, `PasswordBox`, `CheckBox`
  lists in a `ContentDialog`.

- **The package was built and installed once, and never run.** `tools/make-release.ps1`,
  `tools/package/*.ps1` and `.github/workflows/package.yml` were written on a Mac without PowerShell
  or Windows. One run on Windows 11 (.NET SDK 8.0.420), with the core before 0.1.0, built the
  package (the engine with `+crt-static` and `/d1trimfile:`, the payload free of build-machine
  paths, 527 files, a 115 MB zip), and `install.ps1` and `uninstall.ps1` (with `-NoPause`) worked;
  Raven was not started from it. Not checked yet: the workflow on GitHub's runner; a package with
  core 0.1.0; the en-US-only Windows App SDK texts (added after that run: that WinUI starts and shows
  its own texts in English on a Windows in another display language); whether the Windows App SDK
  runtime needs the Visual C++ Redistributable on a clean PC; SmartScreen, the firewall prompts, the
  Start menu entry and an install over an earlier copy as `INSTALL-Windows.md` describes them.
- **The app on the engine** has not been started: Setup creating a real identity (DPAPI), `node.start`
  launching `raven-node.exe` from next to `Raven.exe`, sending, and the Release engine with the platform
  stores were not run by hand. CI runs the engine tests (debug library, file-backed stores) and a smoke of
  the Release library (`app.info`, `profile.state`, `BAD_REQUEST`, and its refusal of the file-backed
  test stores). A plain `cargo build` links `raven_client.dll`, `raven-node.exe` and
  `raven-tor-helper.exe` against the MSVC C runtime DLLs (`vcruntime140.dll`); the package
  (`tools/make-release.ps1`) links them statically.
- The reload after an `events.poll` `reset` (the engine dropped events from its bounded buffer:
  `RavenSession.Resynced`, then `ShellPage` reads the node status, the friends and the open chat again)
  has not run; nothing in the tests makes the engine drop events.
- `messages.retry` of a message that ended returns a new message with a new id (`replaces`, API.md);
  the chat shows it as a new bubble below the old one instead of in its place.
- **Nothing has been run by hand.** CI compiles the app and runs the tests; the XAML and WinUI
  code-behind are compiled there but never exercised. Changes made on the Mac (like the engine wiring)
  were checked by reading and Python scripts (string keys, XML, braces) before CI compiled them.
- Windows App SDK **2.5.1** APIs were written from knowledge of 1.5–1.8 (NavigationView,
  SelectorBar, InfoBar, InfoBadge, Expander, AppWindow.Closing, Window.VisibilityChanged,
  AppInstance redirection). If 2.x renamed anything, the build will say so.
- `dotnet build` with Windows App SDK 2.5.1 and the .NET 8 SDK on `windows-latest`: newer Windows
  App SDKs require a recent `Microsoft.Windows.SDK.NET.Ref`; if the build asks for one, add
  `<WindowsSdkPackageVersion>` (the value the error names) to `Raven.Windows.csproj`.
- MSIX packaging (`-p:WindowsPackageType=MSIX`) and the tile images were never packaged or signed.
- Runtime look and feel: Fluent accent overrides, NavigationView friend rows (custom content in
  `NavigationViewItem`), ContentDialog sizes, dark / high-contrast rendering, DPI scaling of the
  minimum window size, the tray icon and its menu, Explorer-restart recovery, single-instance
  redirection, `ms-appx:///` images in the unpackaged build, the friends in the tray menu and
  the breathing frames (`NIM_MODIFY` once a second), `Microsoft.Windows.Globalization` in
  Windows App SDK 2.5.1 (if 2.x moved it, the build will say so).
- The custom `{h:Str}` markup extension and `UIElement.PreviewKeyDown` are used as documented for
  WinUI 3 but were not exercised.
- The old-code part of Check words, the Erase dialog and the rows that follow the privacy state
  were checked by reading and by a Python script (string keys used in C# and XAML exist
  in `strings.en.json`; every API.md operation has a `RavenOps` constant, a typed wrapper and a
  MockRaven case; braces balance; XAML and manifests parse), not by a compiler.
- `SetCurrentProcessExplicitAppUserModelID` for the unpackaged build (taskbar grouping by app id)
  was not observed on Windows.

## Open issues

- The image keeper (review W1, L2): `RavenSession.Media` holds every decoded photo and picture;
  `MainWindow.ShowLocked`, which every lock goes through, drops them (`Media.Lock`), closes the
  photo windows and every dialog, and Your picture forgets what it knew (`Media.Dropped`); the
  unlock (`ShowShellAsync`) lets the screens decode again (`Media.Unlock`). A new screen that
  shows an image keeps it there, or it outlives a lock. Not counted by the keeper: the one photo of
  the viewer (at most 2,048 px a side), the send sheet's photo and Move and zoom's photo (at most
  2,048 px), each shown one at a time and let go when its window closes.
- An avatar whose picture the memory let go of shows the preview or the letter until it is shown
  anew (it is not read again at once, so a full memory does not read pictures over and over).
  Groups keep letters.
- The photo and picture texts live in `Text/strings.windows.json` (the Linux app's words) until the
  shared table has them.

- Calm items left out because the engine doesn't report or keep them (honest states only): "Start
  Raven when I log in" (General) and "Lock Raven when this app is idle" (Lock). They come with
  engine support. "Share my network address in my invite" (Privacy) is left out for good, and Add a
  friend has no switch for it either (owner decision 2026-11-06): what you share is copied around in
  plain text, so `card.make` is always asked with `include_address: false`, and friends you verified
  learn where to reach you inside your encrypted link.
- The theme and "Show technical details" live in `%LOCALAPPDATA%\Raven\desktop-ui.json` (this app
  only); the macOS and Linux apps keep theirs their own way.
- A few rows still use WinUI's `ToggleSwitch` (carry for friends, hide IP, the help flags, dialogs):
  green when on like the Calm switch, without its spring.

- English control texts: the overrides above were written from the Windows App SDK documentation and
  have not run; whether every WinUI control text (context menus, InfoBar close tooltip) then shows in
  English on a non-English Windows is unverified. The MSIX manifest declares `en-US` only.
- The privacy pack's actions are not in the app yet: "Encrypt everything", "Erase" and "Lock now"
  are not shown until `privacy.state` says `available`. The engine already encrypts where
  the build does, and the Locked screen's Unlock clears a `raven lock` through it
  (`privacy.unlock`); with `--mock-locked` the mock's Unlock says it is not available yet.
- The tray menu is built when it opens, so a friend's line does not change while the menu is open.
- The chat shows the last 100 messages in a simple stack (no virtualisation or "load earlier").
- `core/desktop/design/strings.en.json`, `tokens.json` and the draft word list are build inputs, and
  `core/desktop/README.md` holds the app id the tests check: updating the `core/` submodule can change
  them. Dependabot does not watch NuGet.
- Code signing is not done: the zip and the app are unsigned, so SmartScreen warns, and a PC with
  Smart App Control on refuses Raven. Also not done: an entry in Settings > Apps (install.ps1 adds
  only the Start menu entry), the AppUserModelID on the Start menu shortcut (a Raven pinned from the
  Start menu may get a taskbar button of its own), auto-start of the app with Windows, and toast
  notifications.

## License

Copyright (C) 2026 ASHCO. GNU Affero General Public License v3.0 (`LICENSE`; notice in
`NOTICE`). The Raven name, logo and app icons are covered
separately by `core/TRADEMARK.md` and `core/ASSET_LICENSE.md`. Security issues: please write to
security@raven-messager.com (`SECURITY.md`), not a public issue.
