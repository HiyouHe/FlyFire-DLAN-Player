# FlyFire DLAN Player

**English** | [简体中文](README.md)

A dual-mode Windows desktop player: **browse LAN/DLNA shares** and **play local media**.

- Version: **0.0.63** (must not be bumped to 1.0.0 without permission)
- License: **GPLv3** (see `LICENSE`)
- Stack: .NET 10 / WPF / C#, MVVM + DI, LibVLCSharp over the libVLC runtime

## Install & distribution

- The installer is built with **Inno Setup 6**: `powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1`
- Output: `dist\FlyFireDLANPlayer-<version>-setup.exe` (≈112 MB, bundles the dependency installers)
- The first wizard page is an **environment check**: if the .NET 10 Desktop Runtime or VC++ 2015-2022 x64 is missing, the bundled official installers run silently with `/install /quiet /norestart`. The libVLC playback core is still downloaded on first launch
- Administrator rights are required (both runtimes write to system directories). Uninstalling keeps local data by default; you can opt to delete it
- Build/test details: `installer\README.md`

## Features

### Playback

- Open local files, play/pause/stop, previous/next, seek and volume
- **Double-click-to-open works out of the box**: launching the exe with a media path starts playback as soon as the core is ready. Files opened while libVLC is still downloading are queued, never dropped
- **Single instance**: if the app is already running, double-clicking another file hands the path to the running window, which switches to it and plays immediately — no second process fighting over the libVLC runtime directory
- **Resume playback**: position is saved every 10 s to `%LOCALAPPDATA%\FlyFire DLAN Player\history.json`; reopening the same media jumps back automatically. Paths are normalized (`D:\a.mp4` and `d:/a.mp4` are the same source)
- **Continue watching panel**: last 20 resume points with progress, remaining time and a one-click resume
- **Playback modes**: list loop (default) / sequential / repeat one / shuffle, persisted
- **Playlist**: add from shares or network playback, auto-saved, restored on startup without interrupting playback
- **Speed**: 0.5× / 0.75× / 1× / 1.25× / 1.5× / 2×
- **Audio output device**: pick any device enumerated by libVLC, or keep the system default; the choice is persisted
- **Equalizer & volume normalization**: 6 presets plus a normalization toggle, applied via `--audio-filter=equalizer,normvol`
- **Automatic hardware-decode fallback**: 6 s after start (or on a decode error) the player degrades `d3d11va → dxva2 → none` and resumes at the same position; at most two steps per file
- **Fullscreen**: double-click the video (or Esc to exit), true fullscreen covering the taskbar, correct on multi-monitor and mixed-DPI setups
- **Address bar**: play direct links (HLS/M3U8, mp4, …). A web page URL is parsed for candidate video sources
- **Web page playback via yt-dlp**: dynamic sites (e.g. Bilibili) are resolved by the bundled `tools/yt-dlp.exe`; separate DASH audio/video streams are muxed through libVLC `input-slave`, with an HTML-regex fallback

### LAN / DLNA

- Real DLNA device discovery over SSDP; all responders are kept, devices without a share service are greyed out and not selectable (no demo data)
- Browse real shares through ContentDirectory SOAP, with folder navigation and paging beyond the first page
- Browsing never interrupts playback; a "▶ Back to playback" button returns to the video
- **Cast to DLNA renderers** (AVTransport `SetAVTransportURI` + `Play`): start point aligned with local progress, then the renderer plays on its own while local play/pause/seek are pushed as commands
- **Local-file pre-transcode for casting**: the media is remuxed from the current position into a temporary TS file and shared over a random high port, so renderers that fake `Seek` support still start at the right point
- **Stop verification**: after `Stop`, the real transport state is read back via `GetTransportInfo`; a fake OK gets a follow-up Stop. Everything is logged to `cast.log`
- Local LAN requests bypass any system proxy, so `HTTP_PROXY` cannot break `192.168.x.x` traffic

### Subtitles

- **AI subtitles (live)**: the lightweight Vosk Chinese model (≈42 MB, SHA256-verified) is downloaded on first use; WASAPI loopback captures system audio and recognizes speech sentence by sentence into an overlay
- **Subtitle menu**: load external SRT / ASS / SSA / VTT, switch embedded or external tracks, shift delay in ±0.5 s steps
- **Dual subtitles**: an independent second track rendered by a WPF overlay (ASS styling stripped), useful for foreign films

### File associations

- 42 extensions are declared (video and audio). On startup the app registers itself as an "Open with" candidate without touching your current defaults
- **"Set as default player" never writes your effective default**: on Windows 10/11 that value lives in `FileExts\.<ext>\UserChoice` (plus `UserChoiceLatest` on 11 24H2) and is protected by a system hash no third-party app can produce. Instead the app writes the fallback `HKCU\Software\Classes\.<ext>` value (previous owner backed up), registers `RegisteredApplications` + `Capabilities`, refreshes the icon cache, and opens `ms-settings:defaultapps?registeredAppUser=FlyFire DLAN Player` so you pick this player per format once
- The installer offers a **checked-by-default file-association task** and runs `FlyFireDLANPlayer.exe --register-defaults` silently after installation; the uninstaller cleans up every value it wrote

### Interface

- Three-pane main window: devices on the left, viewer/player in the middle, share contents on the right
- Dark theme with a flame-orange `#FF6B35` accent, **15 selectable accent colors**
- **9 UI languages**: Simplified Chinese, English, German, French, Spanish, Arabic, Japanese, Korean, Traditional Chinese. Default is "follow system"; Arabic switches to right-to-left layout
- Version number shown in the title bar, status bar, settings and welcome page, taken from the assembly
- Built-in offline HTML manual (`Help.htm`) opened in an embedded window

## Changelog

### 0.0.63 — double-click fullscreen on a second monitor, and no more light band above the picture

- **The light band above the picture**: the video host window is a `Static`-class window created by libVLCSharp, and that class paints its background in the system button grey (#F0F0F0). libVLC's real picture window (`VLC video output`) only covers the area that has picture, so the leftover band showed the host's grey. The app now takes over `WM_ERASEBKGND` and `WM_PAINT` on those windows and fills the client area black (`BeginPaint`/`FillRect`), then forces one repaint, so the band matches the player's black background without waiting for a resize.
- Symptom: with the window on a secondary monitor, double-clicking the video did not go fullscreen (it worked on the primary monitor).
- Cause 1: the double-click test was hard-coded to "gap ≤ 400 ms, movement ≤ 10 px", while Windows defaults to a 500 ms double-click time. A secondary monitor composites a little later, so an ordinary double-click was split into two single clicks — the picture just paused and resumed.
- Cause 2: the gate required "foreground window handle == main window handle". On a second monitor or in fullscreen, libVLC re-parents the video window into an owned top-level window, so the foreground handle is no longer the main window and the double-click was rejected at the very first step, without even a log line.
- Cause 3: fullscreen was placed by `MonitorFromWindow` (the monitor nearest the window's centre), which picks the wrong screen when the window straddles two monitors.
- Fix: double-click speed and tolerance now come from the system (`GetDoubleClickTime`, `SM_CXDOUBLECLK`) and the single-click delay follows it; the foreground gate accepts the main window or its owned popups; fullscreen is placed by `MonitorFromPoint` on the monitor where you double-clicked.
- New diagnostics: a rejected double-click logs `CLICK gap=…ms d=(…)` together with the system limits, and both accepted and refused double-clicks get a line, so `logs\doubleclick.log` tells you whether timing, movement or the foreground gate was to blame.
- Verified on a single screen: double-click goes fullscreen at `(0,0)-(1920,1080)`, double-click again restores, with `CLICK gap=7101ms` / `DBL gap=97ms` in the log.

### 0.0.62 — the left panel's right border finally drags

- Symptom: the panel splitters could not be grabbed, the left border worst of all.
- Cause: the centre area hosts the LibVLC video window and the IE-based welcome page — both are **HwndHost native child windows** drawn above the WPF surface, so clicks there never reach WPF. In 0.0.60 each splitter was centred on a 0-px splitter column, leaving only about 1–3 px on the panel side and the rest swallowed by the native window.
- Fix: both splitters are 6 px wide and sit entirely inside their own panel's cell (left panel right-aligned, right panel left-aligned). The divider is still visually 0 px.
- Verified by point probing with UIA: before, the LibVLC child window began right after x=283 and the thumb had ~1 px; now all 6 px of the thumb land inside the panel and the cursor turns into a left-right arrow on the edge.
- Keyboard resizing still works and stays independent per side (left 240→360, right unchanged).

### 0.0.61 — the icon tries to land on the taskbar on first launch

- On first launch the app makes one attempt to pin itself to the taskbar. Windows 10 1703 and earlier still expose the `taskbarpin` shell verb, so the pin really happens there.
- From Windows 10 1709 onward (Windows 11 included) Microsoft removed that verb, so the call neither errors nor works. On such systems the status bar shows one hint a few seconds after startup: right-click the taskbar icon and choose "Pin to taskbar".
- One attempt, one hint: the flag `TaskbarPinAttempted` in settings records it, so later launches stay quiet.
- The installer's Ready page carries the same note in Chinese and English, so you know what to expect before installing.

### 0.0.60 — side panels resize independently, divider takes no space

- Each side panel now resizes **on its own** and remembers its own width: dragging the left edge only moves the left panel, dragging the right edge only moves the right one. Both default to 240.
- The 5 px grey divider is gone: the splitter column is 0 px wide, so only the panels' own 1 px borders separate them. The drag hot zone is still there (about 3 px into each side).
- Widths are written to settings on close and restored on restart and across fullscreen.
- Verified: left panel to 340, right panel to 300 → `LeftPanelWidth: 340 / RightPanelWidth: 300` → reopened at exactly those widths.

### 0.0.59 — draggable side panels with remembered widths, and no more duplicated status text

- New: both side panels can be resized by dragging their edges (5 px hit area). The left panel stops at 160 px minimum.
- New: the widths are remembered across restarts instead of snapping back to 240, and fullscreen in/out restores the width you chose.
- Fixed: the casting notice used to appear twice in the status bar (once white, once orange). When a casting notice is present only the orange one shows.

### 0.0.58 — casting finally starts where you are: MKV and friends are cast as-is instead of remuxed to TS

- Fixed: **films in MKV/AVI always started from the beginning on the TV.** 0.0.57 assumed the TV "wouldn't take MKV" and remuxed everything to TS; TS has no time index, so the TV accepted the `Seek` and echoed the right number back but actually restarted at 0. Casting now **shares the original file whenever it can**, and only remuxes "MP4 with a trailing moov" (where the TV has to download the whole file before it can start).
- Win: no more multi-minute remux (4.3 GB MKV took 2 minutes and 4.7 GB of disk), casting is instant, and both the start position and dragging are exact.
- Verified with a 4.3 GB 1080p H.265 + EAC3 MKV on real hardware: `start check target=277s read-back=277s`, TV `RelTime=00:04:44` (start + 7 s of playback); dragging to 6164 s put the TV at `01:42:44`, no remux, no interruption. For comparison, the same file as a remuxed TS read back 216 s for a 216 s seek but actually played from 00:00:21.
- Improved: the receiver duration is now retried up to 3 times (devices report the previous media's URI/duration right after switching), so the status bar is less likely to show only the TV position without a total duration.

### 0.0.57 — casting fixed at the root: whole-file casting, this PC as the remote, the TV keeps playing after you quit

- Fixed: **dragging the local progress bar no longer breaks casting.** The 10-minute slices in 0.0.56 could not be seeked (the TV always read back 10 s), so dragging to 981 s made the poll see "receiver 0 s / local 997 s", decide the segment had ended, and re-slice 615 MB back at 639 s — which felt like "one drag, the cast dies, and it takes ages to come back". Casting now covers the whole file, so a drag is translated into an absolute second offset and sent to the TV: measured target 4588 s / read-back 4588 s, no re-slicing, no interruption, no auto-continuation.
- New: **whole-file casting.** A faststart MP4 (`moov` at the front) is shared as-is — nothing to prepare, no temporary file, and the TV gets the true duration and plays to the end by itself. Containers the TV won't take (MKV/RMVB/AVI, MP4 with a trailing `moov`) are **remuxed once to TS with stream copy** (no re-encode) and cached by path + size + mtime; a 37 MB clip took 3 s.
- New: **the local player becomes a remote.** While casting, dragging the slider or pausing/resuming is translated into standard DLNA `Seek`/`Pause`/`Play`. The status bar shows "TV 35:04 / 2:02:21" (H:MM:SS above one hour) next to the local position, so the two timelines are no longer mixed up.
- New: **detached share process.** Casting starts a headless `--serve` instance of the same executable to serve the stream (reusing the existing firewall rule, so no security prompt). **Closing the app keeps the TV playing** until you stop it on the TV or end the share manually. Settings → Cache shows whether it is running and on which port, with an "End casting share process" button.
- Improved: **the slice mode is hidden by default** and only kicks in as a fallback when whole-file preparation fails (not enough disk space / remux failure); the 0.0.56 auto-continuation remains for that path.
- Fixed: **duration no longer comes from the previous clip.** Right after switching media the TV still reports the old URI/duration (a 2-minute clip was read as the previous 2-hour film's 7341 s, and once as 119 s); the value is now accepted only when the URI matches and the duration is larger than the cast start, with one retry, otherwise only the TV position is shown.
- Fixed: the status bar no longer shows "stopped casting" twice after stopping.
- Verified on real hardware (7.43 GB 4K film, 2:02:21, real TV): cast from 2101 s read back 2101 s; drag to 4588 s read back 4588 s; 20 s after closing the app the TV advanced from 1:17:36 to 1:17:56 with `TransportState=PLAYING`.

### 0.0.56 — automatic continuation: cast once, watch through to the end

- New: **when the current 10-minute segment ends, the next one is sliced and cast automatically** — no manual re-cast. The 15-second diagnostic poll reads the receiver position and transport state; when the position reaches the segment end (or the device reports `STOPPED`/`NO_MEDIA_PRESENT`), the next segment is prepared and played, and the status bar says "automatically continued at xxx s on …".
- New: **casting finishes cleanly at end of file** ("reached the end — casting finished") instead of slicing repeatedly at the tail.
- Safeguards: no end-of-segment detection within 8 seconds of a cast (some devices report `STOPPED` before `PLAYING`); pressing "Stop casting" or switching devices aborts continuation; failures report "auto-continue failed — press Cast again" and leave the current segment playing.
- Verified by temporarily shrinking the window to 20 s: `auto-continue: preparing next segment from 1688s` → 33 MB slice → `SetAVTransportURI ok` / `Play ok` → `auto-continue done`, with the TV still playing; after restoring the 600 s window, a normal cast ran with no premature continuation.

### 0.0.55 — casting: 10-minute slice window, visible progress, receiver probe

- Improved: **each cast slice is now capped at 10 minutes.** It used to copy from the current position all the way to the end of the file: a 2-hour 4K movie meant 6–7 GB of temporary TS and a 3-minute wait (measured 6.75 GB / 2 min 58 s) while the UI only said "preparing" — it looked hung. The same movie now writes ~720 MB in 20 s, and the status bar states that the segment covers about 10 minutes and casting again continues.
- Improved: **slice progress is shown** (MB written) instead of an apparently frozen UI.
- Fixed: **cast metadata duration can no longer go negative** — when `ProbeMedia` returns 0, `0 - start` used to be sent to the TV as values like `-54s`; the segment window is used as a fallback.
- New: **the receiver's DMR port is probed before casting.** After the TV-side casting app exits or crashes the port becomes "connection refused" while SOAP may still answer 200; the app now reports "cannot reach the cast service on x (ip:port), reopen casting on the receiver".
- Improved: **`cache\slices` is cleaned at startup** (older than 30 min always, larger than 1 GB after 5 min) instead of silently growing by many GB.
- Fixed: the slice is only cast after its file size settles (libVLC keeps flushing after `EndReached` — 700 MB grew after "finished" in a test, which would push a truncated TS).

### 0.0.54 — the installer no longer pops up the "Default apps" settings page

- Improved: **larger default window — the video area is exactly 1280×800** (window 1760×995, minus the two 240 px side panels and 117/78 px of top/bottom chrome).
- Improved: **after writing all default-association candidates the installer no longer opens the Windows "Default apps" window** — setup just finishes. Changing the default player is still available from inside the app ("set as default"), which does open that page and scrolls to this player.
- The "let FlyFire open video/audio files by default" task stays pre-checked; it simply doesn't pop a window any more.

### 0.0.53 — dropping a file on the welcome page opened a "can't reach this page" error

- Fixed: **dragging a video onto the welcome page in the centre of the window turned the picture into the browser's "This page can't be displayed" error page.** The welcome page is a WPF `WebBrowser` (IE engine), which ships its own OLE drop target: the dropped file is treated as a URL and navigated to `file:///D:/xxx.mp4`, blocked by security policy and rendered as an error page — our drop handler was never called. The three IE child windows (`Shell Embedding`, `Shell DocObject View`, `Internet Explorer_Server`) now get `RevokeDragDrop` first to drop IE's own target, then our target is registered in its place; the welcome page is static, so removing it has no side effects.
- Fixed: drop targets are re-taken over after each welcome-page navigation (IE may re-register its own), and if the page ever does get navigated to a local media file it is restored automatically.
- Improved: dropping a folder is no longer handed to the media pipeline; the status bar says "Folders are not supported; drop a video or audio file".

### 0.0.52 — drag & drop to play, installer pre-accepts the license, right-click no longer toggles playback

- New: **drag a video file anywhere onto the window and it opens and starts playing** — including onto the video surface. The video surface is a separate libVLC child window, so WPF drag-and-drop never sees files dropped on it; both the main window and the video child windows now register OLE drop targets, with the legacy `WM_DROPFILES` path kept as a fallback.
- New: **the installer pre-selects "I accept the agreement"**, so the license page can be passed with a single "Next" click.
- Fixed: **right-clicking the video to open the playback menu also toggled playback** (playing turned into paused, paused started playing). The mouse hook compared the button-down message (`WM_RBUTTONDOWN`, 0x0204) as if it were the button-up (0x0205): the menu opened while the button was still held, and releasing it activated the first item, "Play / Pause". It now waits for the real button-up, and any pending single-click toggle timer is cancelled before the menu opens.
### 0.0.51 — fullscreen overlay control bar + playback context menu

- New: **fullscreen overlay control bar** — in fullscreen, move the mouse to the bottom of the screen and a control bar appears (prev / play-pause / stop / next, seek bar, duration, volume, subtitle menu, exit fullscreen); it hides about 2 seconds after the pointer leaves.
- New: **playback context menu** — right-click on the video while playing or fullscreen for play/pause, previous/next, stop, back 10 s / forward 30 s, playback speed, subtitles (external file / track / delay / secondary), audio output, fullscreen toggle, playlist and settings.
- Fixed (technical): the video surface is a libVLC HwndHost, which paints over any WPF element in the same window; the overlay bar is hosted in a separate top-level Popup so it actually floats above the video.
- Fixed (technical): the context menu used to open inside the mouse hook and was immediately dismissed by the very same right-click ("click outside the menu"); it now opens one beat later, and uses the menu style that supports submenus (the global template has no `ItemsPresenter`).
- Added `ExitFullscreen` / `SeekBack10` / `SeekForward30` strings in all 9 UI languages.

### 0.0.50 — code review: UI freezes and silent failures

- Fixed: the libVLC runtime update and the AI subtitle model download extracted their zip **on the UI thread** (tens of MB, thousands of files), freezing the window; users killed the process right in the middle of swapping the runtime. Extraction now runs on the thread pool.
- Fixed: `HelpTitle` was defined twice; the later entry won, so the help page's `<title>` showed the app name instead of "User Manual". Split into `HelpTitle` / `HelpHeading`.
- Fixed: opening a deleted or moved file did nothing — the startup path was dropped by a `File.Exists` filter, and dead playlist entries showed "Playing" at a permanent 0:00. Both now report "File not found or moved: xxx".
- Fixed: subtitle resampling allocated a `byte[2]` per sample on the WASAPI callback thread; it now writes bytes directly.

### 0.0.49 — code review: stability and resource leaks

- Fixed (destructive): the libVLC runtime update used to wipe the directory before extracting, so a failed extraction destroyed the only working runtime (the app then refused to open any video). Extraction now goes to `runtime.staging` and the live directory is swapped in only after `libvlc.dll` is verified; on failure the old runtime stays, and an interrupted swap is restored on next start.
- Fixed: AI subtitle startup releases the half-initialized recognizer/capture instead of leaving them in the fields.
- Fixed: secondary subtitles auto-detect GBK/GB18030 (reading GBK files as UTF-8 produced garbage). Order: BOM → strict UTF-8 → GB18030 → lenient UTF-8.
- Fixed: cast slices left behind by a crash or power loss (`cache\slices\slice_*.ts`, hundreds of MB each) are cleaned before the next slice, skipping ones in use.
- Fixed: a failed cast-device discovery no longer reaches the fatal handler; it only shows a status-bar message.
- Fixed: invalid media paths no longer throw, and the per-file `Media` wrapper is disposed (no accumulating native handles when switching files).

### 0.0.48 — subtitle menu crash fixed

- **Fixed**: the subtitle chip crashed the app (`InvalidCastException: MS.Internal.NamedObject → System.Windows.Style`, followed by a bogus NullReferenceException dialog). Root cause: the `DarkSubmenuItem` style referenced itself with `{StaticResource DarkSubmenuItem}`; during style parsing it is not registered yet, so the lookup yielded `DependencyProperty.UnsetValue`, which WPF then cast to `Style` when generating menu containers, throwing inside layout
- **Fixed**: self-reference now uses `{DynamicResource DarkSubmenuItem}` (resolved at runtime)
- **Hardened**: menu building (subtitle / theme / speed / audio output) is wrapped in try/catch — a failing menu reports in the status bar instead of terminating playback

### 0.0.47 — stop forcing defaults, guide honestly instead

- **Fixed (destructive)**: the 0.0.45–0.0.46 "real takeover" deleted `FileExts\.<ext>\UserChoice` entries pointing at other players. Windows immediately regenerates it from its built-in recommendations (plus a hash-verified `UserChoiceLatest` on 11 24H2), so formats that *had* been pointing at this player got locked back to **Media Player** — the symptom being "`.mp4` shows the FlyFire icon but `.mkv` reverted". `UserChoice`/`UserChoiceLatest` are no longer touched at all
- **Changed**: `TakeOverAll()` now only does three safe things — write the fallback `HKCU\Software\Classes\.<ext>` value (previous owner backed up) → register `RegisteredApplications` + `Capabilities` → `SHChangeNotify` to refresh the icon cache → open `ms-settings:defaultapps?registeredAppUser=FlyFire DLAN Player`
- **Changed**: the status bar reports the real "x/42 effective" count and tells you to pick this player per format, instead of claiming success while double-click still opens something else
- **Changed**: `--register-defaults` exits 0 whenever the registry writes succeeded (a fresh install often shows 0 effective, which is not a failure) and logs "wrote default candidates: N effective"
- **Why the app cannot do it**: on Windows 10/11 the effective default is held by `UserChoice`/`UserChoiceLatest` with a system hash (unknown salt), so third parties can neither write nor forge it; `IApplicationAssociationRegistration.SetAppAsDefault` crashed with `0xC0000005` on our test machine. The only Microsoft-supported path is one click in the Settings page

### 0.0.46 — single instance, double-click always plays

- **Fixed**: with the app already running, double-clicking another video spawned a **second process**. Both instances validate/unpack `runtime\libvlc` ("wipe the folder, then extract"), so the newer one deleted the `libvlc.dll` the other was using — the new window showed no playback and the playing one crashed. Now the first process owns a named mutex and listens on a named pipe; later launches forward the file path and exit (if forwarding fails, the app falls back to an independent launch instead of locking the user out)
- **Added**: forwarded files start playing immediately in the existing window, which is restored from minimized state and brought to the front
- **Engineering**: the pipe listener runs on the thread pool and must not touch `DispatcherObject`s (`Application`/`MainWindow`), so the `Dispatcher` is captured on the UI thread at startup

### 0.0.45 — black-screen/crash fix and real default-association takeover

- **Fixed (critical, introduced in 0.0.41 and present through 0.0.44)**: video loaded, duration was readable and the state said "playing", but the picture stayed black/white, time stuck at 00:00, and pause/seek froze. Root cause: `PlaybackService.BuildCore` called `ApplyAudioDevice` → `SetOutputDevice` **synchronously inside the `Playing` event callback**; `libvlc_audio_output_device_set` waits for the audio-output thread, which was waiting for that very callback → **deadlock**. Because the code sent an empty device id when the user had never picked one, every user hit it with every file. Now the device is applied only when the user actually chose one, always on the thread pool, delayed 200 ms, with double validation of kernel generation and instance
- **Fixed**: default association writes `Classes\.ext`, deletes foreign `UserChoice` and registers `RegisteredApplications` + `Capabilities` (**the deletion part proved harmful and was reverted in 0.0.47**)
- **Added**: installer file-association task (checked by default) invoking `--register-defaults`
- **Extended**: supported extensions 31 → 42 (`.m4v .qt .mpe .m1v .m2v .mp2v .3g2 .mxf .wtv .dvr-ms .amv`)

### 0.0.44 — fourth review

- **Fixed (data loss)**: `history.json` / `playlist.json` were written with a plain truncate-then-write; a kill mid-write left half a JSON file and the loader silently fell back to empty. Introduced `JsonFileStore.WriteAtomic` (`.tmp` → `File.Replace`), now used by settings, history and playlist
- **Fixed (crash on close)**: the WASAPI capture callback for voice subtitles had no exception guard; `ObjectDisposedException` raced out of `Stop()` into `AppDomain.UnhandledException` and killed the process

### 0.0.43 — third review

- **Fixed**: the double-click timer recorded every left click system-wide, so clicks in other apps followed by one click in the player could be mistaken for a double-click and enter fullscreen. Now only clicks hitting a window of this process are recorded
- **Fixed**: cast monitoring wrapped the whole `while` in one `try`, so a single timeout permanently stopped the loop; now caught per iteration
- **Added**: audio output device persisted in `settings.json`

### 0.0.42 — second review

- **Fixed**: reusing `HttpClient` while changing `Timeout` per request threw `InvalidOperationException` after the first request ("casting works once", "share browsing only one level deep"); now a fixed infinite client with per-request `CancellationTokenSource`
- **Fixed**: switching audio device passed `module=""`, which libVLC ignores; only `module=NULL` switches immediately

### 0.0.41 and older

Full history (0.0.37–0.0.41: security/robustness review fixes, multi-monitor fullscreen, installer, history/playlist, hardware-decode fallback, equalizer, subtitles, casting) is documented in the Chinese README: [`README.md`](README.md).

## Not implemented yet

- Media library (X04) and offline cache (X05) entry points exist as placeholders
- Technical notes: `docs\需求文档.md` section 9

## Build & run

Requires the .NET 10 SDK (this machine uses a user-level SDK in `%USERPROFILE%\.dotnet`).

```powershell
$env:PATH = "$env:USERPROFILE\.dotnet;$env:PATH"
dotnet build FlyFire.DlanPlayer.slnx
dotnet run --project src/FlyFire.DlanPlayer/FlyFire.DlanPlayer.csproj
```

On first launch the libVLC runtime (≈77 MB) is downloaded to:

```
%LOCALAPPDATA%\FlyFire DLAN Player\runtime\libvlc\3.0.21
```

## LAN discovery & firewall

Device discovery uses UDP 1900 (SSDP) plus HTTP/SOAP to the devices. System proxies are bypassed for LAN requests inside the app. If the firewall blocks discovery, allow the LAN subnet with an elevated PowerShell (rules are not bound to the exe path, so they survive upgrades):

```powershell
New-NetFirewallRule -DisplayName "FlyFire - allow LAN device responses (192.168/16)" `
  -Direction Inbound -Action Allow -Protocol UDP -RemoteAddress 192.168.0.0/16 -Profile Any
New-NetFirewallRule -DisplayName "FlyFire - allow access to LAN devices (192.168/16)" `
  -Direction Outbound -Action Allow -Protocol TCP -RemoteAddress 192.168.0.0/16 -Profile Any
```

When casting a **local file**, the app starts a LAN HTTP share on a random high port so the renderer can pull it. If the firewall blocks it, add:

```powershell
New-NetFirewallRule -DisplayName "FlyFire - local file cast HTTP share" `
  -Direction Inbound -Action Allow -Protocol TCP -LocalPort 49152-65535 -RemoteAddress 192.168.0.0/16 -Profile Private
```

**Casting notes**: the cast button is enabled only while something is playing locally (or already casting). It runs a ~3 s discovery before listing renderers; local files are published as a LAN HTTP URL, so the renderer must be able to reach this machine. Playback start is aligned with local progress and verified by reading back; afterwards the renderer plays on its own and local play/pause/seek push commands without continuous correction. Local audio is muted while casting and can be restored from the control bar. Diagnostics are written to `%LOCALAPPDATA%\FlyFire DLAN Player\logs\cast.log`.

## Release process

Every version is published into its own directory `publish/<version>/`; historical versions are never overwritten.

The one-command pipeline `tools\auto-release.ps1` compares the csproj `<Version>` with GitHub, commits and pushes, builds the installer and publishes the release. It is idempotent:

```powershell
# publish if there is a new version, otherwise exit
powershell -NoProfile -ExecutionPolicy Bypass -File tools\auto-release.ps1

# check only: no commit, no build, no release
powershell -NoProfile -ExecutionPolicy Bypass -File tools\auto-release.ps1 -DryRun
```

Prerequisites: `git` and `gh` on PATH with a completed `gh auth login`, .NET SDK 10 and Inno Setup 6 installed.

## Third-party components

- libVLC runtime (bundles FFmpeg): LGPL/GPL plugins, obligations met under GPLv3 as a whole
- LibVLCSharp / CommunityToolkit.Mvvm / Microsoft.Extensions.DependencyInjection
- Vosk small Chinese model `vosk-model-small-cn-0.22` for live subtitles, verified against a fixed SHA256

## License

Copyright (C) 2026 HiyouHe

Released under the **GNU General Public License v3.0**; see [`LICENSE`](LICENSE).

You may run, study, modify and redistribute this program; derivative works must be released under the same GPLv3 and ship the complete source to their recipients. Commercial use is allowed under the same terms.

- Source: <https://github.com/HiyouHe/FlyFire-DLAN-Player>
- Issues: <https://github.com/HiyouHe/FlyFire-DLAN-Player/issues>
- The installer ships no playback core: the libVLC runtime is downloaded on first launch (multi-source with SHA256 verification), so distributing the installer carries no libVLC redistribution obligation

