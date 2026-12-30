# Vocal Player

A free, offline Windows media player that reads subtitles aloud, for people who cannot comfortably read them.

- Plays local movies and narrates SRT, ASS, SSA and WebVTT files, and text subtitles inside MKV, WebM and MP4.
- Natural offline voices. Romanian first, with voices for many other languages to download in the settings.
- Lowers the movie while speaking. With surround sound it lowers mainly the dialogue.
- Speaks faster, runs late or pauses the movie when narration does not fit, as you prefer.
- In English and Romanian. Follows Windows, or choose in Settings, Interface.
- Large high-contrast controls, scaling, full keyboard use, names for screen readers.
- Remembers where you stopped and how each movie was set up. No account, no telemetry.

**Status:** version 0.1.0-preview.1, private. All planned features work, but there is no public download yet, and it has not
been tried on a clean computer. [.docs/PROGRESS.md](.docs/PROGRESS.md) lists what has been verified and what has not.

## Using it

Needs Windows 10 (2004 or later) or Windows 11, x64. The packages contain everything else: .NET, LibVLC, the Piper speech
engine and the Romanian voice Mihai. They work without an internet connection. Only downloading more voices needs one.

- **Installer:** `VocalPlayer-Setup-win-x64.exe` installs for the current user, without administrator rights.
- **Portable:** extract all of `VocalPlayer-Portable-win-x64.zip`, then start `VocalPlayer.exe`.

The packages are not digitally signed, so Windows may warn before the first start. That start can take several seconds.

Open a movie with Ctrl+O or drop it on the window. Subtitles with a matching name beside the movie load automatically.
Voices, synchronization, sound and scaling are in the settings (F2).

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

## Your data

Settings, history and prepared narration stay on your computer, in `%LOCALAPPDATA%\VocalPlayer`, or in the `Data` folder
beside the portable version. Uninstalling asks before deleting them.

## Limitations

- Embedded text subtitles are narrated from MKV, WebM and MP4 only. Image subtitles are displayed, not read aloud.
- ASS subtitles are shown as plain text, without their styling.
- Local files only, no streaming.

## Development

Needs the .NET SDK 10.0.405 or a later 10.0 feature band.

```powershell
# Once: the offline neural voice (about 250 MB, into %LOCALAPPDATA%\VocalPlayer\tts)
powershell -ExecutionPolicy Bypass -File scripts\get-tts.ps1

dotnet build
dotnet test
dotnet run --project src\VocalPlayer

# Optionally open a movie directly
dotnet run --project src\VocalPlayer -- "D:\Movies\film.mkv" "D:\Movies\film.srt"
```

Without the neural voice, the player uses a Romanian Windows voice if one is installed.

To test and build the installer, the portable version and their checksums in `dist\`:

```powershell
winget install JRSoftware.InnoSetup   # once
powershell -ExecutionPolicy Bypass -File scripts\package.ps1
```

The design is described in [.docs/ARCHITECTURE.md](.docs/ARCHITECTURE.md), the agreed requirements in
[.docs/DECISIONS.md](.docs/DECISIONS.md).

## License

[MIT](LICENSE), except `piper_worker.py`, which is GPL-3.0-or-later like the Piper engine it runs. Third-party components
have their own licenses, listed in [.docs/ARCHITECTURE.md](.docs/ARCHITECTURE.md#dependencies-and-licenses).
