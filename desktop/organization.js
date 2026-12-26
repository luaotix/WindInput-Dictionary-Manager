// 分类和保护使用文件身份。界面和清风编辑会话使用相同的词库名。
const marks=['teal','blue','purple','orange','rose','cyan'];
const fixedGroups={system:'系统词库',temp:'临时词库',phrase:'短语'};
const pickedBooks=new Set();
const customGroup=id=>prefs.folders.some(f=>f.id===id);
const assignable=b=>['main','sub','localExt'].includes(b.origin);
const copyNote=b=>b.duplicateFiles.length?'已合并 '+b.duplicateFiles.length+' 份相同副本':'';
const bookCaption=b=>[b.name,b.file,b.hasOverride?'用户覆盖生效，内置版本未加载':'',copyNote(b),b.locked?'已设为只读':b.canManageTemp?'可转移、删除':!b.canEdit&&!b.canManageRecords?'只读':'',b.enabled===false?'已停用':''].filter(Boolean).join(' · ');
let pendingOrg=null,orgTimer;
const organizationBusy=()=>!!pendingOrg||!!pendingLibrary||$('organizer').open||$('dataDialog').open||$('editExit').open||$('templateDialog').open||!$('templateStudio').hidden;
function normalizeOrganization(p){
  if(!p.categories||typeof p.categories!=='object'||Array.isArray(p.categories))p.categories={};
  if(!Array.isArray(p.folders)){
    p.folders=[];
    // 旧版把主库固定归入个人，只有实际使用过旧分类时才迁移这套划分。
    if(Object.values(p.categories).some(id=>id==='personal'||id==='imported')){
      p.folders.push({id:'personal',label:'个人词库',color:'teal'},{id:'imported',label:'外来词库',color:'purple'});
      p.categories['main/user.dict.yaml']='personal';
    }
  }
  p.folds??={};p.locked??=[];
  if(!Array.isArray(p.order))p.order=[];
}
function applyOrganization(){
  fixedGroups.system=domain.table?'方案词库':'系统词库';
  groups={all:'全部词库',...Object.fromEntries(prefs.folders.map(f=>[f.id,f.label])),pending:'未分类',...fixedGroups};
  folds=Object.fromEntries([...Object.keys(groups),'users','other'].map(id=>[id,prefs.folds[id]??id!=='system']));
  for(const b of books){
    b.locked=b.group==='user'&&prefs.locked.some(x=>x.toLowerCase()===b.identity.toLowerCase());
    b.editable=b.canEdit&&!b.locked;
  }
  if(!groups[scope]&&!isPhraseBranch(scope)&&!recordMode()&&!books[+scope]||scope==='pending'&&!hasPending(books,prefs))scope='all';
}
function hasPending(list,p){
  return list.some(b=>assignable(b)&&!p.folders.some(f=>f.id===p.categories[b.identity]));
}
function orderedBooks(){
  const rank=new Map(prefs.order.map((key,i)=>[key,i])),ids=Object.keys(groups);
  const position=b=>rank.get(b.identity)??(rank.size+b.id);
  return [...books].sort((a,b)=>ids.indexOf(category(a))-ids.indexOf(category(b))||
    (a.isPhrase&&b.isPhrase?Number(a.isSystem)-Number(b.isSystem):0)||position(a)-position(b));
}
function folderDot(id,off=false){
  const dot=node('i',null,'dot '+(off?'off':id));
  const color=prefs.folders.find(f=>f.id===id)?.color;
  if(!off&&color)dot.style.background=marks.includes(color)?'var(--mark-'+color+')':color;
  return dot;
}
function orgNote(text,state='ok'){
  $('orgStatus').dataset.state=state;
  clearTimeout(orgTimer);
  $('orgStatus').textContent=text;
  $('orgStatus').hidden=false;
  orgTimer=setTimeout(()=>$('orgStatus').hidden=true,3200);
}
function commitOrganization(change,message,orderOnly=false){
  if(pendingOrg||editing||loading||quickSaving||changingPaths)return;
  const next=structuredClone(prefs);
  change(next);
  const ticket=++requestId;
  pendingOrg={ticket,next,message,orderOnly};
  document.body.inert=true;
  post('options',{ticket,revision,options:JSON.stringify(next)});
}
function organizationMessage(m){
  if(!m.organized&&!m.optionsError)return false;
  if(m.optionsError&&!m.ticket){
    if(m.revision!==revision||m.sequence!==preferenceWrite)return true;
    if(m.previous!=null){
      loadBookOptions(m.previous);
      lastPhraseTarget.set(roots.user,prefs.phraseTarget);
      applyOrganization();
      appearance();
      navigation();
      markScope();
      if(settingsDraft)renderListPreview(settingsDraft.value);
    }
    orgNote(m.optionsError,'error');return true;
  }
  if(!pendingOrg||pendingOrg.ticket!==m.ticket)return true;
  document.body.inert=false;
  const {next,message,orderOnly}=pendingOrg;
  pendingOrg=null;
  if(m.optionsError){
    if($('organizer').open)$('organizerError').textContent=m.optionsError;
    else orgNote(m.optionsError,'error');
    return true;
  }
  if($('organizer').open)$('organizer').close();
  const inSettings=!$('preferences').hidden;
  const view=inSettings?previousPage:document.body.dataset.page;
  const top=inSettings?hiddenTop:pageTop(view);
  prefs=next;
  applyOrganization();
  // 只调整短语库显示位置，保留当前详情、滚动位置和跨页勾选。
  if(orderOnly&&!$('results').inert){
    navigation();
    markScope();
    orgNote(message);
    return true;
  }
  resetSelection();pickedBooks.clear();clearSlice();resetNavigation();
  comparison++;report=null;
  navigation();
  choose(scope);
  if(view==='library'){manage();document.querySelector('.bookTable').scrollTop=top}
  if(view==='analysis'){
    resumeAnalysis={top};
    startCompare($('subject').value);
  }
  if(inSettings){settings(true);hiddenTop=top}
  orgNote(message);
  return true;
}
function groupChoices(select,value){
  select.replaceChildren();
  for(const id of [...prefs.folders.map(f=>f.id),'pending'])select.add(new Option(groups[id],id));
  if(value)select.value=value;
}
function moveBooks(p,items,target,before=null){
  const keys=items.map(b=>b.identity);
  for(const {identity:key} of items.filter(assignable)){
    if(target==='pending')delete p.categories[key];else p.categories[key]=target;
  }
  const order=[...new Set([...p.order,...books.map(b=>b.identity)])].filter(id=>!keys.includes(id));
  const index=before?order.indexOf(before.identity):-1;
  order.splice(index<0?order.length:index,0,...keys);
  p.order=order;
  p.folds[target]=true;
}
function changeLock(p,b,locked){
  p.locked=p.locked.filter(key=>key.toLowerCase()!==b.identity.toLowerCase());
  if(locked&&b.canEdit)p.locked.push(b.identity);
}
function organizeDialog(title,saveLabel,action){
  if(pendingOrg||loading||editing||quickSaving||changingPaths)return;
  const dialog=$('organizer'),body=$('organizerBody');
  body.replaceChildren();
  dialog.classList.remove('libraryDialog','overrideDialog');
  $('organizerCancel').hidden=false;
  $('organizerSave').disabled=false;
  $('organizerTitle').textContent=title;
  $('organizerError').textContent='';
  $('organizerExtra').hidden=true;
  $('organizerExtra').disabled=false;
  $('organizerSave').textContent=saveLabel;
  $('organizerSave').classList.toggle('danger',saveLabel==='删除分类');
  $('organizerSave').onclick=action;
  if(!dialog.open)dialog.showModal();
  return body;
}
$('organizerCancel').onclick=()=>$('organizer').close();
$('organizer').onkeydown=e=>{
  e.stopPropagation();
  if(e.key==='Enter'&&!e.isComposing&&e.target.tagName==='INPUT'&&e.target.type==='text'){
    e.preventDefault();$('organizerSave').click();
  }
};
function nameInput(body,label,id,value,placeholder){
  const input=node('input'),caption=node('label',label);
  input.className='wt-input';input.type='text';input.maxLength=48;input.spellcheck=false;input.autocomplete='off';
  input.id=caption.htmlFor=id;
  input.value=value;input.placeholder=placeholder;
  body.append(caption,input);
  input.focus();input.select();
  return input;
}
function editGroup(id){
  if(guardSettings(()=>editGroup(id),'organize'))return;
  const folder=prefs.folders.find(f=>f.id===id);
  let color=folder?.color||marks[prefs.folders.length%marks.length];
  const body=organizeDialog(folder?'编辑分类':'新建分类',folder?'保存':'创建',()=>{
    const label=input.value.trim();
    if(!label||Object.entries(groups).some(([key,name])=>key!==id&&name.toLowerCase()===label.toLowerCase())){
      $('organizerError').textContent=label?'已有同名分类，请换个名称。':'请输入分类名称。';input.focus();return;
    }
    commitOrganization(p=>{
      if(folder)Object.assign(p.folders.find(f=>f.id===id),{label,color});
      else {p.folders.push({id:'g-'+crypto.randomUUID(),label,color});p.folds.users=true}
    },folder?'已更新分类':'已创建「'+label+'」');
  });
  if(!body)return;
  const input=nameInput(body,'分类名称','folderName',folder?.label||'','例如 工作、写作、专业术语');
  const choices=node('div',null,'swatches');
  body.append(node('label','分类颜色'),choices);
  const paint=()=>{for(const el of choices.querySelectorAll('button'))el.setAttribute('aria-pressed',el.dataset.color===color)};
  marks.forEach((mark,i)=>{
    const item=node('button');
    const label=['青绿','蓝色','紫色','橙色','玫红','青色'][i];
    item.setAttribute('aria-label',label);
    item.title=label;item.dataset.color=mark;
    item.style.background='var(--mark-'+mark+')';
    item.onclick=()=>{color=mark;paint()};
    choices.append(item);
  });
  const custom=node('input');custom.type='color';custom.title='自定义颜色';
  custom.setAttribute('aria-label',custom.title);
  custom.value=color.startsWith('#')?color:'#609abd';
  custom.oninput=()=>{color=custom.value;paint()};
  choices.append(custom);paint();
  if(folder){
    $('organizerExtra').hidden=false;
    $('organizerExtra').textContent='删除分类';
    $('organizerExtra').onclick=()=>{
      const confirm=organizeDialog('删除「'+folder.label+'」？','删除分类',()=>commitOrganization(p=>{
        p.folders=p.folders.filter(f=>f.id!==id);
        for(const [key,value] of Object.entries(p.categories))if(value===id)delete p.categories[key];
        delete p.folds[id];p.folds.pending=true;
      },'分类已删除，原有词库已归入未分类'));
      confirm.append(node('p','分类中的 '+books.filter(b=>category(b)===id).length+' 个词库将回到「未分类」。词库文件和只读保护都会保留。'));
      $('organizerCancel').focus();
    };
  }
}
function editBook(b){
  if(b.origin==='sub'||b.isPhrase)return manageLibrary(b);
  bookOptions(b);
}
function bookOptions(b){
  if(guardSettings(()=>bookOptions(b),'organize'))return;
  const body=organizeDialog(b.origin==='sub'?'分类与保护':'词库设置','保存',()=>{
    commitOrganization(p=>{
      if(select&&select.value!==category(b))moveBooks(p,[b],select.value);
      if(b.canEdit)changeLock(p,b,protect.checked);
    },'已保存词库设置');
  });
  if(!body)return;
  body.append(node('p',b.name+' · '+b.file));
  if(b.hasOverride){
    const inspect=node('button','查看覆盖差异','wt-btn control');
    inspect.id='inspectOverride';
    inspect.onclick=()=>showOverride(b);
    body.append(node('p',b.identicalOverride?'两份文件相同。用户目录的副本仍会遮住后续内置更新。':'当前使用用户目录的同名文件。内置版本不参与搜索和统计。'),inspect);
  }
  if(b.duplicateFiles.length){
    body.append(node('p',copyNote(b)+'。仅统计一次，原文件均保留。'));
    const sources=node('p');
    sources.append((b.isSystem&&!b.thirdParty&&!b.hasOverride?'安装目录':'用户目录')+' · '+b.file);
    for(const file of b.duplicateFiles)sources.append(node('br'),file);
    body.append(sources);
  }
  let select;
  if(assignable(b)){
    select=node('select',null,'wt-input');select.id='bookFolder';
    groupChoices(select,category(b));
    const label=node('label','所属分类');label.htmlFor=select.id;
    body.append(label,select);
  }
  const protect=node('input');protect.type='checkbox';protect.id='bookLock';
  protect.checked=!b.editable;protect.disabled=!b.canEdit;
  const caption=node('label',null,'protectToggle');
  caption.append(protect,b.canEdit?'只读保护':'此词库仅供查阅');
  if(b.canManageTemp)body.append(node('p','清风自动学习的词条可在「临时词库」中转移或删除。'));
  else body.append(caption,node('p',b.canEdit?'开启后，WDM 将禁止修改或恢复此词库。':'不支持在 WDM 中写入此文件。'));
  if(!select&&!b.canEdit){
    $('organizerSave').textContent='关闭';
    $('organizerSave').onclick=()=>$('organizer').close();
    $('organizerCancel').hidden=true;
  }
  (select||$('organizerSave')).focus();
}
$('newFolder').onclick=()=>editGroup();
function manageSelection(){
  const total=books.filter(assignable).length;
  $('pickAll').disabled=!total;
  $('pickAll').checked=total>0&&pickedBooks.size===total;
  $('pickAll').indeterminate=pickedBooks.size>0&&pickedBooks.size<total;
  $('assignBar').hidden=!pickedBooks.size;
  $('organizeHelp').hidden=!!pickedBooks.size;
  $('pickedCount').textContent='已选 '+pickedBooks.size+' 个';
  for(const box of $('bookList').querySelectorAll('[data-pick]'))box.checked=pickedBooks.has(+box.dataset.pick);
}
$('pickAll').onchange=()=>{
  pickedBooks.clear();
  if($('pickAll').checked)for(const b of books.filter(assignable))pickedBooks.add(b.id);
  manageSelection();
};
$('clearPicked').onclick=()=>{pickedBooks.clear();manageSelection()};
$('assignBooks').onclick=()=>{
  const items=orderedBooks().filter(b=>pickedBooks.has(b.id)),id=$('assignFolder').value;
  if(items.length)commitOrganization(p=>moveBooks(p,items,id),'已将 '+items.length+' 个词库移入「'+groups[id]+'」');
};
function tool(symbol,title,handler){
  const button=node('button',null,'orgTool');
  button.title=title;button.setAttribute('aria-label',title);
  button.append(icon(symbol));button.onclick=handler;
  return button;
}
function grip(label){
  const handle=node('span',null,'dragGrip');
  handle.append(icon('grip'));handle.title=label;
  return handle;
}
function renderManagement(){
  $('manageUserBooks').hidden=!books.some(b=>b.origin==='sub');
  const dictionaries=orderedBooks().filter(b=>!b.isPhrase);
  $('bookCount').textContent=dictionaries.length+' 个词库 · '+number(dictionaries.reduce((n,b)=>n+b.count,0))+' 条';
  const list=$('bookList');
  list.replaceChildren();
  groupChoices($('assignFolder'));
  for(const [id,label] of Object.entries(groups)){
    if(id==='all'||id==='phrase')continue;
    const subset=dictionaries.filter(b=>category(b)===id);
    if(!subset.length&&!customGroup(id))continue;
    const head=node('div',null,'bookGroup'),handle=grip('拖动调整分类顺序');
    if(prefs.folders.some(f=>f.id===id))head.append(handle);
    head.append(folderDot(id),node('strong',label),node('small',String(subset.length)));
    if(id!=='pending'&&customGroup(id))head.append(tool('pencil','编辑分类 '+label,()=>editGroup(id)));
    bindGroup(head,id,handle);
    if(!subset.length)head.append(node('small','拖入词库或勾选后移入','emptyFolder'));
    list.append(head);
    for(const b of subset){
      const line=node('div',null,'bookLine'),tools=node('div',null,'rowActions');
      const first=node('div',null,'bookInfo'),gripIcon=grip('拖动词库排序或更换分类');
      first.append(gripIcon);
      if(assignable(b)){
        const box=node('input');box.type='checkbox';box.dataset.pick=b.id;
        box.setAttribute('aria-label','选择 '+b.name);
        box.onchange=()=>{if(box.checked)pickedBooks.add(b.id);else pickedBooks.delete(b.id);manageSelection()};
        first.append(box);
      }
      const title=node('button',null,'bookTitle');
      title.append(node('b',b.name),node('small',b.pendingCreation?'首次加词时创建':b.file+(b.duplicateFiles.length?' · '+copyNote(b):'')));
      title.title=bookCaption(b);
      title.onclick=()=>choose(String(b.id));
      first.append(title);
      const kind={main:'用户主库',sub:'用户分库',system:'系统基础',builtIn:'内置扩展',localExt:'用户扩展',temp:'自动学习'}[b.origin];
      const type=node('span',b.thirdParty?'第三方码表':b.hasOverride?'用户覆盖':kind+(b.enabled===false?' · 停用':''));
      const access=node(b.canEdit?'button':'span',null,'access'+(b.locked?' protected':''));
      access.append(icon(b.canManageTemp?'temp':b.editable?'unlock':'lock'),b.canManageTemp?'可整理':b.locked?'已保护':b.editable?'可编辑':'只读');
      if(b.canEdit){
        access.title=b.locked?'解除只读保护':'设为只读，阻止 WDM 写入或恢复此词库';
        access.setAttribute('aria-pressed',b.locked);
        access.onclick=()=>commitOrganization(p=>changeLock(p,b,!b.locked),b.name+(b.locked?' 已解除保护':' 已设为只读'));
      }
      const compare=node('button','对比','link');
      compare.onclick=()=>startCompare(b.id);
      tools.append(tool('pencil','词库设置 · '+b.name,()=>editBook(b)),compare);
      line.append(first,type,node('span',number(b.count)),access,tools);
      bindBook(line,b,gripIcon);
      list.append(line);
    }
  }
  manageSelection();
}

function bindGroup(row,id,handle){
  row.dataset.folder=id;
  if(customGroup(id)){
    row.oncontextmenu=e=>{e.preventDefault();editGroup(id)};
    attachDrag(handle,row,{folder:id});
  }else if(id==='pending')row.oncontextmenu=e=>{e.preventDefault();editGroup()};
}
function bindBook(line,b,handle){
  line.dataset.organizeBook=b.id;
  line.oncontextmenu=e=>{e.preventDefault();editBook(b)};
  attachDrag(handle,line,{book:b});
}
function dropPlan(source,target,after){
  const other=books[target.dataset.organizeBook],folder=other?category(other):target.dataset.folder;
  if(source.folder){
    if(source.folder===folder||!customGroup(folder))return;
    return {mark:other||after?'after':'before',apply:p=>{
      const index=p.folders.findIndex(f=>f.id===source.folder);
      const [item]=p.folders.splice(index,1);
      const dest=p.folders.findIndex(f=>f.id===folder);
      p.folders.splice(dest+(after||other?1:0),0,item);
    }};
  }
  const b=source.book;
  if(!b||b===other||!folder)return;
  if(b.isPhrase&&(!other?.isPhrase||b.isSystem!==other.isSystem))return;
  if(assignable(b)?!(customGroup(folder)||folder==='pending'):folder!==category(b))return;
  const items=orderedBooks().filter(x=>x!==b&&category(x)===folder);
  const before=other?(after?items[items.indexOf(other)+1]:other):null;
  return {mark:other?(after?'after':'before'):'inside',apply:p=>moveBooks(p,[b],folder,before)};
}
// 捕获指针，不向 WebView2 以外拖出文件。只在释放到合法目标时提交。
function attachDrag(handle,line,source){
  handle.classList.add('draggable');
  handle.onpointerdown=e=>{
    if(e.button!==0||organizationBusy()||editing||quickSaving||loading)return;
    const startX=e.clientX,startY=e.clientY;
    let active=false,cancelled=false,marked,plan,frame,x=startX,y=startY;
    const clear=()=>{if(marked)delete marked.dataset.drop;marked=null;plan=null};
    const draw=()=>{
      clear();
      const hit=document.elementFromPoint(x,y);
      const scroller=hit?.closest('#books,.bookTable');
      if(scroller){
        const rect=scroller.getBoundingClientRect();
        if(y<rect.top+28)scroller.scrollTop-=9;
        if(y>rect.bottom-28)scroller.scrollTop+=9;
      }
      const target=hit?.closest('[data-folder],[data-organize-book]');
      if(!target)return;
      const r=target.getBoundingClientRect();
      plan=dropPlan(source,target,y>r.top+r.height/2);
      if(plan){
        marked=target;
        if(source.folder&&target.dataset.organizeBook!=null){
          const id=category(books[target.dataset.organizeBook]);
          marked=scroller?.querySelector('[data-folder="'+CSS.escape(id)+'"]');
          if(!marked){plan=null;return}
        }
        marked.dataset.drop=plan.mark;
      }
    };
    const tick=()=>{draw();frame=requestAnimationFrame(tick)};
    const move=ev=>{
      if(cancelled||ev.pointerId!==e.pointerId)return;
      x=ev.clientX;y=ev.clientY;
      if(active||Math.hypot(x-startX,y-startY)<5)return;
      active=true;
      line.classList.add('dragging');
      document.body.classList.add('sortingBooks');
      if(handle.hasPointerCapture(e.pointerId)===false&&ev.isTrusted)handle.setPointerCapture(e.pointerId);
      tick();
    };
    const suppress=ev=>{ev.preventDefault();ev.stopImmediatePropagation()};
    const stopDrawing=()=>{
      cancelAnimationFrame(frame);
      line.classList.remove('dragging');
      document.body.classList.remove('sortingBooks');
      clear();
    };
    const finish=ev=>{
      if(ev.pointerId!=null&&ev.pointerId!==e.pointerId)return;
      window.removeEventListener('pointermove',move,true);
      window.removeEventListener('pointerup',finish,true);
      window.removeEventListener('pointercancel',finish,true);
      window.removeEventListener('blur',finish);
      window.removeEventListener('keydown',escape,true);
      if(!active)return;
      stopDrawing();
      if(ev.type==='pointerup'){
        window.addEventListener('click',suppress,true);
        setTimeout(()=>window.removeEventListener('click',suppress,true),0);
        if(cancelled)return;
        x=ev.clientX;y=ev.clientY;draw();
        if(plan){
          const apply=plan.apply,commit=()=>commitOrganization(apply,'已更新词库排列',source.book?.isPhrase);
          if(!guardSettings(commit,'organize'))commit();
        }
      }
      clear();
    };
    const escape=ev=>{
      if(ev.key!=='Escape')return;
      ev.stopImmediatePropagation();
      // 松开鼠标时 WebView2 仍会产生 click，继续等到 pointerup 将它拦下。
      cancelled=true;
      stopDrawing();
    };
    window.addEventListener('pointermove',move,true);
    window.addEventListener('pointerup',finish,true);
    window.addEventListener('pointercancel',finish,true);
    window.addEventListener('blur',finish);
    window.addEventListener('keydown',escape,true);
  };
}
