# Working on Vocal Player

Small freeware Windows player that narrates subtitles. Priorities: reliability, accessibility, simplicity.
Read `.docs/DECISIONS.md` (agreed requirements) and `.docs/PROGRESS.md` (current state) first.

## Rules

- **All green or no commit.** Never commit, push or tag without the owner's explicit approval.
- Do not start a milestone before the owner has accepted the previous one.
- Do not remove or downgrade an agreed requirement; raise it with the owner.
- No new layers, frameworks, services or documents without a concrete need.
- Never claim audible playback works because an API call or a test succeeded. Only listening proves it.
- No telemetry, accounts or required network access.
- Check the license of every new dependency and voice, including what the voice was fine-tuned from.
- Update `.docs/` in the same change as the behaviour it describes.
- Every text the user can see or hear goes in `Localization/Strings.resx` and every translation. Never show `Exception.Message`.
- Tabs for indentation. Warnings are errors.

## Commands

```powershell
dotnet build
dotnet test
dotnet run --project src\VocalPlayer
scripts\package.ps1   # tests, then dist\
```

`dotnet test` includes real LibVLC decoding (about 20 seconds). Speech tests skip when their voice is not installed;
run `scripts\get-tts.ps1` so that they do not.

## Pitfalls

- LibVLC events, audio callbacks and `Media.Parse` completions run on LibVLC threads. Do not call or release LibVLC there.
- LibVLC audio times are on `LibVLC.Clock` (microseconds), not movie positions.
- GPL code (Piper, espeak-ng) stays in the worker process. Never link or load it into the player.
- NuGet lists a stray `NAudio.Wasapi` 22.0.0, which is an old build. Stay on 3.x.
- `MediaPlayer.Stop` and a fresh `Media` precede every start; resuming and track choices are media options.
- Text subtitles are never drawn by LibVLC. `:sub-track` with a missing index keeps its automatic choice off.
- Items in lists need a `ToString`, because that is what screen readers say.
- Set `VOCALPLAYER_DATA` to a temporary folder when running the application for a test.
- All user playback commands go through `NarrationController`, otherwise stale narration can survive a seek.
