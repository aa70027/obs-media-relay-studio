<section class="card" id="studioSources" data-csrf="<?php echo h($obsPanelCsrf); ?>">
    <h2>سورس تصویر فرستندهٔ ویندوز</h2>
    <p>سورس انتخاب‌شده <strong id="studioSourceCurrent">—</strong></p>
    <div class="general-actions">
        <label>سورس تصویر <select id="studioSourceChoices" disabled></select></label>
        <button type="button" class="btn primary" id="studioSourceChange" disabled>تغییر سورس تصویر</button>
    </div>
    <p id="studioSourceStatus" class="hint" role="status">در حال دریافت فهرست سورس‌ها…</p>
</section>
<script src="/live/assets/js/studio-sources.js?v=138" defer></script>
