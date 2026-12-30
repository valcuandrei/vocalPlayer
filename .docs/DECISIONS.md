# Decisions

Requirements agreed with the owner. Changing one needs the owner's approval.

## D001 Platform

Windows 10 and 11, x64 only.

## D002 Text-to-speech

- Free offline neural TTS first, native Windows TTS as fallback. No paid APIs, cloud inference or mandatory GPU.
- Downloadable voice packs. Romanian is essential; more languages through available voices.
- Redistribution licenses of the engine and of each voice are verified.
- The engine can be replaced without rewriting playback.

## D003 Subtitles

- SRT, ASS, SSA, WebVTT and embedded text tracks.
- Automatic detection of matching external files, manual loading, track selection.
- Correct Unicode, Romanian diacritics and common legacy encodings.
- Image-based subtitles are shown where supported. Narrating them (OCR) is outside V1.

## D004 Synchronization and buffering

- Four modes: accelerate to fit; continue and delay later narration; pause the movie; **adaptive** (default), which
  combines comfortable acceleration with automatic pauses.
- Narration is generated in advance, with a configurable initial buffer, and continues in the background.
- Persistent disk cache, invalidated when text, voice or relevant settings change.
- Correct seeking, pausing, resuming, speed changes and track changes, without stale or overlapping narration.

## D005 Audio

- Ducking modes: off, conventional (all channels), intelligent (mainly the center channel of surround tracks), with
  automatic fallback to conventional when the layout is unsuitable.
- Independent movie and narration volume, configurable strength and restoration delay, smooth fades.
- Correct channel mapping and downmixing, audio and video stay in sync.
- Intelligent ducking is not guaranteed dialogue isolation.

## D006 Playback

- Local files, including mounted drives, in the common formats LibVLC supports.
- Multiple audio and subtitle tracks, hardware decoding, speed control, audio and subtitle offsets, fullscreen,
  remembered position.
- No HTTP streaming, IPTV, media servers, online subtitle search or streaming platforms.

## D007 Interface and accessibility

- Minimalist, dark, high contrast, large targets, adjustable scaling, drag and drop.
- Full keyboard navigation, configurable shortcuts, screen reader support.
- Auto-hiding fullscreen controls, visible buffering indicator, dedicated narration settings, advanced settings out of
  the way.

## D008 Persistence

- Per movie: position, tracks, external subtitle, voice, timing adjustments, volumes, synchronization and ducking.
- Recent movies, narration cache with a configurable limit and automatic cleanup, clearing of one movie or everything.
- SQLite for history, JSON for settings. No accounts, telemetry or mandatory network.

## D009 Testing

- xUnit for core logic; focused integration tests for media, TTS, caching and synchronization.
- Manual desktop acceptance, and clean-machine acceptance before release.
- Small synthetic or licensed fixtures. No custom desktop test framework.
- Audible playback is never claimed from an API call. **All green or no commit.**

## D010 Interface languages

- English and Romanian, both complete. One of the main intended users does not speak English.
- Follows the Windows display language until the user chooses in the settings, and uses English when Windows is in an
  unsupported language. The choice is remembered and applied without a restart.
- Independent of the subtitle language and of the voice.
- Standard .NET resources, separate from the code. Adding a language must stay simple.
