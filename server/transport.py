"""Preserve MPEG-TS continuity counters across independently encoded HLS files."""
from pathlib import Path


def continue_transport(path: Path, previous):
    counters = {}
    if previous and previous.is_file():
        data = previous.read_bytes()
        for position in range(0, len(data) - 187, 188):
            if data[position] != 0x47:
                raise ValueError("Invalid previous MPEG-TS alignment")
            pid = ((data[position + 1] & 31) << 8) | data[position + 2]
            counters[pid] = data[position + 3] & 15
    data = bytearray(path.read_bytes())
    if len(data) % 188:
        raise ValueError("Incomplete MPEG-TS output")
    for position in range(0, len(data), 188):
        if data[position] != 0x47:
            raise ValueError("Invalid MPEG-TS alignment")
        pid = ((data[position + 1] & 31) << 8) | data[position + 2]
        payload = bool(data[position + 3] & 16)
        counter = (counters[pid] + int(payload)) & 15 if pid in counters else data[position + 3] & 15
        data[position + 3] = (data[position + 3] & 240) | counter
        counters[pid] = counter
    path.write_bytes(data)
