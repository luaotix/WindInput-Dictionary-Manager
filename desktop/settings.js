// 与 WTM 共用预览、保存和回退语义。方案与目录有独立的提交入口。
let settingsDraft=null, savingOptions=false, pendingExit=null;
let settingsTab='general';
const tabs=['general','theme','key','storage','about'];
const pathsEdited=()=>!$('applyPaths').disabled;
function invalidSetting(){
  return $('generalPrefs').querySelector('input:invalid')||$('storagePrefs').querySelector('input:invalid')||
    (!$('fontsReady').hidden&&$('fontsReady').querySelector('input:invalid:not(:disabled)'));
}
function dirtySettings(){
  return !!settingsDraft&&(settingsDraft.dirty||!!invalidSetting());
}
function updateSettingsStatus(text='',state=''){
  if(!settingsDraft)return;
  const dirty=dirtySettings(),paths=pathsEdited(),status=$('settingsStatus');
  $('settingsActions').hidden=!!pendingExit||settingsTab==='about'&&!dirty&&!paths;
  $('saveOptions').disabled=savingOptions||!dirty;
  $('discard').disabled=savingOptions||!(dirty||paths);
  status.textContent=text||(invalidSetting()?'请检查输入的数值。':dirty?'有未保存的修改':paths?'目录尚未应用，请在常规页单独应用。':'');
  status.dataset.state=state||(invalidSetting()?'error':paths?'warn':'');
}
function settings(open){
  if(loading||editing||changingPaths||quickSaving||savingOptions||clearingCache||pendingExit||organizationBusy()||!settingsData.font)return;
  if(!open&&guardSettings(()=>settings(false)))return;
  switchPage(open?'preferences':previousPage);
  if(!open)recordView();
}
$('settings').onclick=()=>settings($('preferences').hidden);
$('back').onclick=()=>settings(false);
function showTab(tab){
  settingsTab=tab;
  for(const id of tabs){
    $(id+'Prefs').hidden=id!==tab;
    $(id+'Tab').classList.toggle('selected',id===tab);
    $(id+'Tab').setAttribute('aria-pressed',id===tab);
  }
  if(tab==='theme')requestFonts();
  if(tab==='storage')refreshStorage();
  else dismissStoragePrompts();
  $('prefScroll').scrollTop=0;
  updateSettingsStatus();
}
for(const tab of tabs)$(tab+'Tab').onclick=()=>showTab(tab);

function sizeListPreview(){
  const preview=$('listPreview');
  if(!preview.firstChild||!settingsDraft)return;
  const keys=[...preview.firstChild.children].map(el=>el.dataset.col);
  const factors=columnWidths(settingsDraft.value.resetWidths?null:prefs[widthsKey()]);
  const plan=columnPlan(preview,preview.firstChild,keys,factors);
  if(!plan)return;
  applyColumnPlan(preview.style,plan);
}
new ResizeObserver(sizeListPreview).observe($('listPreview'));
function renderListPreview(d){
  const preview=$('listPreview'),phrases=phraseMode();
  const keys=visibleColumns(columnOrder(d.resetColumns?null:prefs[orderKey()]),phrases);
  const key=JSON.stringify([keys,d.resetWidths,prefs[widthsKey()],domain.id,d.density,d.lowercaseEnglishCode]);
  if(preview.dataset.layout===key)return;
  preview.dataset.layout=key;
  preview.dataset.density=d.density;
  const examples=phrases?[['清风徐来','wind'],['稍后回复','reply']]:
    domain.id==='english'?['Wind','Lake'].map(word=>[word,d.lowercaseEnglishCode?word.toLowerCase():word]):
    domain.id==='wubi86'?[['工','a'],['中','khk']]:
    domain.table?[['示例一','abc'],['示例二','def']]:[['清风','qing feng'],['远山','yuan shan']];
  preview.replaceChildren(...[
    {word:phrases?'短语':'词条',code:'编码',weight:'权重',book:phrases?'来源':'所属词库',status:'状态',uses:'次数',lastUsed:'最近使用',idle:'闲置天数',action:'调整方式',position:'位置'},
    {word:examples[0][0],code:examples[0][1],weight:'1000',book:phrases?'默认库':'主词库',status:'',uses:'3',lastUsed:'2026-01-08 09:10',idle:'0',action:'置顶',position:'1'},
    {word:examples[1][0],code:examples[1][1],weight:'680',book:phrases?'常用回复':'补充词库',status:'停用',uses:'1',lastUsed:'2026-01-06 08:30',idle:'2',action:'屏蔽此编码',position:'—'}
  ].map(values=>{
    const row=node('div');
    for(const key of keys){
      const cell=node('span',values[key]);
      cell.dataset.col=key;
      row.append(cell);
    }
    return row;
  }));
  sizeListPreview();
}
function previewSettings(d){
  if(d.uiTheme!==document.documentElement.dataset.uiTheme)applyUiTheme(d.uiTheme);
  for(const radio of $('themeChoices').querySelectorAll('input'))radio.checked=radio.value===d.uiTheme;
  $('density').value=d.density;
  paintStartup(d.startup);
  $('lowercaseEnglishCode').checked=d.lowercaseEnglishCode;
  $('englishCodeExample').textContent='自动出码示例　Open Book → '+(d.lowercaseEnglishCode?'openbook':'OpenBook');
  $('resetWidths').disabled=d.resetWidths||!(prefs.widths||prefs.tempWidths||prefs.freqWidths||prefs.shadowWidths);
  $('resetColumns').disabled=d.resetColumns||!(prefs.columnOrder||prefs.tempOrder||prefs.freqOrder||prefs.shadowOrder);
  renderListPreview(d);
  updateSettingsStatus();
}
WtmUI.chooser($('themeChoices'),document.documentElement.dataset.uiTheme,uiTheme=>settingsDraft.patch({uiTheme}));
function newDraft(){
  const {uiTheme,font,defaultWeight,lowercaseEnglishCode}=settingsData;
  settingsDraft=WtmUI.draft({startup:settingsData.startup,uiTheme,font,defaultWeight,lowercaseEnglishCode,limits:settingsData.limits,shortcuts:bindings,density:prefs.density||'normal',
    resetWidths:false,resetColumns:false},previewSettings,d=>({...d,startup:validStartup(d.startup)}));
}
function applyHostTheme(uiTheme){
  if(!settingsData.font||dirtySettings()||dirtyEditor()||pendingExit||operationBusy())return false;
  if(!WtmUI.config.themes.some(t=>t.id===uiTheme))return false;
  WtmUI.theme(document.documentElement,uiTheme);
  settingsData.uiTheme=uiTheme;
  if(settingsDraft){
    newDraft();
    previewSettings(settingsDraft.value);
  }
  return true;
}
function fillSettings(){
  const d=settingsDraft.value;
  $('defaultWeight').value=d.defaultWeight;
  fillStorage(d.limits);
  $('listScope').textContent='行距和列布局按当前目录的'+domain.label+'方案保存。词库和短语共用列布局。';
  $('listPrefs').hidden=!domain.id;
  if(!$('fontsReady').hidden)setupFonts(d.font);
  $('keyList').querySelectorAll('[data-binding]').forEach(paintKey);
  keyMessage();
  previewSettings(d);
}
function beginSettings(){
  newDraft();
  fillPaths(roots);
  fillSettings();
  showTab(settingsTab);
  $(settingsTab+'Tab').focus({preventScroll:true});
}
function endSettings(){
  settingsDraft=null;
  locationTicket++;
  locationKey='';
  for(const id of ['sampleText','roles','sampleWord'])UiType.release($(id));
}
$('density').onchange=e=>settingsDraft.patch({density:e.target.value});
$('resetWidths').onclick=()=>settingsDraft.patch({resetWidths:true});
$('resetColumns').onclick=()=>settingsDraft.patch({resetColumns:true});
$('defaultWeight').oninput=$('defaultWeight').onchange=()=>{
  const field=$('defaultWeight');
  if(field.validity.valid)settingsDraft.patch({defaultWeight:field.valueAsNumber});
  else updateSettingsStatus();
};
$('lowercaseEnglishCode').onchange=e=>settingsDraft.patch({lowercaseEnglishCode:e.target.checked});
$('resetWeight').onclick=()=>{$('defaultWeight').value=1000;$('defaultWeight').oninput()};
$('fontsReady').addEventListener('input',()=>updateSettingsStatus());
function cancelSettings(includePaths){
  settingsDraft.cancel();
  if(includePaths)fillPaths(roots);
  fillSettings();
  updateSettingsStatus('已恢复上次保存的设置。');
}
$('discard').onclick=()=>cancelSettings(true);

function changedSettings(d){
  const changes={revision};
  for(const key of ['uiTheme','font','shortcuts','defaultWeight','lowercaseEnglishCode','limits','startup']){
    const before=key==='shortcuts'?bindings:settingsData[key];
    if(JSON.stringify(d[key])!==JSON.stringify(before))changes[key]=d[key];
  }
  const listChanges={};
  if(d.density!==(prefs.density||'normal'))listChanges.density=d.density;
  if(d.resetWidths)listChanges.resetWidths=true;
  if(d.resetColumns)listChanges.resetColumns=true;
  if(Object.keys(listChanges).length)changes.listChanges=listChanges;
  return changes;
}
async function saveSettings(after){
  if(!settingsDraft||savingOptions||clearingCache||pendingExit||changingPaths)return;
  const invalid=invalidSetting();
  if(invalid){
    showTab(invalid.closest('#generalPrefs')?'general':invalid.closest('#storagePrefs')?'storage':'theme');
    invalid.focus();
    invalid.reportValidity();
    updateSettingsStatus('请修正数值后再保存。','error');
    return;
  }
  if(!settingsDraft.dirty)return;
  const values=settingsDraft.value,changes=changedSettings(values);
  if(changes.limits&&!confirmLimits(changes))return;
  const focus=document.activeElement;
  savingOptions=true;
  $('preferences').inert=$('sidebar').inert=true;
  updateSettingsStatus('正在保存……');
  let failure,result;
  try{
    await settingsDraft.save(async()=>{result=await send('settings',changes);return result===true||typeof result?.note==='string'});
  }catch(error){failure=error}
  finally{
    savingOptions=false;
    $('preferences').inert=$('sidebar').inert=false;
  }
  if(failure){
    if(changes.limits)refreshStorage();
    updateSettingsStatus('保存失败，修改已保留。'+failure.message,'error');
    focus?.focus({preventScroll:true});
    return;
  }
  const {font,uiTheme,defaultWeight:weight,lowercaseEnglishCode,shortcuts}=values;
  Object.assign(settingsData,{startup:values.startup,font,uiTheme,defaultWeight:weight,lowercaseEnglishCode,shortcuts,limits:values.limits});
  if(changes.limits)refreshStorage();
  if(changes.startup){trimPositions();saveWorkspace()}
  if(changes.font)applyFonts();
  if(changes.shortcuts){bindings={...shortcuts};syncKeyHints()}
  if(changes.listChanges){
    if(changes.listChanges.density)prefs.density=values.density;
    if(values.resetWidths){delete prefs.widths;delete prefs.tempWidths;delete prefs.freqWidths;delete prefs.shadowWidths}
    if(values.resetColumns){delete prefs.columnOrder;delete prefs.tempOrder;delete prefs.freqOrder;delete prefs.shadowOrder}
    appearance();
  }
  if(Object.hasOwn(changes,'lowercaseEnglishCode')&&domain.id==='english'){
    const item=readings.get('quickCode');
    if(item&&!item.manual)autoCode($('query').value.trim(),item.input,item.holder);
  }
  if(!$('quick').hidden&&!quickOverridden)$('quickWeight').value=defaultWeight();
  newDraft();
  previewSettings(settingsDraft.value);
  updateSettingsStatus(pathsEdited()?'设置已保存，目录仍需单独应用。':'设置已保存。'+(result?.note||''),'ok');
  if(after)after();
  else (focus?.disabled?$(settingsTab+'Tab'):focus)?.focus({preventScroll:true});
}
$('saveOptions').onclick=()=>saveSettings();

// 在变更查询、选区或历史位置之前拦截导航。目录必须由「应用并重新加载」明确提交。
function guardSettings(next,reason='leave'){
  if(!settingsDraft)return false;
  if(pendingExit||savingOptions||clearingCache||changingPaths)return true;
  const dirty=dirtySettings(),pathOnly=!dirty&&pathsEdited()&&reason!=='path';
  if(!dirty&&!pathOnly)return false;
  pendingExit={next,reason,pathOnly,focus:document.activeElement};
  const verb={path:'切换目录',domain:'重新加载词库',organize:'整理词库',close:'关闭窗口',leave:'离开设置'}[reason];
  $('exitQuestion').textContent=pathOnly?'目录修改尚未应用，放弃修改并'+verb+'？':'有未保存的设置。'+verb+'前要保存吗？';
  $('exitSave').hidden=pathOnly;
  $('exitSave').textContent=reason==='close'?'保存并关闭':reason==='leave'?'保存并离开':'保存并继续';
  $('exitDiscard').textContent=pathOnly?'放弃目录修改':'放弃修改';
  $('settingsActions').hidden=true;
  $('exitGuard').hidden=false;
  $('prefScroll').inert=document.querySelector('.prefHeading').inert=$('sidebar').inert=true;
  $('exitStay').focus();
  return true;
}
function stayInSettings(){
  const intent=pendingExit;
  pendingExit=null;
  $('exitGuard').hidden=true;
  $('prefScroll').inert=document.querySelector('.prefHeading').inert=$('sidebar').inert=false;
  updateSettingsStatus();
  intent?.focus?.focus({preventScroll:true});
  return intent;
}
$('exitStay').onclick=stayInSettings;
$('exitDiscard').onclick=()=>{
  const {next,reason}=stayInSettings();
  cancelSettings(reason!=='path');
  next();
};
$('exitSave').onclick=()=>{
  const {next,reason}=stayInSettings();
  saveSettings(()=>{if(!guardSettings(next,reason))next()});
};
function operationBusy(){
  return !!(savingOptions||changingPaths||changingDomain||quickSaving||saving||clearingCache||clearingBackups||
    pendingOrg||pendingLibrary||pendingOverride||Templates.writing);
}
// 嵌入时只隐藏工作区。编辑中的内容要保留在用户看得到的地方。
function canHideWorkspace(){
  if(!$('templateStudio').hidden)return false;
  if($('compatibility').open)return !changingPaths;
  if(operationBusy()||document.querySelector('dialog[open]')||pendingExit)return false;
  if(dirtyEditor()){
    const failure=editorFailure();
    failure.dataset.state='warn';
    failure.textContent='切换页面前，请先保存或取消当前编辑。';
    failure.scrollIntoView({block:'nearest'});
    return false;
  }
  if(settingsDraft&&(dirtySettings()||pathsEdited())){
    updateSettingsStatus('切换页面前，请先保存或取消当前设置。','warn');
    return false;
  }
  saveWorkspace();
  return true;
}
function guardWindowClose(){
  // 版本对话框是模态的，不能在它背后的设置页再要求一次确认。
  if($('compatibility').open)return false;
  if(operationBusy()||$('editExit').open||$('dataDialog').open)return true;
  if($('templateDialog').open)return true;
  if(!$('templateStudio').hidden)return TemplateStudio.guardClose();
  if($('organizer').open)return true;
  if(dirtyEditor()){
    $('editExit').showModal();
    return true;
  }
  if(guardSettings(()=>{if(!TemplateStudio.guardClose()){saveWorkspace();post('closeEditor')}},'close'))return true;
  return TemplateStudio.guardClose();
}
const settingsState=new MutationObserver(syncCaptionSettings);
for(const el of [$('sidebar'),document.body,$('organizer'),$('dataDialog'),$('editExit'),$('templateDialog')])
  settingsState.observe(el,{attributes:true,attributeFilter:['open','inert']});
