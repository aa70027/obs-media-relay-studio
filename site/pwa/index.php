<?php
declare(strict_types=1);
header('Cache-Control: no-store');
$page = file_get_contents(dirname(__DIR__) . '/index.html');
$page = str_replace('<body>', '<body data-pwa-entry="true">', $page);
$page = preg_replace('/<!-- APP_INSTALL_START -->.*?<!-- APP_INSTALL_END -->/s', '', $page);
echo $page;
