# SPDX-License-Identifier: GPL-3.0-or-later
#
# Standalone speech worker around piper-tts (GPL-3.0-or-later). Vocal Player (MIT) runs it as a
# separate process and only exchanges text and audio with it over pipes.
#
# Request:  one ASCII JSON line  {"text": "...", "length_scale": 1.0}
# Response: one JSON line        {"rate": 22050, "bytes": N}  followed by N bytes of 16-bit mono PCM
#           or                   {"error": "..."}
# The worker exits when stdin closes, so it cannot outlive the player.

import json
import sys

from piper_tts import PiperVoice, SynthesisConfig


def main() -> None:
	out = sys.stdout.buffer
	sys.stdout = sys.stderr  # nothing else may write to the protocol stream
	voice = PiperVoice.load(sys.argv[1])
	for line in sys.stdin.buffer:
		pcm = b""
		try:
			request = json.loads(line)
			config = SynthesisConfig(length_scale=request["length_scale"] * voice.config.length_scale)
			pcm = b"".join(chunk.audio_int16_bytes for chunk in voice.synthesize(request["text"], config))
			header = {"rate": voice.config.sample_rate, "bytes": len(pcm)}
		except Exception as error:
			header = {"error": f"{type(error).__name__}: {error}"}
		out.write(json.dumps(header).encode("ascii") + b"\n" + pcm)
		out.flush()


main()
