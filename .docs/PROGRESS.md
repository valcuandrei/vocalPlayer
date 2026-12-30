# Progress

**M1:** accepted by the owner after listening to a real movie with Romanian neural narration: both sources clear, voice
much better than the Windows one, no noticeable lag or buffering.

**Current:** M2 implemented, waiting for the owner's review. M3 has not started.

## Verified for M2

- Automated: 147 tests, including real LibVLC decoding at other speeds and offsets, track switching, embedded subtitles,
  Piper and the Windows voice.
- The running application, driven through its interface on synthetic movies: start screen, settings, fullscreen with
  hiding controls, embedded and image subtitles, changing tracks, remembered preferences, scaling, replay, downloading,
  using and removing a voice, clearing everything, running without Piper.
- A recording of what the application sent to Windows: movie and speech both present, only the center channel lowered,
  the movie paused while long narration finished.

- Romanian and English interface: complete translations, following Windows, remembering the choice, switching at once
  with a movie open. Automated layout checks of the start screen, controls, settings and questions from 100% to 250%, also
  on a small laptop screen, found nothing cut off or overlapping.

## Not verified

- Long playback, and any other computer. Still outstanding from M1.
- By ear: the three new synchronization modes, other speeds, voices other than Mihai.
- The Romanian wording, by a native speaker. A Windows installation in Romanian: only the choice of language is tested.
- A screen reader. Names and announcements are provided, but nobody has listened to Narrator or NVDA use them.
- Drag and drop with a real mouse, and Windows contrast themes.
- 5.1 output hardware, switching the output device.
- Subtitles in large real MKV and MP4 files. The readers were tested on small files made with FFmpeg.

## Known limitations

- Embedded text is narrated from MKV, WebM and MP4 only. In other containers it is displayed.
- ASS subtitles are shown as plain text, without their styling and positions.
- A large MKV without an index for its subtitles must be read completely first, which is slow from a slow disk.
- History belongs to a file path. A moved or renamed movie starts fresh.
- A voice speaks one language. Subtitles in another language produce a notice, not a change of voice.
- 7.1 is folded to 5.1 or stereo. The rear channel of a 4.0 track is lost.
- The output channel count is chosen at startup. Switching from stereo to a surround device keeps stereo.
- Adaptive pauses can be frequent in fast dialogue. The other modes avoid them.
- The Windows file dialog has a translated title and filter, but its buttons follow the language of Windows.
- WPF has no Romanian, so a screen reader may say the kind of a control ("button") in English. Its name is Romanian.
- `settings.json`, the error log and error codes are in English.
- The first start is slow while LibVLC builds its plugin cache.

## For M3

- Check the license of every remaining LibVLC plugin.
- Ship LibVLC's `plugins.dat`, since an installed folder is read-only.
- Check whether onnxruntime needs the Visual C++ runtime on a clean computer.
