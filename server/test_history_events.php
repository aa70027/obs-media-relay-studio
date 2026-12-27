<?php
declare(strict_types=1);
$site=$argv[1] ?? '/var/www/zrmm/public_html';
require $site.'/live/config.php'; require $site.'/live/db.php'; require $argv[2];
$pdo=get_pdo();$pdo->setAttribute(PDO::ATTR_EMULATE_PREPARES,false);
$rows=[
 [1,'ایجاد کاربر',[]],
 [2,'ویرایش کاربر',['before'=>['role'=>'user','is_active'=>1],'after'=>['role'=>'user','is_active'=>1]]],
 [3,'تغییر وضعیت کاربر',['new_state'=>'غیرفعال']],
 [4,'ویرایش کاربر',['before'=>['role'=>'user','is_active'=>0],'after'=>['role'=>'user','is_active'=>1]]],
 [5,'ویرایش کاربر',['before'=>['role'=>'user','is_active'=>1],'after'=>['role'=>'user','is_active'=>0]]],
 [6,'ویرایش کاربر',['before'=>['role'=>'user','is_active'=>1],'after'=>['role'=>'admin_sub','is_active'=>1]]],
 [7,'فعال کردن کاربر',[]], [8,'حذف کاربر',[]], [9,'ویرایش کاربر',null],
];
$parts=[];$fixture=[];
foreach($rows as $i=>$row){$parts[]="SELECT :fi_$i AS id,:fa_$i AS action,:fs_$i AS scope,:fd_$i AS details";$fixture['fi_'.$i]=$row[0];$fixture['fa_'.$i]=$row[1];$fixture['fs_'.$i]='پنل مدیریت';$fixture['fd_'.$i]=$row[2]===null?'invalid JSON':json_encode($row[2],JSON_UNESCAPED_UNICODE);}
$expected=['@user_add'=>[1],'@user_edit'=>[2,4,5,6,9],'@user_enable'=>[4,7],'@user_disable'=>[3,5],'@user_role'=>[6],'@user_delete'=>[8],'@user_any'=>[1,2,3,4,5,6,7,8,9],'@invalid'=>[]];
foreach($expected as $event=>$ids){$params=[];$where=zrmm_history_event_where($event,$params);$stmt=$pdo->prepare('SELECT id FROM ('.implode(' UNION ALL ',$parts).') AS fixture WHERE '.$where.' ORDER BY id');$stmt->execute($fixture+$params);$actual=array_map('intval',$stmt->fetchAll(PDO::FETCH_COLUMN));if($actual!==$ids)throw new RuntimeException('Event filter mismatch: '.$event);}
echo "PASS: native-PDO user event filters, historical state changes, edit transitions, role changes and invalid JSON\n";
