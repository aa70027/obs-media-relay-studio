"""Fail a build when a Persian application string is not translated in both target languages."""
import json
from pathlib import Path
import re

root = Path(__file__).resolve().parent
catalog = json.loads((root / 'Translations.json').read_text(encoding='utf-8'))
for path in root.glob('*.cs'):
    if path.name.startswith('Test') or path.name == 'I18n.cs':
        continue
    code = path.read_text(encoding='utf-8-sig')
    for match in re.finditer(r'"(?:[^"\\]|\\.)*"', code):
        literal = match.group()
        if not re.search('[\u0600-\u06ff]', literal):
            continue
        key = json.loads(literal)
        assert code[max(0, match.start() - 7):match.start()] == 'I18n.T(', (path.name, key)
        assert key in catalog and len(catalog[key]) == 2 and all(catalog[key]), (path.name, key)
assert len(catalog) >= 270
print(f'PASS: all application and installer strings have English and Arabic translations ({len(catalog)} entries)')
