"""Add selectable Windows/legacy inputs to the existing recorder without replacing its archive logic."""
from pathlib import Path
import sys


def patch(code):
    if '# ZRMM_RECORDING_SOURCE_1312' in code:
        return code
    code = code.replace('rtmp_url=rtmp://127.0.0.1/live/final', 'rtmp_url=rtmp://127.0.0.1/live/final\ncurrent_recording_source=legacy', 1)
    marker = 'while true; do\n  stop_finished_or_disabled_modes'
    if marker not in code:
        raise ValueError('Recorder main loop was not recognized')
    helper = '''# ZRMM_RECORDING_SOURCE_1312
select_recording_source() {
  local requested
  requested=$(cat /var/lib/zrmm-studio/recording-source 2>/dev/null || printf legacy)
  [ "$requested" = studio ] || requested=legacy
  if [ "$requested" != "$current_recording_source" ]; then
    stop_pid_file "$av_pid_file" av || true
    stop_pid_file "$audio_pid_file" audio || true
    current_recording_source=$requested
    echo "[$(date '+%Y-%m-%d %H:%M:%S')] recording source $requested" >> "$log"
  fi
  if [ "$requested" = studio ]; then
    rtmp_url=http://127.0.0.1:18742/media/master.m3u8
    hls_manifest=/var/lib/zrmm-studio/media/master.m3u8
  else
    rtmp_url=rtmp://127.0.0.1/live/final
    hls_manifest=/var/www/zrmm-live-hls/final.m3u8
  fi
}

'''
    return code.replace(marker, helper + 'while true; do\n  select_recording_source\n  stop_finished_or_disabled_modes', 1)


if __name__ == '__main__':
    path = Path(sys.argv[1])
    path.write_text(patch(path.read_text(encoding='utf-8')), encoding='utf-8')
