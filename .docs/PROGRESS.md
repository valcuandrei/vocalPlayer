# Progress

**M1:** accepted by the owner after listening to a real movie with Romanian neural narration: both sources clear, voice
much better than the Windows one, no noticeable lag or buffering.

**M2:** accepted by the owner.

**Current:** M3, private preview 0.1.0-preview.1 for one person. Not published. The public release has not been prepared.

## Verified for the private preview

On the development computer, which is **not** a clean one:

- The portable version, unpacked in a folder with spaces and Romanian letters, narrated a movie. It loaded LibVLC, Piper,
  Mihai and the C++ runtime from its own folder only, opened no network connection while being watched, and wrote only to
  its own `Data` folder. The sound it sent to Windows contained both movie and speech.
- The installer: Romanian screens, no administrator, shortcuts, the chosen language used by the player, removal of
  everything it installed, personal data kept unless the user agrees to delete it, refusal while the player runs.

## Verified for M2

- Automated: 148 tests, including real LibVLC decoding at other speeds and offsets, track switching, embedded subtitles,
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
- The first start can take several seconds, while Windows checks the new files.

## Before a public release

- **Clean computer:** nobody has tried either package on one yet.
- **GPL (Piper, espeak-ng):** the packages contain the license and links to the source. A public release must make sure
  that the exact source stays available, also the revision of espeak-ng.
- **LGPL (LibVLC, LibVLCSharp):** the same for the source. LibVLC's plugins need a license check one by one; only x264
  and the plugins that we do not use are left out so far.
- **Voices:** Mihai's model card names a CC0 dataset and a CC0 base voice. That is what the documents say, not a legal
  clearance. The other voices are only downloaded, not included.
- **Microsoft Visual C++ runtime:** Microsoft-signed redistributable files, but taken from a package on PyPI. Take them from
  Microsoft's own installer and check its terms.
- **onnxruntime:** check whether its Windows build reports anything through Windows, because we promise no telemetry.
- **Codecs:** some formats that LibVLC plays are patented in some countries.
- **Digital signature:** without one, Windows warns before the first start.
- **Icon:** the program has the default one.

No prohibition on giving the preview to one person was found, but the review above has not been done.
