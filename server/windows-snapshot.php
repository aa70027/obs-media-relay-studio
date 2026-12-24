<?php
declare(strict_types=1);
require_once __DIR__ . '/studio-admin.php';
session_write_close();
if (($_GET['raw'] ?? '') === '1') {
    $_GET['first'] = '1'; $_GET['original'] = '1';
    require __DIR__ . '/windows-camera.php'; exit;
}
?>
<!doctype html>
<html lang="fa" dir="rtl"><head>
<meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>تصاویر دوربین</title>
<style>
body{margin:0;background:#0f172a;color:#f8fafc;font-family:Tahoma,Arial,sans-serif}main{max-width:1200px;margin:auto;padding:20px}h1{font-size:21px}.camera-grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(280px,1fr));gap:16px}.camera-card{background:#111827;border:1px solid #334155;border-radius:12px;overflow:hidden}.camera-card h2{font-size:16px;padding:12px;margin:0}.camera-card img{display:block;width:100%;height:330px;object-fit:contain;background:#020617}.camera-card p{padding:10px;font-size:12px}.camera-card a{color:inherit}.actions{display:flex;flex-wrap:wrap;gap:12px;margin:16px 0}.actions button,.actions a{font:inherit;border:1px solid #64748b;border-radius:8px;padding:9px 14px;background:#1e293b;color:#fff;text-decoration:none;cursor:pointer}.actions [data-state=running]{background:#166534}.actions [data-state=stopped]{background:#b91c1c}#cameraStatus{min-height:25px}
</style></head><body><main>
<h1>تصاویر دوربین</h1>
<p>تصاویر فشردهٔ آماده‌شده در کلاینت ویندوزی نمایش داده می‌شوند. برای دریافت عکس اصلی از خود دوربین روی تصویر کلیک کنید.</p>
<div class="actions"><button id="refreshCameras" type="button">بروزرسانی</button><button id="autoRefreshCameras" type="button" data-state="idle">رفرش خودکار</button><a href="control.php?tab=general">بازگشت به مرکز کنترل</a></div>
<p id="cameraStatus" role="status">در حال دریافت فهرست دوربین‌ها…</p>
<div class="camera-grid" id="cameraGrid"></div>
</main><script src="assets/js/windows-snapshot.js?v=1312" defer></script></body></html>
