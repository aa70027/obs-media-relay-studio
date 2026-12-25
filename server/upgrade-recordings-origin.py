"""Install isolated archive hooks into an existing origin, preserving unrelated changes."""
from pathlib import Path
import sys

path=Path(sys.argv[1]); text=path.read_text(encoding='utf-8')
def insert(marker, addition, before=False):
    global text
    if addition.strip() in text: return
    if text.count(marker)!=1: raise RuntimeError('Origin hook marker missing or ambiguous: '+marker)
    text=text.replace(marker, addition+marker if before else marker+addition,1)

if 'from recordings import' not in text:
    marker='from client_control import'
    index=text.index(marker)
    text=text[:index]+'from recordings import Recordings, handle as handle_recordings\n'+text[index:]
insert('        self.clients = ClientControl(self)', '\n        self.recordings = Recordings(self)')
if 'self.recordings.receive' not in text:
    marker='        self.traffic.segment(track, len(content), duration)\n        return {"accepted": True}'
    if text.count(marker)!=1: raise RuntimeError('Receipt marker missing')
    text=text.replace(marker, '''        self.traffic.segment(track, len(content), duration)
        try: self.recordings.receive(track, stamp, duration, self.spool / filename)
        except Exception as error:
            self.recordings.last_error = str(error)[-500:]
            self.issue('recording-receipt', 'Automatic recording storage failed; live upload remains accepted', error=error)
        return {"accepted": True}''',1)
if 'self.recordings.published' not in text:
    marker='        self.write_playlists()\n\n    def maintain(self):'
    if text.count(marker)!=1: raise RuntimeError('Publishing marker missing')
    text=text.replace(marker, '''        self.write_playlists()
        try: self.recordings.published(stamp, duration, self.media / f"1080-{stamp}.ts")
        except Exception as error:
            self.recordings.last_error = str(error)[-500:]
            self.issue('recording-media', 'Recording media could not be retained', error=error)

    def maintain(self):''',1)
insert("        if handle_clients(self, 'POST'): return", '        if handle_recordings(self): return\n',before=True)
insert('        threading.Thread(target=origin.traffic.maintain, daemon=True).start()', '\n        threading.Thread(target=origin.recordings.maintain, daemon=True).start()')
compile(text,str(path),'exec')
path.write_bytes(text.encode('utf-8'))
