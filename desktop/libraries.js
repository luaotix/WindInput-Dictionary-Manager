let pendingLibrary=null;
function updateLibraryTools(phrases){
  $('templateOpen').hidden=!phrases;
  const b=books[+scope];
  const ordinary=b?.origin==='sub'||scope==='all'||scope==='pending'||customGroup(scope);
  $('libraryTools').hidden=!phrases&&!ordinary;
  if(!phrases&&!ordinary)return;
  $('newLibrary').hidden=scope==='phraseSystems'||b?.isSystem===true;
  $('manageLibraries').hidden=!phrases&&!books.some(x=>x.origin==='sub');
  $('manageLibraries').lastChild.textContent=b?(b.isSystem?'分组设置':'分库设置'):phrases?'短语管理':'分库管理';
  const selected=$('books').querySelector('button.active');
  if(selected&&selected.getClientRects().length)selected.scrollIntoView({block:'nearest'});
}
function libraryDialog(title,saveLabel,action){
  const body=organizeDialog(title,saveLabel,action);
  if(body)$('organizer').classList.add('libraryDialog');
  return body;
}
function saveLibrary(change,quickSwitch=null){
  if(pendingLibrary||loading||saving)return;
  const current=books[change.target];
  pendingLibrary={change,original:current?.identity,template:$('libraryTemplate')?.value,quickSwitch};
  if(quickSwitch){
    savePosition();
    $('browse').inert=$('sidebar').inert=true;
    quickSwitch.button.setAttribute('aria-busy','true');
  }else{
    $('organizer').inert=true;
    $('organizerError').textContent='正在保存……';
  }
  post('save',{revision,change});
}
$('organizer').addEventListener('cancel',e=>{if(pendingLibrary)e.preventDefault()});
function libraryActionMessage(m){
  if(m.books){
    phraseSchemas=m.phraseSchemas??[];
    activeSchema=m.activeSchema??'';
  }
  if(!pendingLibrary)return false;
  if(m.saveError||m.error){
    if(pendingLibrary.quickSwitch){
      finishPhraseSwitch(false);
      warn(m.saveError||m.error,'error');
    }else{
      $('organizer').inert=false;
      $('organizerError').textContent=m.saveError||m.error;
    }
    pendingLibrary=null;
    return true;
  }
  return false;
}
function finishLibraryAction(){
  if(!pendingLibrary)return;
  if(pendingLibrary.quickSwitch){
    finishPhraseSwitch(true);
    pendingLibrary=null;
    return;
  }
  const {change,original,template}=pendingLibrary;
  pendingLibrary=null;
  $('organizer').inert=false;
  $('organizer').close();
  Templates.librarySaved(change,original,template);
  if(['createBook','renameBook','deleteBook'].includes(change.action)){
    const next=books.find(b=>b.origin==='sub'&&b.name===change.name);
    if(change.action!=='createBook'){
      remapPosition(original,next?.identity);
      const key=tempSessionKey();
      if(tempTargets.get(key)===original){
        if(next)tempTargets.set(key,next.identity);
        else tempTargets.delete(key);
      }
    }
    if(next)folds[category(next)]=true;
    scope=next?String(next.id):'all';
    if(change.action!=='renameBook')$('query').value='';
  }
  if(change.action==='createLibrary'||change.action==='renameLibrary'||change.action==='deleteLibrary'){
    const next=books.find(b=>b.origin==='phraseLib'&&b.phraseSource.id===change.name);
    if(change.action!=='createLibrary')remapPosition(original,next?.identity);
    if(change.action==='renameLibrary'&&next&&prefs.order.includes(original)){
      prefs.order=prefs.order.filter(key=>key!==next.identity).map(key=>key===original?next.identity:key);
    }
    scope=next?String(next.id):'phraseUsers';
    if(change.action!=='renameLibrary')$('query').value='';
    prefs.folds.phrase=folds.phrase=prefs.folds.phraseUsers=true;
    if(original&&(prefs.phraseTarget===original||lastPhraseTarget.get(roots.user)===original)){
      prefs.phraseTarget=next?.identity;
      lastPhraseTarget.set(roots.user,next?.identity);
    }
    persist();
  }
}
function libraryNameDialog(b,phrases=b?.isPhrase??phraseMode()){
  const kind=phrases?'短语':'词库';
  const body=libraryDialog(b?'重命名分库':phrases?'新建用户短语分库':'新建'+domain.label+'分库',b?'重命名':'创建',()=>{
    const name=input.value.trim();
    if(!name||name===b?.name){
      $('organizerError').textContent=name?'请填写新的分库名称。':'请填写分库名称。';
      input.focus();return;
    }
    saveLibrary({action:(b?'rename':'create')+(phrases?'Library':'Book'),target:b?.id,name});
  });
  if(!body)return;
  const input=nameInput(body,'分库名称','libraryName',b?.name??'',phrases?'例如 工作、缩写、写作':'例如 人名、地名、专业术语');
  input.maxLength=80;
  const file=node('p');
  input.oninput=()=>{
    const name=input.value.trim();
    file.textContent=name?name+(phrases?'.phrases.dict.yaml':'.dict.yaml'):'';
    $('organizerError').textContent='';
  };
  input.oninput();
  if(phrases&&!b)Templates.librarySelect(body);
  body.append(file,node('p',b?'将同步修改'+kind+'文件名，保留全部内容和启停设置。':
    phrases?'各输入方案共享短语分库，可在分库设置中指定适用方案。':
    domain.id==='pinyin'?'全拼和双拼共用此分库，默认都启用，可分别停用。':'新分库默认在'+domain.label+'方案中启用。'));
}
function deleteLibraryDialog(b){
  const body=libraryDialog('删除「'+b.name+'」？','删除分库',()=>saveLibrary({action:b.isPhrase?'deleteLibrary':'deleteBook',target:b.id}));
  if(!body)return;
  $('organizerSave').classList.add('danger');
  body.append(node('p',b.file),node('p','将删除此分库中的 '+number(b.count)+' 条'+(b.isPhrase?'短语':'词条')+'及其方案设置。删除前会自动备份，可在「保存记录」中恢复。'));
  $('organizerCancel').focus();
}
$('newLibrary').onclick=()=>libraryNameDialog();
$('newUserBook').onclick=()=>libraryNameDialog(null,false);
$('manageUserBooks').onclick=()=>manageLibrary(books[+scope]?.origin==='sub'?books[+scope]:orderedBooks().find(b=>b.origin==='sub'));
$('manageLibraries').onclick=()=>{
  if(!phraseMode())return $('manageUserBooks').onclick();
  manageLibrary(books[+scope]||books.find(b=>b.isPhrase&&b.isSystem===(scope==='phraseSystems'))||books.find(b=>b.isPhrase));
};
function manageLibrary(b){
  if(!b||guardSettings(()=>manageLibrary(b)))return;
  const phrase=b.isPhrase,source=b.phraseSource;
  const rank=id=>id==='pinyin'?0:id==='shuangpin'?1:2;
  const schemas=phrase?[...phraseSchemas].sort((a,b)=>rank(a.id)-rank(b.id)):
    domain.id==='pinyin'?[{id:'pinyin',name:'全拼'},{id:'shuangpin',name:'双拼'}]:[{id:domain.id,name:domain.label}];
  const initial=phrase?source.offSchemas:b.offSchemas.filter(id=>schemas.some(s=>s.id===id));
  const off=new Set(initial);
  const canEdit=phrase?source.canConfigure:b.editable&&b.canConfigure;
  const body=libraryDialog(phrase?'短语管理':'分库管理','保存',()=>{
    if(template&&!scopeChanged())return Templates.saveDefault(b,template.value);
    saveLibrary({action:phrase?'phraseSettings':'bookSettings',target:b.id,enabled:enable?.checked??true,offSchemas:[...off]});
  });
  if(!body)return;
  const caption=node('label',phrase?'短语库或分组':domain.label+'用户分库'),select=node('select',null,'wt-input');
  select.id=caption.htmlFor='librarySource';
  const items=orderedBooks().filter(x=>phrase?x.isPhrase:x.origin==='sub');
  for(const item of items)select.add(new Option(phrase?(item.isSystem?'系统短语':'用户短语')+' · '+item.name:item.name,item.id));
  select.value=b.id;
  select.onchange=()=>manageLibrary(books[+select.value]);
  const row=node('div',null,'line');
  row.append(select);
  body.append(caption,row);
  const save=$('organizerSave');
  let rename,options,enable;
  if(['phraseLib','sub'].includes(b.origin)&&b.editable&&canEdit){
    rename=node('button','重命名','wt-btn control');
    rename.id='renameLibrary';
    rename.onclick=()=>libraryNameDialog(b);
    row.append(rename);
    $('organizerExtra').hidden=false;
    $('organizerExtra').textContent='删除分库';
    $('organizerExtra').onclick=()=>deleteLibraryDialog(b);
  }
  const layer=phrase?({builtin:'内置分组',user:'用户安装',shadow:'同名覆盖',custom:'用户自定义'})[source.layer]:groups[category(b)];
  const counts=b.isSystem&&b.count!==source.windows?number(source.windows)+' / '+number(b.count)+' 条适用于 Windows':number(b.count)+' 条';
  body.append(node('p',[layer,counts,b.file].filter(Boolean).join(' · ')));
  if(phrase){
    const toggle=node('label',null,'protectToggle');
    enable=node('input');
    enable.type='checkbox';enable.id='phraseSwitch';enable.checked=b.enabled!==false;enable.disabled=!canEdit;
    toggle.append(enable,node('span',b.isSystem?'启用此分组':'启用此短语库'));
    body.append(toggle);
  }
  const heading=node('div',null,'line libraryScopesTitle'),area=node('div',null,'librarySchemas autoScroll');
  bindAutoScroll(area);
  heading.append(node('strong',phrase?'适用方案':'启用方案'));
  if(!phrase){
    options=node('button','分类与保护','wt-btn quiet link');
    options.id='bookOptions';
    options.onclick=()=>bookOptions(b);
    heading.append(options);
  }
  body.append(heading,area);
  const note=node('p');
  const template=phrase&&!b.isSystem?Templates.librarySelect(body,b):null;
  const scopeChanged=()=>!!((phrase&&enable.checked!==b.enabled)||off.size!==initial.length||initial.some(id=>!off.has(id)));
  const changed=()=>{
    const dirty=scopeChanged()||!!template&&template.value!==Templates.defaultId(b);
    save.disabled=!dirty||!canEdit;
    select.disabled=dirty;
    if(rename)rename.disabled=dirty;
    if(options)options.disabled=dirty;
    $('organizerExtra').disabled=dirty;
    area.classList.toggle('paused',phrase&&!enable.checked);
    note.textContent=b.locked?'此分库已设为只读，可在「分类与保护」中解除。':
      !canEdit?'文件只读或无法识别，请先检查文件。':
      !phrase&&schemas.every(s=>off.has(s.id))?(dirty?'保存后将停用此分库，词条仍然保留。':'此分库已停用，勾选方案即可重新启用。'):
      !phrase?'取消勾选即可在对应方案中停用此分库，词条仍然保留。':
      !enable.checked?'已停用，重新启用时会保留下面勾选的方案。':
      !schemas.length?'未识别到清风输入方案。':
      schemas.some(s=>!s.enabled)?'灰色方案已在清风中关闭短语。这里的设置不会切换输入方案。':
      '勾选后在对应方案中可用，不会切换清风当前的输入方案。';
  };
  for(const schema of schemas){
    const label=node('label',null,'protectToggle'),box=node('input');
    const unavailable=phrase&&!schema.enabled;
    box.type='checkbox';box.value=schema.id;box.checked=!off.has(schema.id);
    box.indeterminate=!phrase&&b.enabled==null;
    box.disabled=!canEdit||unavailable;
    label.title=schema.id+(unavailable?' · 该方案未加载短语':'');
    label.append(box,node('span',schema.name));
    if(schema.id===activeSchema)label.append(node('small','当前'));
    else if(unavailable)label.append(node('small','未加载'));
    box.onchange=()=>{if(box.checked)off.delete(schema.id);else off.add(schema.id);changed()};
    area.append(label);
  }
  body.append(note);
  if(enable)enable.onchange=changed;
  if(template)template.onchange=changed;
  changed();
  select.focus();
}
