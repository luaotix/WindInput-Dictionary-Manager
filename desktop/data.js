const dataDialog=$('dataDialog');
let limitDefaults,backupRequest=0,backupSelection='',cleanupPreview=null,clearingBackups=false;
bridge.addEventListener('message',({data})=>{
  if(!data.profilePath)return;
  limitDefaults=data.limitDefaults;
  $('profileDir').value=data.profilePath;
  $('changeProfile').hidden=$('useProfile').hidden=!data.canRelocate;
  showPendingLocation(data.nextProfile,data.attaching);
});
function dataStatus(text,state='ok'){
  $('dataStatus').textContent=text;
  $('dataStatus').dataset.state=state;
}
for(const button of document.querySelectorAll('[data-local-folder]')){
  button.onclick=async()=>{
    $('folderError').textContent='';
    try{await send('dataFolder',{scope:button.dataset.localFolder})}
    catch(error){$('folderError').textContent=error.message}
  };
}
function displaySize(bytes){
  const units=['B','KiB','MiB','GiB','TiB'];
  let i=0;
  while(bytes>=1024&&i<units.length-1){bytes/=1024;i++}
  return bytes.toLocaleString('zh-CN',{maximumFractionDigits:i?2:0})+' '+units[i];
}
function showLocalData(selected=''){
  if(loading||saving||organizationBusy()||savingOptions||changingPaths)return;
  backupSelection=selected;
  const scope=$('backupScope');
  scope.replaceChildren(new Option(domain.label+'词库','current'),new Option('共享短语','phrases'),new Option('全部方案及短语','all'));
  if(selected)scope.add(new Option('当前选中的记录','single'),0);
  scope.value=selected?'single':'current';
  $('backupKeep').value='10';
  $('backupStats').textContent=$('cleanupSkipped').textContent='';
  dataStatus('');
  reviewCleanup(false);
  dataDialog.showModal();
  loadBackupPlan();
}
$('manageData').onclick=()=>showLocalData();
async function loadBackupPlan(){
  const request=++backupRequest;
  const scope=$('backupScope').value,keep=scope==='single'?0:+$('backupKeep').value;
  $('retainLabel').hidden=scope==='single';
  cleanupPreview=null;
  $('previewCleanup').disabled=true;
  $('backupStats').textContent=$('backupContext').textContent='';
  $('cleanupEstimate').textContent='正在核对备份……';
  try{
    const result=await send('backupPlan',{revision,scope,keep,selected:backupSelection});
    if(request!==backupRequest||!dataDialog.open)return;
    cleanupPreview=result;
    const {plan,user}=result;
    $('backupStats').textContent=plan.title||'所选范围共 '+number(plan.matching)+' 条，合计 '+displaySize(plan.matchingBytes)+'。';
    $('backupContext').textContent='清风用户目录 · '+user+
      (scope==='all'&&keep?'。每个词库方案和共享短语分别保留。':scope==='phrases'?'。短语记录由各方案共用。':'');
    $('cleanupEstimate').textContent=plan.count?
      '将删除 '+number(plan.count)+' 条备份，释放约 '+displaySize(plan.freed)+'。':
      plan.matching?'未超过保留条数，无需清理。':'此范围内没有可清理的备份。';
    $('cleanupSkipped').textContent=plan.skipped?'另有 '+number(plan.skipped)+' 个目录只读、内容异常或无法识别，已跳过。':'';
    $('previewCleanup').disabled=!plan.count;
  }catch(error){
    if(request!==backupRequest)return;
    $('cleanupEstimate').textContent='';
    dataStatus(error.message,'error');
  }
}
$('backupKeep').onchange=$('backupScope').onchange=()=>{dataStatus('');loadBackupPlan()};
function reviewCleanup(review){
  $('dataTitle').textContent=review?'确认清理备份':'清理备份';
  $('dataContents').hidden=$('previewCleanup').hidden=review;
  $('cleanupReview').hidden=$('confirmCleanup').hidden=!review;
  $('dataClose').textContent=review?'取消':'关闭';
  dataDialog.scrollTop=0;
}
$('previewCleanup').onclick=()=>{
  if(!cleanupPreview?.plan.count)return;
  const {plan,user}=cleanupPreview;
  const scope=$('backupScope').selectedOptions[0].text;
  $('cleanupSummary').textContent='将永久删除 '+number(plan.count)+' 条备份，约 '+displaySize(plan.freed)+'。';
  $('cleanupUser').textContent='清风用户目录 · '+user;
  const perScheme=$('backupScope').value==='all'&&+$('backupKeep').value?'各方案及共享短语分别':'';
  $('cleanupDetails').textContent=scope+' · '+(plan.title||perScheme+$('backupKeep').selectedOptions[0].text)+
    (plan.phrases?'。其中有 '+number(plan.phrases)+' 条共享短语备份，涉及所有方案。':'。');
  dataStatus('');
  reviewCleanup(true);
  $('dataClose').focus();
};
$('dataClose').onclick=()=>{
  if(clearingBackups)return;
  if($('cleanupReview').hidden)dataDialog.close();
  else {reviewCleanup(false);$('previewCleanup').focus()}
};
dataDialog.oncancel=e=>{e.preventDefault();$('dataClose').click()};
dataDialog.onclose=()=>{if(!dataDialog.open){backupRequest++;cleanupPreview=null}};
$('confirmCleanup').onclick=async()=>{
  if(clearingBackups||!cleanupPreview||$('cleanupReview').hidden)return;
  const {token,plan}=cleanupPreview;
  clearingBackups=true;
  $('confirmCleanup').disabled=$('dataClose').disabled=true;
  dataStatus('正在清理……');
  try{
    await send('clearBackups',{revision,token});
    dataStatus('已清理 '+number(plan.count)+' 条备份，约 '+displaySize(plan.freed)+'。');
  }catch(error){dataStatus(error.message,'error')}
  finally{
    clearingBackups=false;
    $('confirmCleanup').disabled=$('dataClose').disabled=false;
    reviewCleanup(false);
    if(settingsDraft)refreshStorage();
    if(actionOpen==='restore'){
      $('apply').disabled=true;
      buildChange=null;
      requestHistory();
    }
    $('dataClose').focus();
    await loadBackupPlan();
  }
};

let usageTicket=0,usageInfo=null,suggestedLimits={};
function fillStorage(limits){
  suggestedLimits={mb:limitDefaults.mb,records:limitDefaults.records,forever:1,[limits.mode]:limits.limit};
  $('limitMode').value=limits.mode;
  $('cacheLimit').value=limits.cache;
  changeLimitMode();
  dismissStoragePrompts();
  if(settingsTab==='storage')refreshStorage();
}
function changeLimitMode(){
  const mode=$('limitMode').value;
  $('backupLimit').hidden=$('backupLimit').disabled=$('limitUnit').hidden=mode==='forever';
  $('backupLimit').value=suggestedLimits[mode];
  $('limitUnit').textContent=mode==='records'?'条':'MiB';
}
function dismissStoragePrompts(){
  $('cacheReview').hidden=true;
  closeLocation();
  $('folderError').textContent=$('storageStatus').textContent='';
}
function storageError(error){
  $('storageStatus').textContent=error.message;
  $('storageStatus').dataset.state='error';
}
function showPendingLocation(path,existing=false){
  $('pendingLocation').hidden=!path;
  $('undoLocation').textContent=existing?'取消切换':'取消迁移';
  $('locationNote').textContent=path?(existing?'待切换至 ':'待迁移至 ')+path+'。关闭全部 WDM 窗口后，下次启动时生效。':'';
}
function limitsChanged(){
  const mode=$('limitMode').value;
  if($('backupLimit').validity.valid)suggestedLimits[mode]=+$('backupLimit').value;
  if($('storagePrefs').querySelector('input:invalid')){updateSettingsStatus();return}
  settingsDraft.patch({limits:{mode,limit:suggestedLimits[mode],cache:+$('cacheLimit').value}});
  refreshStorage();
}
$('backupLimit').oninput=$('cacheLimit').oninput=limitsChanged;
$('limitMode').onchange=()=>{changeLimitMode();limitsChanged()};
$('refreshUsage').onclick=()=>refreshStorage();
async function refreshStorage(){
  if(!settingsDraft)return;
  usageInfo=null;
  const serial=++usageTicket,limits=settingsDraft.value.limits;
  $('trimConfirm').checked=false;
  $('trimConsent').hidden=true;
  try{
    const info=await send('storageInfo',{revision,limits});
    if(serial!==usageTicket||!settingsDraft)return;
    usageInfo=info;
    const {plan,webBytes,backupBytes,cacheBytes,profileBytes}=info;
    $('profileSize').textContent='共 '+displaySize(profileBytes);
    $('usageBreakdown').textContent='设置及其他 '+displaySize(Math.max(0,profileBytes-backupBytes-webBytes))+' · 全部备份 '+displaySize(backupBytes)+' · 界面运行数据 '+displaySize(webBytes);
    $('backupUsage').textContent=number(plan.total)+' 条 · '+displaySize(plan.bytes);
    $('storageFolder').title=info.folder;
    $('storageFolder').disabled=!info.exists;
    $('backupSplit').hidden=!plan.total;
    $('wordPart').textContent='词库 '+number(plan.total-plan.phraseCount)+' 条 · '+displaySize(plan.bytes-plan.phraseBytes);
    $('phrasePart').textContent='共享短语 '+number(plan.phraseCount)+' 条 · '+displaySize(plan.phraseBytes);
    const bySize=limits.mode==='mb',used=bySize?plan.bytes:plan.total;
    const max=Math.max(used,bySize?limits.limit*1048576:limits.limit);
    const phrases=bySize?plan.phraseBytes:plan.phraseCount;
    $('limitTrack').hidden=limits.mode==='forever'||!plan.total;
    $('wordFill').style.width=100*(used-phrases)/max+'%';
    $('phraseFill').style.width=100*phrases/max+'%';
    $('webUsage').textContent=displaySize(cacheBytes);
    $('retentionHelp').textContent=(info.preserveExisting&&limits.mode==='forever'?'升级前的备份已保留。':'')+
      (limits.mode==='forever'?'当前用户目录的保存记录只在手动清理时删除。':
      '仅统计当前清风用户目录，词库和短语共用上限。超限时从最早的记录开始清理，保留最近一次操作供撤销。')+
      (bySize&&plan.bytes-plan.freed>limits.limit*1048576?'最近一次备份已单独超过上限。':'')+
      (plan.skipped?'已跳过 '+plan.skipped+' 个异常或只读目录。':'');
    const changes=[];
    if(plan.count)changes.push(number(plan.count)+' 条旧备份（'+displaySize(plan.freed)+'）');
    if(limits.cache<settingsData.limits.cache&&cacheBytes>limits.cache*1048576)changes.push('现有磁盘缓存');
    $('trimConsent').hidden=!changes.length||JSON.stringify(limits)===JSON.stringify(settingsData.limits);
    $('trimConsent').querySelector('span').textContent='确认保存时永久清理'+changes.join('和')+'。';
    showPendingLocation(info.nextProfile,info.attaching);
  }catch(error){if(serial===usageTicket)storageError(error)}
}
function confirmLimits(changes){
  if(!usageInfo||!$('trimConsent').hidden&&!$('trimConfirm').checked){
    if(settingsTab!=='storage')showTab('storage');
    updateSettingsStatus(usageInfo?'请先确认清理范围，再保存设置。':'请核对存储用量后再保存。','error');
    if(!$('trimConsent').hidden)$('trimConfirm').focus();
    return false;
  }
  if($('trimConfirm').checked)changes.consent=usageInfo.plan.fingerprint;
  return true;
}
$('profileDir').onfocus=$('profileDir').onclick=()=>$('profileDir').select();
let usingExisting=false,reviewedLocation=null,locationRequest=0;
function resetLocationReview(){
  locationRequest++;
  reviewedLocation=null;
  $('folderError').textContent='';
  $('locationReview').hidden=true;
  $('scheduleLocation').disabled=false;
  $('scheduleLocation').textContent=usingExisting?'检查目录':'确认迁移';
}
function closeLocation(){
  $('locationEdit').hidden=true;
  resetLocationReview();
}
function editLocation(existing){
  usingExisting=existing;
  resetLocationReview();
  $('locationHelp').textContent=existing?
    '选择含有 WDM 设置或操作备份的文件夹。切换后直接使用其中的数据，保留当前目录，两边的内容不会合并。':
    '下次启动时复制并校验设置与备份，重建界面缓存。保留原目录，不移动清风词库。';
  $('locationEdit').hidden=false;
  const input=$('locationInput');
  input.placeholder=existing?'选择已有的 WDM 个人数据目录':'选择独立的空文件夹';
  input.setAttribute('aria-label',input.placeholder);
  input.value='';
  input.focus();
}
$('changeProfile').onclick=()=>editLocation(false);
$('useProfile').onclick=()=>editLocation(true);
$('locationInput').oninput=resetLocationReview;
$('pickLocation').onclick=async()=>{
  const token=++locationRequest;
  try{
    const folder=await send('pickLocation',{revision,scope:usingExisting?'existing':'empty'});
    if(folder&&token===locationRequest){$('locationInput').value=folder;resetLocationReview()}
  }catch(error){if(token===locationRequest)$('folderError').textContent=error.message}
};
$('dismissLocation').onclick=()=>{
  closeLocation();
  $(usingExisting?'useProfile':'changeProfile').focus();
};
$('locationInput').onkeydown=e=>{
  if(e.isComposing)return;
  if(e.key==='Escape'){e.preventDefault();e.stopPropagation();$('dismissLocation').click()}
  else if(e.key==='Enter'&&!reviewedLocation){e.preventDefault();$('scheduleLocation').click()}
};
async function scheduleLocation(query){
  $('folderError').textContent='';
  const existing=!!query&&usingExisting;
  const token=++locationRequest;
  $('scheduleLocation').disabled=true;
  try{
    if(existing&&(!reviewedLocation||reviewedLocation.path!==query)){
      const review=await send('inspectLocation',{revision,query});
      if(token!==locationRequest)return;
      reviewedLocation=review;
      $('locationInput').value=review.path;
      $('locationReview').textContent='已识别 '+(review.version?'WDM 数据 v'+review.version:'旧版 WDM 数据')+
        ' · '+number(review.configs)+' 个配置文件 · '+number(review.backups)+' 条操作备份。'+
        (review.version?'':'首次升级前会备份配置。')+'关闭全部窗口后，下次启动生效。';
      $('locationReview').hidden=false;
      $('scheduleLocation').textContent='确认使用此目录';
      return;
    }
    $('locationEdit').inert=true;
    const next=await send('location',{revision,query,scope:existing?'existing':'empty',token:existing?reviewedLocation.fingerprint:''});
    closeLocation();
    showPendingLocation(next.path,next.attaching);
    refreshStorage();
  }catch(error){
    if(token===locationRequest){resetLocationReview();$('folderError').textContent=error.message}
  }finally{
    $('locationEdit').inert=false;
    if(token===locationRequest)$('scheduleLocation').disabled=false;
  }
}
$('scheduleLocation').onclick=()=>{
  const path=$('locationInput').value.trim();
  if(!path){$('folderError').textContent=usingExisting?'请选择已有的 WDM 个人数据目录。':'请选择空文件夹。';return}
  scheduleLocation(path);
};
$('undoLocation').onclick=()=>scheduleLocation('');
$('clearWebCache').onclick=()=>{$('cacheReview').hidden=false;$('cacheCancel').focus()};
$('cacheCancel').onclick=()=>{$('cacheReview').hidden=true;$('clearWebCache').focus()};
let clearingCache=false;
$('cacheConfirm').onclick=async()=>{
  if(clearingCache||savingOptions||changingPaths||loading)return;
  clearingCache=true;
  document.body.inert=true;
  document.body.setAttribute('aria-busy','true');
  $('storageStatus').textContent='正在清理网页缓存……';
  $('storageStatus').dataset.state='';
  $('cacheReview').hidden=true;
  $('clearWebCache').disabled=true;
  try{
    await send('clearCache',{revision});
    $('storageStatus').dataset.state='ok';
    $('storageStatus').textContent='已清理词库界面的网页缓存。';
    refreshStorage();
  }catch(error){storageError(error)}
  finally{
    clearingCache=false;
    document.body.inert=false;
    document.body.removeAttribute('aria-busy');
    $('clearWebCache').disabled=false;
    $('clearWebCache').focus({preventScroll:true});
  }
};
