"""Patch fresh deployment files; do not publish site-specific configuration or credentials."""
from pathlib import Path
import sys

root=Path(sys.argv[1])/'live'
def update(name, transform):
    path=root/name;raw=path.read_bytes();newline='\r\n' if b'\r\n' in raw else '\n'
    text=raw.decode('utf-8-sig').replace('\r\n','\n');new=transform(text)
    if new!=text:path.write_bytes((b'\xef\xbb\xbf' if raw.startswith(b'\xef\xbb\xbf') else b'')+new.replace('\n',newline).encode('utf-8'))
def once(text,old,new):
    if text.count(old)!=1:raise RuntimeError('Patch marker missing or ambiguous: '+old[:70])
    return text.replace(old,new,1)
def radar(text):
    if "'quality_studio'" in text:return text
    text=once(text,"'quality' => 'کیفیت',","'quality_studio' => 'کیفیت — نرم‌افزار ویندوزی', 'quality_live' => 'کیفیت — دستگاه قدیمی',")
    return once(text,"$cards[$key] = !isset($rows[$key]) || (bool)$rows[$key];","$cards[$key] = isset($rows[$key]) ? (bool)$rows[$key] : ((strpos($key, 'quality_') === 0 && isset($rows['quality'])) ? (bool)$rows['quality'] : true);")
def helpers(text):
    if 'zrmm_history_event_where' in text:return text
    start=text.index('function fetch_audit_logs(');end=text.find('\nfunction ',start+10);end=len(text) if end<0 else end
    section=text[start:end]
    old="""    if ($scope !== '') {
        $where[] = 'scope = :scope';
        $params['scope'] = $scope;
    }"""
    new="""    if ($scope !== '') {
        if ($scope[0] === '@') {
            require_once __DIR__ . '/history-filters.php';
            $where[] = zrmm_history_event_where($scope, $params);
        } else {
            $where[] = 'scope = :scope';
            $params['scope'] = $scope;
        }
    }"""
    return text[:start]+once(section,old,new)+text[end:]
def admin(text):
    if "'غیرفعال کردن کاربر'" in text:return text
    return once(text,"add_audit_log($pdo, $user, 'پنل مدیریت', 'تغییر وضعیت کاربر',","add_audit_log($pdo, $user, 'پنل مدیریت', (int)$targetUser['is_active'] === 1 ? 'غیرفعال کردن کاربر' : 'فعال کردن کاربر',")
def control(text):
    if 'zrmm_history_scope_options' not in text:
        text=once(text,"$historyScopeOptions = ['', 'کنترل پنل', 'پنل مدیریت', 'رصد'];","require_once __DIR__ . '/history-filters.php';\n        $historyScopeOptions = zrmm_history_scope_options($pdo);")
        text=once(text,'foreach ($historyScopeOptions as $scopeOption):','foreach ($historyScopeOptions as $scopeOption => $scopeLabel):')
        text=once(text,"h($scopeOption === '' ? 'همه' : $scopeOption)","h($scopeLabel)")
    if '/live/assets/js/status-cards.js' not in text:
        marker='<script src="/live/studio/site-monitor.js?v=1312" defer></script>'
        text=once(text,marker,'<script src="/live/assets/js/status-cards.js?v=1" defer></script>\n<script src="/live/studio/site-monitor.js?v=archive-ui-2" defer></script>')
    if 'radar-quality-options' not in text:
        marker='<?php foreach (radar_status_card_labels() as $cardKey => $cardLabel): ?>'
        text=once(text,marker,marker+'\n                                <?php if ($cardKey === \'quality_studio\'): ?><fieldset class="radar-quality-options" style="display:flex;gap:12px;flex-wrap:wrap;border:1px solid var(--border);border-radius:10px;padding:8px 12px"><legend style="font-size:12px">کیفیت دریافتی</legend><?php endif; ?>')
        marker='''                                    <?php echo h($cardLabel); ?>
                                </label>
                            <?php endforeach; ?>'''
        text=once(text,marker,'''                                    <?php echo h($cardLabel); ?>
                                </label>
                                <?php if ($cardKey === 'quality_live'): ?></fieldset><?php endif; ?>
                            <?php endforeach; ?>''')
    return text.replace('/live/assets/js/status-cards.js?v=1','/live/assets/js/status-cards.js?v=2')
for name,transform in [('radar_lib.php',radar),('helpers.php',helpers),('admin.php',admin),('control.php',control)]:update(name,transform)
if (root/'live.php').exists():
    def live(text):
        if 'assets/js/pwa.js' not in text:text=once(text,'</body>','<script src="/live/assets/js/pwa.js?v=20261112-3" defer></script>\n</body>')
        return text
    update('live.php',live)
