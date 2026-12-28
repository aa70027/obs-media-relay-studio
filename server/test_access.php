<?php
declare(strict_types=1);
require_once __DIR__.'/access-lib.php';
$checks=0;
function check($ok,$label){global $checks;if(!$ok)throw new RuntimeException('Failed: '.$label);$checks++;}
$viewer=['role'=>'user','_access'=>array_fill_keys(array_keys(zrmm_access_sections()),1)];
$editor=['role'=>'user','_access'=>array_fill_keys(array_keys(zrmm_access_sections()),2)];
$none=['role'=>'user','_access'=>array_fill_keys(array_keys(zrmm_access_sections()),0)];
foreach(['general','monitoring','radar','history','credit','settings','coding','bonding'] as $tab){
    check(zrmm_access_allowed_route($viewer,'control.php',['tab'=>$tab],'GET'),'view '.$tab);
    check(!zrmm_access_allowed_route($none,'control.php',['tab'=>$tab],'GET'),'deny '.$tab);
    check(!zrmm_access_allowed_route($viewer,'control.php',['tab'=>$tab],'POST',['action'=>'update_settings']),'deny settings write via '.$tab);
}
foreach(['recordings-api.php','access-api.php','studio-client-settings.php','studio-sources.php','obs-panel-api.php','radio-control-api.php','finance.php'] as $file){
    check(zrmm_access_allowed_route($viewer,$file,[],'GET'),'API read '.$file);
    check(!zrmm_access_allowed_route($viewer,$file,[],'POST'),'API read-only '.$file);
    check(zrmm_access_allowed_route($editor,$file,[],'POST'),'API write '.$file);
    check(!zrmm_access_allowed_route($none,$file,[],'GET'),'API denied '.$file);
}
check(!zrmm_access_allowed_route($viewer,'radar_api.php',['action'=>'delete'],'GET'),'GET cannot delete');
check(zrmm_access_allowed_route($viewer,'radar_api.php',['action'=>'logs'],'GET'),'view logs');
$specific=$none;$specific['_access']['general']=2;
check(!zrmm_access_allowed_route($specific,'control.php',['tab'=>'general'],'POST',['action'=>'delete_login_device']),'cannot spoof sessions with general tab');
check(!zrmm_access_allowed_route($specific,'control.php',['tab'=>'general'],'POST',['action'=>'tci_ftth_login']),'cannot spoof credit');
check(!zrmm_access_allowed_route($specific,'studio-sources.php',[],'POST'),'general does not grant source commands');
check(!zrmm_access_allowed_route($specific,'control.php',['tab'=>'settings','settings_tab'=>'windows'],'GET'),'clients are separate');
$specific['_access']['recordings_settings']=1;
check(zrmm_access_allowed_route($specific,'recordings-api.php',['settings'=>'1'],'GET'),'recording settings view independent');
check(!zrmm_access_allowed_route($specific,'recordings-api.php',['settings'=>'1'],'POST'),'recording settings read only');
try{zrmm_access_check_ceiling($viewer,$editor['_access']);check(false,'ceiling');}catch(RuntimeException $e){check($e->getCode()===403,'ceiling rejects escalation');}
check(zrmm_access_home(['role'=>'user','_access'=>['clients'=>1]])==='control.php?tab=settings&settings_tab=windows','clients-only landing');
check(zrmm_access_home($none)==='access-denied.php','zero permission landing');
check(zrmm_access_home(['role'=>'user','_access'=>['live'=>1,'archive'=>1]])==='live.php','ordinary viewers land on live playback');
foreach([['sources'=>1],['sessions'=>1]] as $v){try{zrmm_access_permissions($v);check(false,'parent scope required');}catch(RuntimeException $e){check($e->getCode()===400,'parent scope required');}}
echo json_encode(['ok'=>true,'checks'=>$checks]),"\n";
