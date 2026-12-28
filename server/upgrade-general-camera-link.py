"""Keep the General input thumbnail, but open the two-camera gallery on click."""
from pathlib import Path
import sys

p=Path(sys.argv[1])/'live/control.php'
raw=p.read_bytes();s=raw.decode('utf-8-sig').replace('\r\n','\n')
initial='<a id="deviceSnapshotLink" href="{}?ts='
refresh='snapshotLink.href = `{}?ts=${{ts}}`;'
for marker in (initial,refresh):
    old=marker.format('input-preview.php');new=marker.format('snapshot.php')
    if s.count(old)+s.count(new)!=1:raise RuntimeError('General camera link marker missing or ambiguous')
    s=s.replace(old,new,1)
# This change must preserve the main Windows input preview displayed on General.
if s.count('<img id="deviceSnapshot" src="input-preview.php?ts=')!=1:
    raise RuntimeError('General Windows input preview marker missing')
if 'snapshot.src = `input-preview.php?ts=${ts}`;' not in s:
    raise RuntimeError('General Windows input preview refresh marker missing')
newline='\r\n' if b'\r\n' in raw else '\n'
updated=(b'\xef\xbb\xbf' if raw.startswith(b'\xef\xbb\xbf') else b'')+s.replace('\n',newline).encode('utf-8')
if updated!=raw:p.write_bytes(updated)
