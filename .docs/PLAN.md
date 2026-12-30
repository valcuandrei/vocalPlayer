# Plan

## M1 Technical proof of concept (accepted)

Prove the multimedia architecture with a minimal interface: LibVLC playback, offline Romanian neural speech mixed with
movie audio, SRT, buffering, seeking and pausing without stale narration, separate volumes, conventional and center
ducking with fallback, basic adaptive synchronization.

**Accepted when** automated tests pass and the owner has completed this checklist by listening:

1. Open a stereo movie with a Romanian `.srt` of the same name. Movie and narration are both audible and clear.
2. Lips and sound stay in sync, at the start and after 20 minutes.
3. Diacritics (ă â î ș ț) are pronounced correctly.
4. The movie gets quieter during speech and returns smoothly.
5. Open a 5.1 movie. With Intelligent ducking, music and effects stay up while dialogue drops. Compare Conventional.
6. Fast dialogue is spoken faster but stays comfortable. Automatic pauses are acceptable, not annoying.
7. Seek with the slider and buttons, and pause mid-sentence. Old narration is never heard.
8. Both volume sliders act independently.
9. Switch the Windows output device, or unplug headphones, during playback. Sound continues on the new device.
10. Temporarily rename `%LOCALAPPDATA%\VocalPlayer\tts`. Narration uses the Windows voice.

## M2 Complete V1 (accepted)

The remaining requirements D002 to D008: final accessible interface, all subtitle formats and tracks, all
synchronization modes, speed and offsets, voice packs, settings, history, disk cache.

**Accepted when** each decision D001 to D008 is demonstrably met and the owner approves keyboard and screen reader use. Suggested checks:

1. Play a real movie to the end. Sound, picture and narration stay together.
2. Try each synchronization mode in a scene with fast dialogue.
3. Change speed, voice and subtitle timing while playing. No sentence is repeated or spoken over another.
4. Close the player in the middle of a movie and reopen it. Position, tracks, voice and volumes return.
5. Drop a movie on the window, then a subtitle file.
6. Do all of the above with the keyboard only, in a window and in fullscreen.
7. Do it again with Narrator or NVDA. Every control has a clear name, and status changes are announced.
8. Set the interface to 200%. Everything can still be reached.
9. Use the player in Romanian. Every text sounds natural, and nothing is left in English.

## M3 Distribution

**First step, private preview:** an installer and a portable version for one person, built by `scripts\package.ps1`.
**Second step, public release:** the license review, a digital signature and the obligations listed in `PROGRESS.md`.

Self-contained build with native dependencies and Inno Setup installer, verified licenses and third-party notices.

**Accepted when** the installer works on a computer without development tools or VLC, and a person has heard movie and
narration together on it.
