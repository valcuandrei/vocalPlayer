# Vocal Player

A free, offline Windows media player that reads subtitles aloud, for people who cannot comfortably read them.

- Plays local movies and narrates SRT, ASS, SSA and WebVTT files, and text subtitles inside MKV, WebM and MP4.
- Natural offline voices. Romanian first, with voices for many other languages to download in the settings.
- Lowers the movie while speaking. With surround sound it lowers mainly the dialogue.
- Speaks faster, runs late or pauses the movie when narration does not fit, as you prefer.
- In English and Romanian. Follows Windows, or choose in Settings, Interface.
- Large high-contrast controls, scaling, full keyboard use, names for screen readers.
- Remembers where you stopped and how each movie was set up. No account, no telemetry.

**Status:** all V1 features are implemented and being reviewed (M2). There is no installer yet. See
[.docs/PROGRESS.md](.docs/PROGRESS.md) for what has and has not been verified.

## Requirements

- Windows 10 (2004 or later) or Windows 11, x64
- .NET SDK 10.0.405 or a later 10.0 feature band

## Build, test, run

```powershell
# Once: the offline neural voice (about 250 MB, into %LOCALAPPDATA%\VocalPlayer\tts)
powershell -ExecutionPolicy Bypass -File scripts\get-tts.ps1

dotnet build
dotnet test
dotnet run --project src\VocalPlayer

# Optionally open a movie directly. Matching subtitles next to it load automatically.
dotnet run --project src\VocalPlayer -- "D:\Movies\film.mkv" "D:\Movies\film.srt"
```

Without the neural voice, the player uses a Romanian Windows voice if one is installed.

## Main shortcuts

| Key | Action |
|---|---|
| Space | Play or pause |
| Left, Right | 10 seconds back or forward, with Ctrl 1 minute |
| Up, Down | Movie volume, with Ctrl narration volume |
| F, F11, Escape | Fullscreen, leave fullscreen |
| N, S | Narration on or off, show or hide subtitles |
| A, Shift+S | Next audio track, next subtitles |
| Z, X | Subtitles and narration earlier or later |
| [, ] | Movie slower or faster |
| Ctrl+O, Ctrl+L, F2 | Open a movie, load subtitles, settings |

All of them except F11 and Escape can be changed in the settings.

## License

[MIT](LICENSE). Third-party components have their own licenses, listed in
[.docs/ARCHITECTURE.md](.docs/ARCHITECTURE.md#dependencies-and-licenses).
