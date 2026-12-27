<?php
declare(strict_types=1);
// Read-only integration check against the configured database, with real native PDO prepares.
$site = $argv[1] ?? '/var/www/zrmm/public_html';
require $site . '/live/config.php';
require $site . '/live/db.php';
require $argv[2];
$pdo = get_pdo();
$pdo->setAttribute(PDO::ATTR_EMULATE_PREPARES, false);
$sample = $pdo->query('SELECT scope,actor_name,action,target,details FROM audit_logs ORDER BY id DESC LIMIT 1')->fetch(PDO::FETCH_ASSOC) ?: [];
$cases = ['', 'احسان', 'عظیکی', 'ZRMM-no-such-history-1313', "' OR 1=1 --", '%', '_'];
foreach (['action','target','details'] as $field) {
    $value = trim((string)($sample[$field] ?? ''));
    if ($value !== '') $cases[] = mb_substr($value, 0, 12, 'UTF-8');
}
$checks = 0;
foreach ($cases as $q) {
    foreach ([[], ['scope' => (string)($sample['scope'] ?? ''), 'actor' => (string)($sample['actor_name'] ?? '')]] as $extra) {
        $filters = $extra + ['q' => $q];
        $rows = fetch_audit_logs($pdo, $filters, 2, 1);
        $where = []; $params = [];
        if (($filters['scope'] ?? '') !== '') { $where[] = 'scope = ?'; $params[] = $filters['scope']; }
        if (($filters['actor'] ?? '') !== '') { $where[] = 'actor_name LIKE ?'; $params[] = '%' . $filters['actor'] . '%'; }
        if ($q !== '') {
            $where[] = '(action LIKE ? OR target LIKE ? OR details LIKE ?)';
            for ($n = 0; $n < 3; $n++) $params[] = '%' . $q . '%';
        }
        $sql = $where ? ' WHERE ' . implode(' AND ', $where) : '';
        $expected = $pdo->prepare('SELECT COUNT(*) FROM audit_logs' . $sql); $expected->execute($params);
        if ($rows['total'] !== (int)$expected->fetchColumn() || count($rows['items']) > 2) throw new RuntimeException('Search count/pagination mismatch');
        if ($rows['pages'] !== max(1, (int)ceil($rows['total'] / 2))) throw new RuntimeException('Search page count mismatch');
        $second = fetch_audit_logs($pdo, $filters, 2, 2);
        if ($rows['items'] && $second['items'] && $rows['items'][0]['id'] <= $second['items'][0]['id']) throw new RuntimeException('Search ordering mismatch');
        $checks++;
    }
}
echo 'PASS: ' . $checks . " native-PDO searches, combined filters, result counts, ordering and pagination\n";
