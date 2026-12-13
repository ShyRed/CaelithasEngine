# Ogg Vorbis test fixtures

Test inputs for `OggVorbisFile`, written by an outside encoder so the parser is checked against more than our own
reading of the specs. They are not shipped. Also the seed corpus of the nightly `Fuzz` job's `ogg` target.

Provenance: own work, CC0. Written on 2026-12-13 by ffmpeg 9.0.1 with libvorbis at `-q:a 2`, from its `sine` source
at 440 Hz, with `-map_metadata -1 -fflags +bitexact -flags:a +bitexact`. Each file is three Ogg pages: the
identification header alone, the comment and setup headers with the first audio, then the rest with end of stream.

| File | Channels | Rate | Frames | SHA-256 |
| --- | --- | --- | ---: | --- |
| `mono-22050.ogg` | 1 | 22050 Hz | 5513 | `f168cd8add0172ecea190f50d9ab6cdbfff9721fcaf28dad5aaf2f4ec5eeaff0` |
| `stereo-44100.ogg` | 2 (right at half volume) | 44100 Hz | 22050 | `83acc7778406fab61942ad87adde010e1cc144e4b0b8c250dd7dfd1f10d23c56` |
