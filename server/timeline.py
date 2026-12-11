"""Assemble real capture intervals into regular playback slots without changing playback speed."""
import os
def prepare(origin, folder, duration, sources):
    result = {}
    for track in ("audio", "video"):
        parts = sources.get(track, [])
        if not parts:
            continue
        if isinstance(parts, str):  # Old senders still use fixed-slot metadata.
            result[track] = parts
            continue
        # Disable FFmpeg's automatic MPEG-TS discontinuity correction (>10 s).
        # Such a correction would erase a real outage before our filters see it.
        inputs, filters, labels = ["-copyts"], [], []
        rate = 48000 if track == "audio" else 25
        total = round(duration * rate)
        cursor = 0
        if track == "video":
            width, height = "__WIDTH__", "__HEIGHT__"
            scale = f"scale={width}:{height}:force_original_aspect_ratio=decrease,pad={width}:{height}:(ow-iw)/2:(oh-ih)/2,setsar=1"

        def append(expression):
            label = f"p{len(labels)}"
            filters.append(expression + f"[{label}]")
            labels.append(f"[{label}]")

        for i, part in enumerate(parts):
            begin = max(cursor, round(part["at"] * rate))
            end = min(total, round((part["at"] + part["duration"]) * rate))
            if end <= begin:
                continue
            if begin > cursor:
                length = begin - cursor
                if track == "audio":
                    append(f"anullsrc=r=48000:cl=stereo,atrim=end_sample={length},asetpts=PTS-STARTPTS")
                else:
                    last = origin.root / "last.jpg"
                    if last.exists():
                        gap_index = sum(1 for value in inputs if value == "-i")
                        inputs.extend(["-loop", "1", "-framerate", "25", "-i", str(last)])
                        append(f"[{gap_index}:v]trim=duration={length / rate:.9f},setpts=PTS-STARTPTS,{scale}")
                    else:
                        append(f"color=c=0x121923:s={width}x{height}:r=25,trim=duration={length / rate:.9f},setpts=PTS-STARTPTS")
            index = sum(1 for value in inputs if value == "-i")
            decode_threads = str(max(2, min(8, (os.cpu_count() or 2) // 8))) if track == "video" else "2"
            inputs.extend(["-threads", decode_threads, "-i", str(origin.spool / part["filename"])])
            offset = part["offset"] + (begin / rate - part["at"])
            length = end - begin
            if track == "audio":
                # Materialize timestamp gaps BEFORE trimming or concatenating. PCM output has
                # no packet timestamps: without async, a 3 s input outage compresses time
                # and advances every subsequent sound by 3 s relative to the video.
                append(f"[{index}:a]asetpts=PTS-STARTPTS,aresample=48000:async=1:min_hard_comp=0.001:first_pts=0,"
                       f"atrim=start={offset:.9f}:duration={length / rate:.9f},"
                       f"asetpts=PTS-STARTPTS,apad,atrim=end_sample={length},aformat=channel_layouts=stereo")
            else:
                # Extend only until the next available frame interval, retaining the last actual frame.
                following = round(parts[i + 1]["at"] * rate) if i + 1 < len(parts) else total
                padded_end = max(end, min(total, following))
                # Fill internal frame gaps on the ORIGINAL time axis before seeking.
                # Trimming first would shift the first post-gap frame to slot start.
                append(f"[{index}:v]setpts=PTS-STARTPTS,fps=25:start_time=0,"
                       f"trim=start={offset:.9f}:duration={length / rate:.9f},setpts=PTS-STARTPTS,"
                       f"{scale},tpad=stop_mode=clone:stop_duration={duration},trim=end_frame={padded_end - begin}")
                end = padded_end
            cursor = end
        if track == "audio" and cursor < total:
            append(f"anullsrc=r=48000:cl=stereo,atrim=end_sample={total - cursor},asetpts=PTS-STARTPTS")
        filters.append("".join(labels) + f"concat=n={len(labels)}:v={int(track == 'video')}:a={int(track == 'audio')}[out]")
        if track == "video":
            # Encode each rendition directly from the original H.264 inputs; no slow intermediate codec.
            result[track] = {"inputs": inputs, "filter": ";".join(filters)}
        else:
            output = folder / "timeline.wav"
            origin.run_ffmpeg([*inputs, "-filter_complex_threads", "1", "-filter_complex", ";".join(filters), "-map", "[out]", "-c:a", "pcm_s16le", str(output)])
            result[track] = str(output)
    return result
