"""Fix native PDO history search bindings without replacing deployment-specific helpers."""
from pathlib import Path
import sys

site = Path(sys.argv[1]) / 'live'
path = site / 'helpers.php'
raw = path.read_bytes()
newline = '\r\n' if b'\r\n' in raw else '\n'
text = raw.decode('utf-8-sig').replace('\r\n', '\n')
start = text.index('function fetch_audit_logs(')
end = text.find('\nfunction ', start + 10)
if end < 0: end = len(text)
section = text[start:end]
old = """        $where[] = '(action LIKE :q OR target LIKE :q OR details LIKE :q)';
        $params['q'] = '%' . $q . '%';"""
new = """        $where[] = '(action LIKE :q_action OR target LIKE :q_target OR details LIKE :q_details)';
        $params['q_action'] = '%' . $q . '%';
        $params['q_target'] = '%' . $q . '%';
        $params['q_details'] = '%' . $q . '%';"""
if new not in section:
    if section.count(old) != 1: raise RuntimeError('History search patch marker missing or ambiguous')
    section = section.replace(old, new, 1)
    updated = (text[:start] + section + text[end:]).replace('\n', newline).encode('utf-8')
    if raw.startswith(b'\xef\xbb\xbf'): updated = b'\xef\xbb\xbf' + updated
    path.write_bytes(updated)
