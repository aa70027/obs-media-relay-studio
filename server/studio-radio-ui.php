<?php
if (empty($_SESSION['studio_radio_csrf'])) $_SESSION['studio_radio_csrf'] = bin2hex(random_bytes(32));
?>
<meta name="studio-radio-csrf" content="<?= htmlspecialchars($_SESSION['studio_radio_csrf'], ENT_QUOTES, 'UTF-8') ?>">
<link rel="stylesheet" href="/live/studio/radio-player.css?v=1.1.0">
<script src="/live/studio/radio-player.js?v=1.1.0" defer></script>
