// 快捷键限于当前 WebView。操作复用按钮的启用状态和提交检查。
const keyCommands={
  search:['搜索词条或短语','Ctrl+F','#query',()=>{
    if(guardSettings(keyCommands.search[3]))return;
    searchBox.classList.add('keyboardSearch');
    switchPage('browse');$('query').focus();$('query').select();recordView();
  }],
  searchAll:['搜索全部','Ctrl+Shift+F','#everywhere',()=>{
    if(guardSettings(keyCommands.searchAll[3]))return;
    searchBox.classList.add('keyboardSearch');
    $('everywhere').click();
    $('query').select();
  }],
  match:['切换精确匹配','Ctrl+E','#mode button',()=>{
    if(!$('browse').hidden)$('mode').querySelector('[aria-pressed=false]').click();
  }],
  add:['新增词条或短语','Ctrl+N','#add',()=>browseAction('add')],
  edit:['编辑当前词条或短语','F2','#single-edit',()=>{
    if(!$('detail').hidden)browseAction('single-edit');
  }],
  save:['保存当前编辑','Ctrl+S','#apply,#saveOptions',()=>{
    if(settingsDraft)return saveSettings();
    if(editing&&!['delete','restore'].includes(actionOpen))$(addition?.quick?'quickSave':'apply').click();
    else if(!editing&&!$('browse').hidden&&$('quick').contains(document.activeElement))$('quickSave').click();
  }],
  refresh:['刷新词库','F5','#refresh',()=>browseAction('refresh')],
  manage:['词库管理','Ctrl+M','#manage,#toLibrary',manage],
  newLibrary:['新建分库','Ctrl+Shift+N','#newLibrary,#newUserBook',()=>{
    if(!$('library').hidden)$('newUserBook').click();
    else if(!$('libraryTools').hidden&&!$('newLibrary').hidden)browseAction('newLibrary');
  }],
  history:['查看保存记录','Ctrl+H','#history',()=>$('history').click()],
  compare:['词库对比','Ctrl+D','#compare,#toCompare,#compareCurrent',()=>$('compare').click()],
  phrases:['查看全部短语','Ctrl+P','[data-scope=phrase]',()=>{
    if(books.some(b=>b.isPhrase))choose('phrase');
  }],
  back:['后退','Alt+Left','',()=>sideNavigate(-1)],
  forward:['前进','Alt+Right','',()=>sideNavigate(1)],
  settings:['打开或关闭设置','Ctrl+,','#back,#chooseSchemes',()=>settings($('preferences').hidden)]
};
const keyDefaults=Object.fromEntries(Object.entries(keyCommands).map(([id,c])=>[id,c[1]]));
const reservedArrows=new Set(['Ctrl+Left','Ctrl+Right','Ctrl+Shift+Left','Ctrl+Shift+Right']);
const keyArrows={Left:'←',Right:'→'};
let bindings={};
// 文本框用鼠标聚焦时也会匹配 :focus-visible，只在键盘定位时显示外圈。
const searchBox=$('query').closest('.search');
document.addEventListener('pointerdown',()=>searchBox.classList.remove('keyboardSearch'),true);
document.addEventListener('keydown',e=>{
  if(e.key==='Tab')searchBox.classList.add('keyboardSearch');
},true);
// 点击标签边缘时直接聚焦，避免按下时失焦、松开时又聚焦。
searchBox.addEventListener('mousedown',e=>{
  if(e.button!==0||e.target.closest('input,button'))return;
  e.preventDefault();
  $('query').focus();
});
function browseAction(id){
  if(!$('browse').hidden)$(id)?.click();
}
function keyCombo(e){
  if(e.metaKey||e.getModifierState?.('AltGraph'))return '';
  if(e.altKey&&['ArrowLeft','ArrowRight'].includes(e.key))
    return (e.ctrlKey?'Ctrl+':'')+'Alt+'+(e.shiftKey?'Shift+':'')+e.key.slice(5);
  const combo=WtmUI.shortcutCombo(e);
  if(!e.ctrlKey&&!e.altKey&&!/^F(?:[1-9]|1[0-2])$/i.test(e.key))return '';
  return combo;
}
// 同一操作可能有多个入口。工作区只显示已保存的组合，录入中的值留在快捷键页。
function keyText(value){
  return value.split('+').map(key=>keyArrows[key]||key).join('+');
}
function setKeyHint(el,id,label=keyCommands[id][0]){
  const key=bindings[id];
  const keys=el.id==='back'?['Esc']:[];
  if(key)keys.push(key);
  el.title=label+(keys.length?'  ('+keys.map(keyText).join(' / ')+')':'');
  if(keys.length)el.setAttribute('aria-keyshortcuts',keys.map(k=>k==='Esc'?'Escape':
    k.replace('Ctrl+','Control+').replace(/(Left|Right)$/,'Arrow$1')).join(' '));
  else el.removeAttribute('aria-keyshortcuts');
}
function updateKeyHint(id){
  const [title,,selector]=keyCommands[id];
  if(!selector)return;
  for(const el of document.querySelectorAll(selector)){
    if(el.id==='apply'&&['delete','restore'].includes(actionOpen)){
      el.removeAttribute('aria-keyshortcuts');
      el.removeAttribute('title');
      continue;
    }
    setKeyHint(el,id,el.dataset.keyLabel||title);
  }
  if(id==='search'){
    searchBox.title=$('query').title;
    $('hint').textContent=keyText(bindings.search);
    $('hint').hidden=!bindings.search||!!$('query').value;
  }
}
function syncKeyHints(){
  for(const id of Object.keys(bindings))updateKeyHint(id);
  syncCaptionSettings();
}
function keyMessage(message='',error=false,other=''){
  $('keyList').querySelector('.keyConflict')?.classList.remove('keyConflict');
  if(other)$('keyList').querySelector('[data-binding="'+other+'"]').closest('.keyRow').classList.add('keyConflict');
  $('keyHint').classList.toggle('conflict',error);
  $('keyHint').textContent=message||'点击键位后按下新快捷键。Esc 取消录入，Delete 或退格清除绑定。';
}
function paintKey(button){
  const id=button.dataset.binding,value=(settingsDraft?.value.shortcuts||bindings)[id];
  button.classList.remove('listening');
  button.title=keyCommands[id][0]+'，'+(value?keyText(value):'未设置');
  button.setAttribute('aria-label',button.title);
  button.replaceChildren();
  if(value)for(const key of value.split('+'))button.append(node('kbd',keyArrows[key]||key));
  else button.textContent='未设置';
  button.nextElementSibling.disabled=value===keyDefaults[id];
}
function assignKey(button,value,reset=false){
  const id=button.dataset.binding;
  const shortcuts=settingsDraft.value.shortcuts;
  const error=WtmUI.keyError(shortcuts,id,value);
  if(error){
    const other=Object.keys(shortcuts).find(k=>k!==id&&shortcuts[k]===value);
    const advice=reset?'请先修改或清除该项，再恢复默认。':'请换一个快捷键。';
    return keyMessage(other?value+' 已用于「'+keyCommands[other][0]+'」，'+advice:error,true,other);
  }
  if(reservedArrows.has(value))return keyMessage(value+' 已用于常用操作，请换一个组合。',true);
  settingsDraft.patch({shortcuts:{...shortcuts,[id]:value}});
  paintKey(button);
  keyMessage();
}
function initShortcuts(){
  const list=$('keyList');
  list.replaceChildren();
  bindings={};
  const used=new Set();
  for(const id of Object.keys(keyDefaults)){
    const saved=settingsData.shortcuts?.[id];
    if(typeof saved!=='string'||reservedArrows.has(saved)||WtmUI.config.reserved.includes(saved)||used.has(saved))continue;
    if(saved&&!/^(?:Ctrl\+)?(?:Alt\+)?(?:Shift\+)?(?:[A-Z0-9,.]|F(?:[1-9]|1[0-2])|Left|Right)$/.test(saved))continue;
    if(saved&&!/^(Ctrl\+|Alt\+|(?:Shift\+)?F\d)/.test(saved))continue;
    bindings[id]=saved;
    if(saved)used.add(saved);
  }
  for(const [id,key] of Object.entries(keyDefaults)){
    bindings[id]??=used.has(key)?'':key;
  }
  bindings=Object.fromEntries(Object.keys(keyDefaults).map(id=>[id,bindings[id]]));
  function addBinding(group,id){
    const label=keyCommands[id][0],row=node('div',null,'keyRow'),button=node('button'),reset=node('button',null,'icon');
    reset.append(icon('undo'));
    const actions=node('div',null,'keyActions');
    button.dataset.binding=id;
    reset.title='恢复「'+label+'」默认快捷键（'+keyText(keyDefaults[id])+'）';
    reset.setAttribute('aria-label',reset.title);
    actions.append(button,reset);
    row.append(node('span',label),actions);
    group.append(row);
    paintKey(button);
    reset.onclick=()=>assignKey(button,keyDefaults[id],true);
    button.onclick=()=>{
      button.focus({preventScroll:true});
      button.classList.add('listening');
      button.title='按 Esc 取消，Delete 或退格清除绑定';
      button.textContent='请按键……';
      keyMessage('支持 Ctrl 或 Alt 搭配字母、数字、逗号、句号，可加 Shift，也可使用 F1 至 F12。');
    };
    button.onblur=()=>{
      if(button.classList.contains('listening')){paintKey(button);keyMessage()}
    };
    button.onkeydown=e=>{
      if(!button.classList.contains('listening')||e.key==='Tab')return;
      e.preventDefault();e.stopPropagation();
      if(e.repeat||e.isComposing||e.keyCode===229||['Control','Shift','Alt','Meta'].includes(e.key))return;
      if(e.key==='Escape'){paintKey(button);keyMessage();return}
      if(['Delete','Backspace'].includes(e.key)&&!e.ctrlKey&&!e.altKey&&!e.shiftKey&&!e.metaKey)return assignKey(button,'');
      const combo=keyCombo(e);
      if(!combo)return keyMessage('请选择 Ctrl 或 Alt 组合键，或 F1 至 F12。',true);
      assignKey(button,combo);
    };
  }
  for(const [title,symbol,ids] of [
    ['搜索与浏览','search',['search','searchAll','match','refresh']],
    ['词条与短语','pencil',['add','edit','save']],
    ['词库管理','folder',['manage','newLibrary','compare','history']],
    ['页面切换','grid',['phrases','back','forward','settings']]
  ]){
    const group=node('div',null,'keyGroup'),heading=node('h3');
    heading.append(icon(symbol),title);
    group.append(heading);
    for(const id of ids)addBinding(group,id);
    list.append(group);
  }
  keyMessage();
  $('keyReset').onclick=()=>{
    settingsDraft.patch({shortcuts:keyDefaults});
    list.querySelectorAll('[data-binding]').forEach(paintKey);
    keyMessage();
  };
  syncKeyHints();
}
document.addEventListener('keydown',e=>{
  if(organizationBusy()||savingOptions||pendingExit)return;
  if(e.defaultPrevented||e.isComposing||e.keyCode===229||composing||changingPaths||quickSaving||saving||loading)return;
  if(['BrowserBack','BrowserForward'].includes(e.key)){
    e.preventDefault();
    if(!e.repeat)sideNavigate(e.key==='BrowserBack'?-1:1);
    return;
  }
  const key=keyCombo(e);
  if(!key)return;
  const id=Object.keys(bindings).find(id=>bindings[id]===key);
  if(!id||editing&&id!=='save'&&!(addition?.quick&&id==='search'))return;
  if(settingsDraft&&e.target.matches('input,select,textarea,[contenteditable=true]')&&!['save','settings'].includes(id))return;
  e.preventDefault();
  if(!e.repeat)keyCommands[id][3]();
});
post('ready');
