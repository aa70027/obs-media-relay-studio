"""Prepare the existing authenticated site for Windows client control. Run against a staging copy first."""
from pathlib import Path
import json
import re
import subprocess
import sys
import shutil

PHP_SPANS = r'''
$tokens=token_get_all(file_get_contents('php://stdin'));$items=[];$offset=0;
foreach($tokens as $t){$text=is_array($t)?$t[1]:$t;$items[]=['text'=>$text,'kind'=>is_array($t)?$t[0]:null,'offset'=>$offset];$offset+=strlen($text);}
$out=[];$count=count($items);
function close_brace($items,$start){$depth=0;for($j=$start;$j<count($items);$j++){$t=$items[$j];if($t['kind']===T_CURLY_OPEN||$t['kind']===T_DOLLAR_OPEN_CURLY_BRACES||$t['kind']===null&&$t['text']==='{')$depth++;if($t['kind']===null&&$t['text']==='}'&&--$depth===0)return $j;}throw new Exception('Unclosed block');}
for($i=0;$i<$count;$i++){
 $t=$items[$i];$name='';$wanted=false;$j=$i+1;
 if($t['kind']===T_FUNCTION){for(;$j<$count;$j++){if($items[$j]['text']==='(')break;if($items[$j]['kind']===T_STRING)$name=$items[$j]['text'];}$wanted=preg_match('/^(network_|ensure_network_|sync_general_stream_mode_|can_access_ai_widget$)/',$name);}
 elseif($t['kind']===T_IF){$condition='';$level=0;for(;$j<$count;$j++){$x=$items[$j];$condition.=$x['text'];if($x['kind']===null&&$x['text']==='(')$level++;if($x['kind']===null&&$x['text']===')'&&--$level===0){$j++;break;}}$wanted=strpos($condition,'start_network_')!==false||strpos($condition,'set_operation_mode')!==false||strpos($condition,'set_general_stream_mode')!==false||strpos($condition,'$activeTab')!==false&&preg_match('/[\x27\x22]network[\x27\x22]/',$condition);}
 if(!$wanted)continue;
 if($t['kind']===T_FUNCTION){for(;$j<$count;$j++)if($items[$j]['kind']===null&&$items[$j]['text']==='{')break;}
 for(;$j<$count;$j++){if(trim($items[$j]['text'])==='')continue;if($items[$j]['text']==='{'){$end=close_brace($items,$j);$out[]=[$t['offset'],$items[$end]['offset']+1,$name];}break;}
}
echo json_encode($out);
'''


def remove_php_blocks(code):
    raw = code.encode('utf-8')
    process = subprocess.run(['php', '-r', PHP_SPANS], input=raw, capture_output=True, check=True)
    ranges = sorted(json.loads(process.stdout))
    merged = []
    for start, end, _ in ranges:
        if merged and start < merged[-1][1]:
            merged[-1][1] = max(merged[-1][1], end)
        else:
            merged.append([start, end])
    for start, end in reversed(merged):
        raw = raw[:start] + raw[end:]
    return raw.decode('utf-8')


def between(code, start, end):
    begin = code.find(start)
    if begin < 0:
        raise ValueError('Missing start anchor: ' + start)
    finish = code.find(end, begin)
    if finish < 0:
        raise ValueError('Missing end anchor: ' + end)
    return code[:begin] + code[finish:]


def strip_ai(code):
    code = re.sub(r'^\$showAiWidget\s*=.*?;\s*\n', '', code, flags=re.M)
    code = re.sub(r'<a\b[^>]*\bgpt-nav-link\b[^>]*>.*?</a>', '', code, flags=re.S)
    code = re.sub(r'<\?php if \(\$showAiWidget.*?\?>.*?<\?php endif; \?>', '', code, flags=re.S)
    return code


def live_page(code):
    code = code.replace('$todayLogins =', "$legacyPlayer = ($_GET['legacy'] ?? '') === '1';\n$todayLogins =", 1)
    code = code.replace('<html lang="fa" dir="rtl">', '<html lang="fa" dir="rtl" data-studio-base="/live/studio/">', 1)
    code = code.replace('<a class="btn ghost" data-icon-ui-lock="1" href="/live/studio/">پخش تصویری</a>',
                        '<a class="btn ghost" data-icon-ui-lock="1" href="<?php echo $legacyPlayer ? \'live.php\' : \'live.php?legacy=1\'; ?>"><?php echo $legacyPlayer ? \'سامانه پخش جدید\' : \'سامانه پخش قدیم\'; ?></a>')
    main = code.index('<main class="live-container">')
    end = code.index('</main>', main) + len('</main>')
    current = code[main:end]
    modern = '''<main class="live-container">
    <div class="player-card" style="padding:18px">
        <h1>پخش زنده</h1>
        <video id="video" controls playsinline preload="metadata" style="width:100%;max-height:70vh;background:#000"></video>
        <p id="message" role="status">در حال بررسی پخش زنده…</p>
        <div class="quality-controls"><label>کیفیت <select id="quality"><option value="-1">خودکار</option></select></label><span id="current"></span><button id="live" class="btn ghost" type="button">بازگشت به پخش زنده</button></div>
        <h2>تماشا در VLC</h2><p>پیوند زیر را در بخش پخش شبکهٔ VLC وارد کنید.</p>
        <div style="display:flex;gap:12px;flex-wrap:wrap"><input id="vlc" dir="ltr" readonly aria-label="پیوند VLC" style="flex:1;min-width:220px"><button id="copy" class="btn primary" type="button">کپی پیوند</button></div>
        <p id="linkExpiry"></p>
    </div>
</main>'''
    code = code[:main] + '<?php if ($legacyPlayer): ?>\n' + current + '\n<?php else: ?>\n' + modern + '\n<?php endif; ?>' + code[end:]
    start = code.index('<script src="assets/vendor/video.min.js">')
    end = code.index('</script>', code.index('    initPlayer();', start)) + len('</script>')
    code = code[:start] + '<?php if ($legacyPlayer): ?>\n' + code[start:end] + '''
<?php else: ?>
<script src="assets/vendor/hls.min.js"></script>
<script src="/live/studio/player.js?v=1312" defer></script>
<?php endif; ?>''' + code[end:]
    return code


def control_page(code):
    code = re.sub(r'^\s*ensure_network_[A-Za-z0-9_]+\([^\n]*\);[ \t]*\n', '', code, flags=re.M)
    if '// ZRMM_SITE_1312' in code:
        return code
    code = remove_php_blocks(code)
    code = between(code, '$settingsColumnStmt =', '$chartIntervalColumnStmt =')
    code = between(code, '$generalStreamModeColumnStmt =', '$obsIpColumnStmt =')
    code = code.replace(' AFTER operation_mode', '').replace(' AFTER general_stream_mode', '')
    code = re.sub(r'^\$(?:operationMode|generalStreamMode)\s*=.*?;\s*\n', '', code, flags=re.M)
    code = between(code, '$networkSubtab =', '$devSubtab =')
    code = between(code, "    <?php elseif ($activeTab === 'network'): ?>", "    <?php elseif ($activeTab === 'history'): ?>")
    code = between(code, "    <?php elseif ($activeTab === 'server'): ?>", "    <?php elseif ($activeTab === 'settings'): ?>")
    code = re.sub(r"<\?php if \(\$activeTab === 'network'\): \?>.*?<\?php endif; \?>", '', code, flags=re.S)
    start = code.index('                    <div class="general-stream-mode-wrap">')
    end = code.index('</div>', start) + len('</div>')
    code = code[:start] + code[end:]
    code = re.sub(r'^\s*\.(?:ai-status-|general-stream-mode)[^\n]*\n', '\n', code, flags=re.M)
    code = code.replace("$activeTab = $_GET['tab'] ?? $_POST['tab'] ?? '';", '''// ZRMM_SITE_1312
$activeTab = $_GET['tab'] ?? $_POST['tab'] ?? 'general';
if (in_array($activeTab, ['network', 'server', 'ai', 'gpt'], true)) { http_response_code(410); exit('این بخش حذف شده است.'); }''')
    settings_start = code.index("    <?php elseif ($activeTab === 'settings'): ?>")
    settings_end = code.index('</main>', settings_start)
    closing = code.rfind('    <?php else: ?>', settings_start, settings_end)
    code = code[:closing] + '    <?php endif; ?>\n' + code[closing:]
    marker = "    <?php elseif ($activeTab === 'settings'): ?>"
    code = code.replace(marker, marker + '''
        <nav class="form-actions" style="margin-bottom:16px"><a class="btn ghost" href="?tab=settings">تنظیمات سامانه</a><a class="btn ghost" href="?tab=settings&amp;settings_tab=windows">تنظیمات کلاینت‌های ویندوزی</a></nav>
        <?php if (($_GET['settings_tab'] ?? '') === 'windows'): ?>
            <?php require __DIR__ . '/studio-client-settings-panel.php'; ?>
        <?php else: ?>
            <?php require __DIR__ . '/studio-media-settings.php'; ?>''', 1)
    code = code.replace("site-monitor.js?v=20261218-labels", "site-monitor.js?v=1312")
    code = code.replace('        setInterval(() => {\n            const ts = Date.now();', '        setInterval(() => {\n            if (document.hidden) return;\n            const ts = Date.now();')
    return code


def patch(root):
    root = Path(root)
    changed = []
    for path in root.rglob('*'):
        if not path.is_file() or path.suffix not in ('.php', '.html') or '.bak' in path.name or 'assets/vendor' in str(path):
            continue
        original = path.read_text(encoding='utf-8-sig')
        code = strip_ai(original)
        if path == root / 'live/control.php':
            code = control_page(code)
        elif path == root / 'live/control-header.php':
            code = re.sub(r'^.*href="control\.php\?tab=(?:network|server)".*\n', '', code, flags=re.M)
            code = re.sub(r'<\?php if \(empty\(\$studioErrorsPage\).*?\?>\s*<button[^>]*id="aiStatusTrigger".*?<\?php endif; \?>', '', code, flags=re.S)
            code = re.sub(r'<\?php if \(empty\(\$studioErrorsPage\)\): \?>\s*<form[^>]*class="control-mode-form".*?<\?php endif; \?>', '', code, flags=re.S)
        elif path == root / 'live/live.php' and 'data-studio-base' not in code:
            code = live_page(code)
        elif path == root / 'live/auth.php':
            code = remove_php_blocks(code)
        elif path == root / 'live/config.php':
            code = re.sub(r'^.*(?:define\(|const\s+).*OPENAI_[^\n]*\n', '', code, flags=re.M)
        if code != original:
            path.write_text(code, encoding='utf-8')
            changed.append(str(path.relative_to(root)))
    return changed


def retire_features(root, backup):
    root, backup = Path(root).resolve(), Path(backup).resolve()
    if root == backup or root in backup.parents:
        raise ValueError('Retired files must be archived outside the web root')
    retired = []
    paths = ['live/gpt.php', 'live/gpt_api.php', 'live/ai_system_status.php', 'live/esxi-monitor-api.php',
             'live/control-restored-test.php', 'check_ai_widget.php', 'check_ai_widget_page.php',
             'inspect_ai_widget_actions.php', 'test_ai_widget_chat.php']
    paths.extend(str(path.relative_to(root)) for path in root.rglob('*.bak*') if path.is_file() and
                 any(marker in path.name for marker in ('gpt', 'ai-widget', 'esxi-monitor-api')))
    for relative in paths:
        source = root / relative
        if not source.is_file():
            continue
        destination = backup / relative
        destination.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
        shutil.copy2(source, destination)
        source.unlink()
        retired.append(relative)
    return retired


if __name__ == '__main__':
    result = {'changed': patch(sys.argv[1])}
    if len(sys.argv) > 3 and sys.argv[2] == '--retire-to':
        result['retired'] = retire_features(sys.argv[1], sys.argv[3])
    print(json.dumps(result))
