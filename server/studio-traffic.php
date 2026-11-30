<?php
declare(strict_types=1);
require_once __DIR__ . '/studio-admin.php';
session_write_close();
if (($_GET['data'] ?? '') === '1') {
    header('Content-Type: application/json; charset=utf-8');
    $seconds = max(10, min(900, (int)($_GET['seconds'] ?? 300)));
    try {
        $body = studio_admin_request('api/traffic?seconds=' . $seconds);
        $data = json_decode($body, true);
        if (!is_array($data) || !isset($data['points'])) throw new RuntimeException('Invalid response');
        echo $body;
    } catch (Throwable $error) {
        http_response_code(503);
        echo json_encode(['error' => 'دادهٔ دریافت در دسترس نیست.'], JSON_UNESCAPED_UNICODE);
    }
    exit;
}
?>
<!doctype html>
<html lang="fa" dir="rtl"><head>
<meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>دریافت از فرستندهٔ ویندوز</title>
<link rel="stylesheet" href="/live/assets/css/style.css">
<link rel="stylesheet" href="/live/studio/traffic.css?v=20261112-1">
<script src="/live/studio/traffic.js?v=20261112-1" defer></script>
</head><body class="traffic-body">
<section class="card traffic-summary">
  <div class="traffic-toolbar">
    <div><h1>دریافت از فرستندهٔ ویندوز</h1><p id="trafficStatus" role="status">در حال دریافت اطلاعات…</p></div>
    <label>بازهٔ نمودار <select id="trafficWindow"><option value="60">۱ دقیقه</option><option value="300" selected>۵ دقیقه</option><option value="900">۱۵ دقیقه</option></select></label>
  </div>
  <div class="traffic-metrics">
    <div><span>دریافت در ثانیهٔ گذشته</span><strong id="trafficRate">—</strong><small>حجم واقعی صدا و تصویر</small></div>
    <div><span>میانگین دریافت در بازه</span><strong id="trafficMean">—</strong><small id="trafficVolume">حجم بازه: —</small></div>
    <div><span>بیشترین دریافت در بازه</span><strong id="trafficPeak">—</strong><small>پیک آپلود قطعه‌ها</small></div>
  </div>
  <div class="table-responsive"><table>
    <thead><tr><th>مسیر</th><th>دریافت (KB/s)</th><th>میانگین بیت‌ریت فشرده (kbps)</th><th>حجم آخرین قطعه (KB)</th><th>طول قطعه</th><th>صف ویندوز</th></tr></thead>
    <tbody id="trafficTracks"><tr><td colspan="6">در حال دریافت…</td></tr></tbody>
  </table></div>
</section>
<section class="card traffic-chart-card">
  <div class="traffic-chart-head"><h2>نمودار دریافت لحظه‌ای</h2><span>کیلوبایت بر ثانیه · KB/s</span></div>
  <div id="trafficLegend" class="traffic-legend" aria-label="مسیرهای نمودار"></div>
  <div class="dev-chart-shell" id="trafficChartWrap">
    <svg id="trafficChart" viewBox="0 0 960 320" width="100%" height="320" preserveAspectRatio="none" role="img" aria-label="نمودار دریافت صدا، تصویر و مجموع در هر ثانیه"></svg>
    <div id="trafficTooltip" class="dev-chart-tooltip" hidden></div>
  </div>
  <div class="traffic-explanation">نمودار، بایت‌های فشردهٔ دریافتی در هر ثانیه را نشان می‌دهد؛ ارسال مجدد هم شمرده می‌شود. میانگین بیت‌ریت فشرده از حجم و طول قطعه‌های جدیدِ پذیرفته‌شده در دو دقیقهٔ اخیر محاسبه می‌شود. به‌دلیل ارسال قطعه‌ای، قله و فاصلهٔ بین آپلودها طبیعی است.</div>
  <p id="trafficNotice" role="status"></p>
</section>
</body></html>
