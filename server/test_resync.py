"""Decode time markers after internal timestamp gaps, a frozen slot and late recovery."""
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import time
import wave
from unittest.mock import patch

from studio import Origin
from timeline import prepare


def test(ffmpeg):
    with tempfile.TemporaryDirectory() as work:
        root = Path(work)
        app = Origin(root, 'resync-test', ffmpeg, root / 'releases')
        app.set('buffer', 10)
        start = int(time.time()) // 5 * 5 - 45
        fraction = .137

        # Isolate resampling from AAC/video frame quantization: a sub-100 ms
        # timestamp gap must not compress the subsequent PCM sample timeline.
        onsets = []
        for has_gap in (False, True):
            path = app.spool / ('small-gap.nut' if has_gap else 'reference.nut')
            app.run_ffmpeg(['-f', 'lavfi', '-i', r'aevalsrc=if(between(t\,1\,1.1)\,0.5*sin(2*PI*880*t)\,0):s=48000:d=2',
                            *(['-af', r'aselect=not(between(t\,.3\,.34))'] if has_gap else []),
                            '-c:a', 'pcm_s16le', '-f', 'nut', str(path)])
            pcm_path = prepare(app, root, 2, {'audio': [{'filename': path.name, 'offset': 0, 'at': 0, 'duration': 2}]})['audio']
            with wave.open(pcm_path, 'rb') as wav:
                pcm = wav.readframes(wav.getnframes())
                samples = struct.unpack('<' + 'h' * (len(pcm) // 2), pcm)
                onsets.append(next(i for i, value in enumerate(samples) if abs(value) > 500) / (wav.getframerate() * wav.getnchannels()))
        assert abs(onsets[0] - onsets[1]) <= 1 / 48000, onsets
        print('PASS: sub-100 ms packet gap retains the later PCM marker within one 48 kHz sample')

        def fixture(name, track, length, marker, gap=False):
            path = root / (name + '.ts')
            if track == 'audio':
                expression = rf'aevalsrc=if(between(t\,{marker}\,{marker + .24})\,0.5*sin(2*PI*880*t)\,0):s=48000:d={length}'
                options = ['-af', r'aselect=not(between(t\,3\,6))'] if gap else []
                codec = ['-c:a', 'aac', '-ac', '2', '-b:a', '128k']
            else:
                expression = f'color=black:s=320x180:r=25:d={length}'
                filters = rf'drawbox=color=white:t=fill:enable=between(t\,{marker}\,{marker + .24})'
                if gap:
                    filters += r',select=not(between(t\,3\,6))'
                options = ['-vf', filters, '-fps_mode', 'vfr']
                codec = ['-c:v', 'libx264', '-threads', '2', '-g', '25', '-bf', '0', '-pix_fmt', 'yuv420p']
            app.run_ffmpeg(['-f', 'lavfi', '-i', expression, *options, *codec, '-f', 'mpegts', str(path)])
            return path.read_bytes()

        # MPEG-TS demuxing ordinarily removes discontinuities over ten seconds.
        # Verify the original timestamp axis reaches the resampler unchanged.
        long_onsets = []
        for has_gap in (False, True):
            path = app.spool / ('long-gap.ts' if has_gap else 'long-reference.ts')
            app.run_ffmpeg(['-f', 'lavfi', '-i', r'aevalsrc=if(between(t\,18\,18.1)\,0.5*sin(2*PI*880*t)\,0):s=48000:d=20',
                            *(['-af', r'aselect=not(between(t\,3\,16))'] if has_gap else []),
                            '-c:a', 'aac', '-ac', '2', '-f', 'mpegts', str(path)])
            pcm_path = prepare(app, root, 20, {'audio': [{'filename': path.name, 'offset': 0, 'at': 0, 'duration': 20}]})['audio']
            with wave.open(pcm_path, 'rb') as wav:
                pcm = wav.readframes(wav.getnframes())
                samples = struct.unpack('<' + 'h' * (len(pcm) // 2), pcm)
                long_onsets.append(next(i for i, value in enumerate(samples) if abs(value) > 500) / (wav.getframerate() * wav.getnchannels()))
        assert abs(long_onsets[0] - long_onsets[1]) < .003, long_onsets
        assert long_onsets[1] > 17.99, long_onsets
        print('PASS: 13-second MPEG-TS discontinuity retains the original later sound timestamp')

        first_audio = fixture('gap-audio', 'audio', 10, 7, True)
        first_video = fixture('gap-video', 'video', 10, 7, True)
        recovered_audio = fixture('recovered-audio', 'audio', 5, 2)
        # This video starts in an already published interval. Only its current tail
        # may be used, never the beginning or the first frame after a timestamp gap.
        recovered_video = fixture('recovered-video', 'video', 12, 9)
        with patch('studio.time.time', return_value=start + 40):
            # Deliberately receive video before audio. Arrival order is not timing.
            app.store('video', start + fraction, 10, first_video, 2, 5)
            app.store('audio', start + fraction, 10, first_audio, 2, 5)
            with app.connection() as db:
                db.execute("INSERT INTO published VALUES (-1,?,5,'frozen',1,1)", (start - 5,))
            for i in range(3):
                slot = app.next_slot()
                assert slot[1] == start + 5 * i, slot
                app.render(slot)
            app.store('audio', start + 15 + fraction, 5, recovered_audio, 2, 5)
            app.store('video', start + 8 + fraction, 12, recovered_video, 2, 5)
            # Restart must retain exact fractional timestamps and source offsets.
            restarted = Origin(root, 'resync-test', ffmpeg, root / 'releases')
            slot = restarted.next_slot()
            assert slot[1] == start + 15
            assert abs(slot[3]['video'][0]['offset'] - (7 - fraction)) < 1e-6
            restarted.render(slot)

        def markers(stamp):
            path = app.media / f'360-{stamp}.ts'
            pcm = subprocess.check_output([ffmpeg, '-v', 'error', '-i', str(path), '-vn', '-ac', '1',
                                           '-ar', '48000', '-f', 's16le', '-'])
            samples = struct.unpack('<' + 'h' * (len(pcm) // 2), pcm)
            hits = [i / 48000 for i in range(0, len(samples), 240)
                    if sum(x * x for x in samples[i:i+240]) / max(1, len(samples[i:i+240])) > 100000]
            video = subprocess.check_output([ffmpeg, '-v', 'error', '-i', str(path), '-an', '-vf',
                                             'scale=1:1', '-pix_fmt', 'gray', '-f', 'rawvideo', '-'])
            frames = [i / 25 for i, pixel in enumerate(video) if pixel > 150]
            assert hits and frames, (stamp, hits, frames)
            # FFmpeg normalizes both streams relative to the same TS start. AAC
            # and 25 fps quantize marker edges; require recovery within one frame
            # plus one AAC frame, with no accumulated multi-second displacement.
            return min(hits), min(frames)

        measured = []
        for offset in (5, 15):
            audio, video = markers(start + offset)
            expected = 2 + fraction
            assert abs(audio - expected) < .065, (offset, audio, expected)
            assert abs(video - expected) < .065, (offset, video, expected)
            assert abs(audio - video) < .065, (offset, audio, video)
            measured.append({'slot': offset, 'audio': audio, 'video': video, 'difference_ms': round(abs(audio-video)*1000, 3)})
        print('PASS: internal 3-second timestamp gaps, fractional starts, frozen/silent interval, reversed arrival, partially late video and origin restart preserve A/V time markers: ' + json.dumps(measured))


if __name__ == '__main__':
    test(sys.argv[1])
