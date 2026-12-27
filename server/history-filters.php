<?php
declare(strict_types=1);
function zrmm_history_scope_options(PDO $pdo): array {
    $options = ['' => 'همهٔ بخش‌ها و رویدادها'];
    foreach (['کنترل پنل','مرکز کنترل','پنل مدیریت','رصد','استودیو','آرشیو ضبط‌ها'] as $scope) $options[$scope] = $scope;
    foreach ($pdo->query("SELECT DISTINCT scope FROM audit_logs WHERE scope<>'' ORDER BY scope")->fetchAll(PDO::FETCH_COLUMN) as $scope) $options[(string)$scope] = (string)$scope;
    return $options + ['@user_any'=>'همهٔ رویدادهای کاربران','@user_add'=>'افزودن کاربر','@user_edit'=>'ویرایش کاربر',
        '@user_enable'=>'فعال کردن کاربر','@user_disable'=>'غیرفعال کردن کاربر','@user_delete'=>'حذف کاربر','@user_role'=>'تغییر نقش کاربر'];
}
function zrmm_history_event_where(string $event, array &$params): string {
    $actions = ['@user_add'=>['ایجاد کاربر','افزودن کاربر'],'@user_edit'=>['ویرایش کاربر'],'@user_delete'=>['حذف کاربر']];
    if (isset($actions[$event])) {
        $parts=[];
        foreach ($actions[$event] as $i=>$action) { $key='history_event_'.$i; $params[$key]=$action; $parts[]='action = :'.$key; }
        return '(' . implode(' OR ',$parts) . ')';
    }
    if ($event === '@user_any') { $params['history_panel']='پنل مدیریت'; $params['history_user']='%کاربر%'; return '(scope=:history_panel AND action LIKE :history_user)'; }
    if ($event === '@user_role') {
        $params['history_role_action']='ویرایش کاربر';
        return "(action=:history_role_action AND CASE WHEN JSON_VALID(details) THEN JSON_UNQUOTE(JSON_EXTRACT(details,'$.before.role')) <> JSON_UNQUOTE(JSON_EXTRACT(details,'$.after.role')) ELSE 0 END)";
    }
    if ($event === '@user_enable' || $event === '@user_disable') {
        $enabled=$event==='@user_enable';
        $params['history_state_action']=$enabled?'فعال کردن کاربر':'غیرفعال کردن کاربر';
        $params['history_old_action']='تغییر وضعیت کاربر';
        $params['history_state']='%"new_state":"'.($enabled?'فعال':'غیرفعال').'"%';
        $params['history_edit_action']='ویرایش کاربر';
        $before=$enabled?'0':'1'; $after=$enabled?'1':'0';
        return "(action=:history_state_action OR (action=:history_old_action AND details LIKE :history_state) OR (action=:history_edit_action AND CASE WHEN JSON_VALID(details) THEN JSON_EXTRACT(details,'$.before.is_active')=$before AND JSON_EXTRACT(details,'$.after.is_active')=$after ELSE 0 END))";
    }
    return '1=0';
}
