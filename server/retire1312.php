<?php
declare(strict_types=1);
if (PHP_SAPI !== 'cli' || !in_array($argc, [3, 4], true)) exit(1);
$allowEmpty = ($argv[3] ?? '') === '--allow-empty-tables';
$root = realpath($argv[1]);
$backup = $argv[2];
if ($root === false || !is_dir($backup) || strpos(realpath($backup) . '/', $root . '/') === 0) exit(1);
require_once $root . '/live/config.php';
require_once $root . '/live/db.php';
$pdo = get_pdo();
$tables = ['gpt_messages', 'gpt_chats', 'network_connectivity_tests', 'network_radio_status_tests', 'network_eghbal1_status_tests'];
$existing = $pdo->query('SHOW TABLES')->fetchAll(PDO::FETCH_COLUMN);
$saved = ['tables' => [], 'settings' => []];
foreach ($tables as $table) {
    if (!in_array($table, $existing, true)) continue;
    $saved['tables'][$table] = ['create' => $pdo->query('SHOW CREATE TABLE `' . $table . '`')->fetch(PDO::FETCH_NUM)[1],
                              'rows' => $pdo->query('SELECT * FROM `' . $table . '`')->fetchAll(PDO::FETCH_ASSOC)];
}
$columns = $pdo->query('SHOW COLUMNS FROM settings')->fetchAll(PDO::FETCH_COLUMN);
$retiredColumns = array_values(array_intersect(['operation_mode', 'general_stream_mode'], $columns));
if ($retiredColumns) $saved['settings'] = $pdo->query('SELECT id,' . implode(',', $retiredColumns) . ' FROM settings')->fetchAll(PDO::FETCH_ASSOC);
$filename = $backup . '/retired-database.json';
if (is_file($filename)) throw new RuntimeException('An archive already exists; choose a fresh backup directory.');
$bytes = json_encode($saved, JSON_UNESCAPED_UNICODE | JSON_INVALID_UTF8_SUBSTITUTE | JSON_THROW_ON_ERROR);
if (file_put_contents($filename, $bytes, LOCK_EX) !== strlen($bytes)) throw new RuntimeException('Could not archive retired data.');
chmod($filename, 0600);
$dropped = []; $empty = []; $droppedColumns = []; $retainedColumns = [];
foreach (array_keys($saved['tables']) as $table) {
    try { $pdo->exec('DROP TABLE `' . $table . '`'); $dropped[] = $table; }
    catch (PDOException $error) {
        if (!$allowEmpty || (int)($error->errorInfo[1] ?? 0) !== 1142) throw $error;
        $pdo->exec('DELETE FROM `' . $table . '`');
        if ((int)$pdo->query('SELECT COUNT(*) FROM `' . $table . '`')->fetchColumn() !== 0) throw new RuntimeException('Retired data was not fully cleared.');
        $empty[] = $table;
    }
}
foreach ($retiredColumns as $column) {
    try { $pdo->exec('ALTER TABLE settings DROP COLUMN `' . $column . '`'); $droppedColumns[] = $column; }
    catch (PDOException $error) {
        if (!$allowEmpty || (int)($error->errorInfo[1] ?? 0) !== 1142) throw $error;
        $retainedColumns[] = $column;
    }
}
echo json_encode(['retired_tables' => $dropped, 'remaining_empty_tables' => $empty, 'retired_columns' => $droppedColumns,
                  'remaining_unused_columns' => $retainedColumns]) . PHP_EOL;
