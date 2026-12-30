# Architecture

One WPF application, one test project. MVVM is a main view model, one for the voice list, and a small `RelayCommand`.

```
            video ─────────────────────────────► window
LibVLC ───┤
            decoded audio + due times ─► MovieAudioBuffer ─┐
                                                           ├─► AudioMixer ─► AudioOutput (one WASAPI stream)
subtitles ─► SpeechQueue ─► ITtsEngine (cached) ───────────┘
              ▲                                  ▲
              └──────── NarrationController ─────┴─► pauses, resumes and seeks the movie
```

| Folder | Responsibility |
|---|---|
| `Subtitles` | Encodings, formats, embedded tracks, finding and choosing subtitles |
| `Speech` | Engines, fallback, cache, voices, generating narration ahead of time |
| `Audio` | Movie audio timing, channel layouts, ducking, mixing, output device |
| `Playback` | LibVLC, movie clock, deciding when to speak and when the movie waits |
| `Data` | Settings, history, storage locations |
| `UI` | Controls, styles, shortcuts |
| `Localization` | Texts in each language, explaining errors |

## Why movie audio goes through our own mixer

The simplest design would let LibVLC play the movie and play speech in a second stream. It was rejected because LibVLC
has no runtime control over single channels, so intelligent ducking (D005) is impossible with its own output.

With LibVLC's audio callbacks we receive decoded PCM for every channel, mix speech into it and open **one** output
stream. Movie and narration therefore cannot compete for the device, land on different devices or drift apart.

The price is that audio/video sync becomes our job. LibVLC 3 cannot ask a callback output how late it is, so it never
corrects drift. `MovieAudioBuffer` does this: each block carries a due time on LibVLC's clock, and WASAPI reports how
much audio is still queued, so the error is known for each read. Errors above 60 ms are corrected by skipping or
waiting, smaller ones by reading 0.4% faster or slower.

### Measured LibVLC 3.0.24 behaviour

These are observations from test files with a different tone in each channel, not documented guarantees.

- Blocks arrive about 1.1 s before they are due, as 16-bit PCM.
- After a pause, later due times move by the length of the pause. Buffered audio must be moved too.
- A seek flushes the output.
- Decoded surround arrives as FL FR, sides, backs, C, LFE. For 5.1 that is FL FR BL BR C LFE.
- **Uncompressed PCM is not reordered** and stays in WAVE order (FL FR C LFE ...), so the layout depends on the codec.
- For 3.0, 3.1 and 4.0 the callback output assumes layouts without a center and loses it. Requesting 6 channels keeps
  it. The rear channel of 4.0 is still lost.

### Ducking

Intelligent mode lowers only the center channel. It falls back to conventional ducking when the track has no center, or
until the center has carried any sound, because some 5.1 tracks are stereo with empty channels. Output is stereo, or 5.1
when Windows is configured for at least six channels. A limiter prevents clipping.

## Subtitles

Text subtitles are read completely before playback, because narration is generated ahead. LibVLC can only show embedded
tracks as they play, so `MatroskaSubtitles` and `Mp4Subtitles` read them from the file. They cover text tracks in MKV,
WebM and MP4. Tracks in other containers, and image tracks, are drawn by LibVLC and not narrated. The two readers are
matched by track order, and if they disagree nothing is narrated. An existing library (libse) was rejected because it
brings in a graphics stack.

Text is drawn by the application, in a transparent window that LibVLCSharp keeps above the video. In fullscreen the same
window holds the controls.

## Narration timing

`NarrationController` is a small state machine ticking every 15 ms, tested without media. `SpeechPlan` decides how fast
each cue is spoken. A cue may use the time until the next cue starts, divided by the movie's speed.

| Mode | Speech | When it still does not fit |
|---|---|---|
| Adaptive (default) | Up to the comfortable limit, 135% unless changed | The movie pauses |
| Speak faster | Up to 250%, beyond which voices are unintelligible | Later narration starts late |
| Let narration run late | Chosen pace | Later narration starts late |
| Pause the movie | Chosen pace | The movie pauses |

Speech is generated again at the needed speed, which sounds better than stretching audio. Overruns below 250 ms are
ignored. The two pausing modes also wait when speech is not generated yet. Changing speech settings during playback
replaces the queue without interrupting or repeating a sentence.

By default 30 s of narration are ready before playback and 90 s during it. Both are configurable.

## Speech

Piper runs in a worker process (`piper_worker.py`) that keeps the voice loaded and exchanges JSON and PCM over pipes.
A separate process keeps GPL code out of the MIT application, and a speech crash cannot stop the movie. The worker exits
when the player does. If Piper is missing or fails, `FallbackTtsEngine` switches to a Windows voice of the same language
for the session.

On the development computer Piper generates Romanian speech 9 to 16 times faster than real time.

`SpeechCache` stores each utterance as a WAV file named by a hash of voice, voice version, text and speed, so any change
simply misses. The least recently used files are deleted above the limit.

`voices.json` lists the voices that can be downloaded, pinned to one revision of the piper-voices repository with
SHA-256 hashes. Downloading a voice is the only network access, and only happens on request.

The runtime is the official embeddable Python with the published wheels. Piper also has a C++ library, but no prebuilt
Windows binaries of it. Building it could shrink the download and is worth reconsidering for M3.

## Stored data

Everything is in `%LOCALAPPDATA%\VocalPlayer`. The portable version, recognized by `portable.txt` beside the program, uses
its own `Data` folder instead. `VOCALPLAYER_DATA` overrides both, for tests.

| Path | Content |
|---|---|
| `settings.json` | Application settings and the preferences new movies start with |
| `history.db` | SQLite: position and preferences for each movie, by path |
| `cache\` | Generated speech |
| `tts\` | Piper and downloaded voices |

Damaged settings or history are renamed to `.invalid` and replaced.

## Interface

WPF's Fluent dark theme, or its high contrast variant when Windows uses a contrast theme. Its translucent backdrop is
switched off because it showed through the black bars beside the video. Shortcuts act only when the focused control does
not use the key.

### Languages

All texts are in `Localization/Strings.resx` (English) and `Strings.ro.resx`. XAML uses `{loc:Loc Key}`, code uses
`Localizer.Text`. Both look the text up again when the language changes, and messages that stay on screen are kept as
`LocalizedText` for the same reason.

**To add a language:** copy `Strings.resx` to `Strings.{code}.resx`, translate it, and add the code to
`Localizer.Supported`. The tests report missing texts, wrong placeholders and texts that do not fit.

- Messages from .NET are only in English, so they are never shown. `Errors.Describe` explains a failure instead, with an
  error code when the cause is unknown.
- Names of languages and countries come from ICU, which is part of Windows.
- `MessageWindow` replaces the Windows message box, whose buttons follow the language of Windows and not ours.
- Numbers and dates follow the Windows regional settings.

## Packaging

`scripts\package.ps1` runs the tests, publishes once, and makes both packages from the same files:

- `dist\VocalPlayer-Setup-win-x64.exe`, from `installer\VocalPlayer.iss`. Installs for the current user.
- `dist\VocalPlayer-Portable-win-x64.zip`, the same files with `portable.txt`.

Points that are easy to miss:

- onnxruntime needs `msvcp140.dll` and `msvcp140_1.dll`, which Windows does not include. Without them the player would
  quietly use a Windows voice. They are placed beside `python.exe`.
- The speech engine comes from pinned downloads in `artifacts\`, never from the developer's own installation.
- LibVLC's `plugins.dat` is generated while packaging. If file times change, for example in another time zone, LibVLC
  ignores it and starts about a second slower.
- Python code is compiled in advance, because the player does not write into its own folder.
- The installer leaves its language in `language.txt`. It counts until the user chooses another one in the settings.
- The player holds a mutex so that the installer notices that it is running.

## Dependencies and licenses

This is an engineering review, not legal advice.

| Component | Version | License | Notes |
|---|---|---|---|
| LibVLCSharp, LibVLCSharp.WPF | 3.10.2 | LGPL-2.1-or-later | Dynamically linked, replaceable DLL |
| VideoLAN.LibVLC.Windows | 3.0.24 | LGPL-2.1-or-later | The LGPL package, not the separate GPL one |
| NAudio.Wasapi | 3.4.0 | MIT | |
| Microsoft.Data.Sqlite (includes SQLite) | 11.0.1 | MIT, SQLite is public domain | |
| piper-tts (includes espeak-ng) | 1.9.3 | GPL-3.0-or-later | Separate process |
| `piper_worker.py` | | GPL-3.0-or-later | Our file, imports piper-tts |
| CPython embeddable | 3.14.11 | PSF-2.0 | |
| onnxruntime | 1.32.0 | MIT | |
| numpy | 2.6.0 | BSD-3-Clause and others | |
| pathvalidate | 3.3.1 | MIT | |
| Visual C++ runtime | 14.51 | Microsoft redistributable | From the msvc-runtime package, signature checked |
| Voice `ro_RO-mihai-medium` | piper-voices `b35e8d70` | CC0 dataset, CC0 base | See below |
| xunit.v3 | 4.0.4 | Apache-2.0 | Tests only |

- **LibVLC:** the LGPL package still contains an x264 encoder plugin, and x264 is GPL. The build excludes it, together
  with streaming, muxing and visualization plugins. The remaining plugins need a license check before M3.
- **Voice:** most Piper voices descend from the "lessac" voice, whose recordings are limited to research use. Older
  copies of `mihai` do too. The pinned revision was retrained from the CC0 "rdh" voice and needs Piper 1.5 or later, so
  the archived MIT version of Piper is not an option. Keep the pin, and ship `MODEL_CARD` with the voice.
- **Downloadable voices:** `voices.json` contains only voices whose own data and base voice both permit redistribution
  according to their model cards. That excludes everything descending from lessac or ryan. The interface shows each
  voice's license and source, and its `MODEL_CARD` is stored with it. zh_CN-chaowen and ja_JP-kokoro are left out because
  they need extra Python packages.
- **GPL:** distributing Piper requires its license text and corresponding source, or a written offer.
