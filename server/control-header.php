<?php
if (!isset($user, $activeTab, $todayLogins, $isLiveStreamRunning)) {
    http_response_code(404);
    exit;
}
?>
<header class="topbar">
    <button type="button" class="mobile-menu-toggle" id="mobileMenuToggle" aria-label="باز کردن منو" aria-controls="mobileMenuPanel" aria-expanded="false">
        <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M4 6h16"></path><path d="M4 12h16"></path><path d="M4 18h16"></path></svg>
    </button>
    <div class="mobile-menu-backdrop" id="mobileMenuBackdrop" hidden></div>
    <div class="mobile-menu-panel" id="mobileMenuPanel">
        <div class="mobile-menu-head">
            <span>منو</span>
            <button type="button" class="mobile-menu-close" id="mobileMenuClose" aria-label="بستن منو">
                <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M18 6 6 18"></path><path d="m6 6 12 12"></path></svg>
            </button>
        </div>
    <div class="control-header-main">
        <div class="control-header-tabs">
            <a class="tab <?php echo $activeTab === 'general' ? 'active' : ''; ?>" href="control.php?tab=general">کلیات</a>
            <a class="tab <?php echo $activeTab === 'coding' ? 'active' : ''; ?>" href="control.php?tab=coding">کدینگ</a>
            <a class="tab <?php echo $activeTab === 'monitoring' ? 'active' : ''; ?>" href="control.php?tab=monitoring">مانیتورینگ</a>
            <a class="tab <?php echo $activeTab === 'radar' ? 'active' : ''; ?>" href="control.php?tab=radar">رصد</a>
            <a class="tab <?php echo $activeTab === 'history' ? 'active' : ''; ?>" href="control.php?tab=history">سوابق</a>
            <a class="tab <?php echo $activeTab === 'credit' ? 'active' : ''; ?>" href="control.php?tab=credit">اعتبار</a>
            <a class="tab <?php echo $activeTab === 'settings' ? 'active' : ''; ?>" href="control.php?tab=settings">تنظیمات سامانه</a>
            <a class="tab <?php echo $activeTab === 'bonding' ? 'active' : ''; ?>" href="control.php?tab=bonding">باندینگ</a>
            
        </div>
        
    </div>
    <div class="top-actions">
        <div class="top-stats-icon ui-icon-only" data-tooltip="کاربران لاگین امروز: <?php echo h((string)$todayLogins); ?>" aria-label="کاربران لاگین امروز">
            <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M16 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="8.5" cy="7" r="4"/><path d="M20 8v6M23 11h-6"/></svg>
            <span class="top-stats-badge"><?php echo h((string)$todayLogins); ?></span>
        </div>
        <a class="btn ghost" href="admin.php">پنل مدیریت</a>
        <?php if (zrmm_access_level($user, 'access') > 0 || zrmm_access_level($user, 'users') > 0): ?><a class="btn ghost" href="access.php<?php echo zrmm_access_level($user, 'access') > 0 ? '' : '?view=users'; ?>">مدیریت دسترسی‌ها</a><?php endif; ?>
        
        <a class="btn ghost live-entry-btn" href="live.php">
            <?php if ($isLiveStreamRunning): ?>
                <span class="live-running-badge"><span class="live-running-dot"></span>در حال پخش</span>
            <?php endif; ?>
            ورود به پخش زنده
        </a>
        <?php if (can_access_finance($user)): ?>
            <a class="btn ghost" href="finance.php">مالی و انبار</a>
        <?php endif; ?>
        <a class="btn danger" href="logout.php">خروج</a>
    </div>
    </div>
</header>
<script src="assets/js/control-header.js?v=1" defer></script>
