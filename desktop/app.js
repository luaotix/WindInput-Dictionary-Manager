'use strict';
const $=id=>document.getElementById(id);
const icons={
  grid:'M3 3h7v7H3z M14 3h7v7h-7z M3 14h7v7H3z M14 14h7v7h-7z',
  undo:'M9 4l-6 6 6 6M3 10h11q7 0 7 6v3',
  folder:'M3 7q0-2 2-2h5l2 2h7q2 0 2 2v9q0 2-2 2H5q-2 0-2-2z',
  pencil:'m15 5 4 4M4 20l4-1L21 6l-4-4L4 15z',
  grip:'M9 5h.1M15 5h.1M9 12h.1M15 12h.1M9 19h.1M15 19h.1',
  unlock:'M6 10h12a2 2 0 0 1 2 2v8H4v-8a2 2 0 0 1 2-2z M8 10V7a4 4 0 0 1 8 0 M12 14v2',
  lock:'M6 10h12a2 2 0 0 1 2 2v8H4v-8a2 2 0 0 1 2-2z M8 10V7a4 4 0 0 1 8 0v3 M12 14v2',
  compare:'M4 5h13l-3-3 M17 5l-3 3 M20 19H7l3 3 M7 19l3-3 M4 9v7 M20 8v7',
  layers:'M12 3 2 8l10 5 10-5z M2 12l10 5 10-5 M2 16l10 5 10-5',
  user:'M4 5a2 2 0 0 1 2-2h13v18H6a2 2 0 0 1-2-2z M4 19a2 2 0 0 1 2-2h13 M9 8h6 M9 12h4',
  system:'M3 5h5v15H3z M8 3h5v17H8z M14 6l4-1 4 14-4 1z',
  ext:'M4 4h6v6H4z M14 4h6v6h-6z M4 14h6v6H4z M14 17h6m-3-3v6',
  temp:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0 M12 7v5l3 2',
  freq:'M4 20V12 M10 20V4 M16 20V8 M22 20V15',
  shadow:'M4 7h5m4 0h7M4 17h10m4 0h2 M9 4v6h4V4z M14 14v6h4v-6z',
  phrase:'M4 4h16v13H9l-5 4z M8 9h8 M8 13h5',
  gear:'M10 3h4l.6 2.4 2 .9L19 5l2 3.5-1.8 1.7v3.6l1.8 1.7-2 3.5-2.4-1.3-2 .9L14 21h-4l-.6-2.4-2-.9L5 19l-2-3.5 1.8-1.7v-3.6L3 8.5 5 5l2.4 1.3 2-.9z M15.5 12a3.5 3.5 0 1 1-7 0 3.5 3.5 0 1 1 7 0',
  search:'M18 10.5a7.5 7.5 0 1 1-15 0 7.5 7.5 0 1 1 15 0 M16 16l5 5',
  close:'M5 5l14 14M19 5 5 19',left:'M15 5l-7 7 7 7',right:'M9 5l7 7-7 7',
  refresh:'M3 4v6h6 M21 20v-6h-6 M3 10a9 9 0 0 1 17-2 M21 14a9 9 0 0 1-17 2'
};
function icon(name){
  const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
  svg.setAttribute('viewBox','0 0 24 24');
  svg.setAttribute('aria-hidden','true');
  svg.innerHTML='<path fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" d="'+icons[name]+'"/>';
  return svg;
}
document.querySelectorAll('[data-icon]').forEach(el=>el.prepend(icon(el.dataset.icon)));
function node(tag,text,cls){
  const el=document.createElement(tag);
  if(text!=null) el.textContent=text;
  if(cls) el.className=cls;
  return el;
}
const number=n=>n.toLocaleString('zh-CN');
let groups={},folds={};
let books=[],scope='all',page=0,pages=1,size=100,exact=false,ticket=0,detailId=0,timer,loading=true;
let composing=false;
function phraseMode(id=scope){
  return id==='phrase'||isPhraseBranch(id)||!!books[+id]?.isPhrase;
}
function markScope(){
  const active=tempMode()?'temp':scope;
  document.querySelectorAll('[data-scope]').forEach(el=>el.classList.toggle('active',el.dataset.scope===active));
}
function choose(id,keepSlice=false,index=null,position=null){
  if(guardSettings(()=>choose(id,keepSlice,index,position)))return;
  if(index===null&&(id!==scope||$('browse').hidden)&&!keepSlice&&!restoring){
    position=restoreListing(id);
    index=position?.page;
  }
  if(((recordMode(id)||recordMode())&&id!==scope)||tempMode(id)!==tempMode()||phraseMode(id)!==phraseMode()||
    scope==='all'&&id!=='all'&&[...selection.values()].some(r=>books[r.book].isPhrase))resetSelection();
  if(!keepSlice)clearSlice();
  scope=id;
  if(!tempMode())setTempCriteria();
  $('tempFilters').hidden=!tempMode();
  $('allRows').title=tempMode()?'选择本页临时词条':'选择本页可编辑词条';
  $('allRows').setAttribute('aria-label',$('allRows').title);
  $('selectMatches').title=tempMode()?'用当前筛选下的全部临时词条替换已选项':'用当前范围全部可编辑的匹配项替换已选项';
  $('add').hidden=tempMode()||scope==='freq';
  switchPage('browse');
  markScope();
  $('title').textContent=scope==='all'&&domain.label?groups.all+' · '+domain.label:
    otherLabels[scope]||phraseBranches[scope]||groups[scope]||((books[+scope]?.isSystem&&!phraseMode()?(books[+scope].thirdParty?'第三方 · ':'系统 · '):'')+books[+scope]?.name);
  $('title').title=$('title').textContent;
  const phrases=phraseMode();
  updateLibraryTools(phrases);
  $('add').disabled=recordMode()?scope!=='shadow'||!otherBook(scope)?.canManageRecords:tempMode()||!books.some(b=>b.editable && b.isPhrase===phrases);
  $('add').textContent=scope==='shadow'?'＋ 添加调整':phrases?'＋ 新增短语':'＋ 新增词条';
  $('add').dataset.keyLabel=scope==='shadow'?'添加候选调整':keyCommands.add[0];
  updateKeyHint('add');
  updateRecordTools();
  $('everywhere').textContent=phrases?'搜索全部短语':'搜索全部词库';
  $('everywhere').prepend(icon('layers'));
  document.querySelector('[data-sort=word]').textContent=phrases?'短语':'词条';
  document.querySelector('[data-sort=book]').textContent=phrases||scope==='all'?'来源':'所属词库';
  layoutColumns(phrases);
  if(sortState.sort&&!resultColumns.includes(sortState.sort))sortState={sort:'',descending:false};
  paintOrder();
  const queryLabel=scope==='all'?'词条、短语或编码':phrases?'短语或编码':recordMode()?'词条或编码':domain.id==='english'?'英文词条或编码':domain.table?'词条或'+domain.codeLabel:'词条或拼音';
  $('query').placeholder=(phrases||scope==='all'||recordMode()?'搜索':'在当前范围内搜索')+queryLabel;
  $('query').setAttribute('aria-label','搜索'+queryLabel+(recordMode()?'':'，也可搜索备注'));
  $('query').title=recordMode()?'':'也可搜索备注';
  $('everywhere').hidden=scope==='all'||scope==='phrase';
  $('overrideDetails').hidden=!books[+scope]?.hasOverride||!!slice;
  $('compareCurrent').hidden=phrases||!currentDictionary()||!!slice;
  search(index??0,0,position);
}
function navigation(){
  $('groups').replaceChildren();
  const scroll=$('books').scrollTop;
  $('books').replaceChildren();
  function item(id,title,n,symbol){
    const button=node('button');
    button.title=title;
    button.dataset.scope=id;
    button.append(symbol,node('span',title),node('small',number(n)));
    button.onclick=()=>choose(id);
    return button;
  }
  $('groups').append(item('all',groups.all,books.length,icon('layers')));
  const ordered=orderedBooks();
  function branch(parent,group,label,symbol,count,section=false){
    const fold=node('button',null,'fold'),list=node('div'),row=node('div',null,section?'navHeader':'foldRow');
    fold.append(icon('right'));
    fold.setAttribute('aria-label','展开或收起'+label);
    const title=count==null?node('button'):item(group,label,count,symbol);
    if(count==null){
      title.append(symbol,node('span',label));
      title.onclick=()=>fold.click();
    }
    if(group==='system'){
      title.title=groups.system+' · 只读，允许与自管词库重叠';
      title.setAttribute('aria-label',title.title);
    }
    row.append(fold,title);
    if(group==='users'){
      const create=node('button','＋');
      create.id='sideCreate';
      create.title='新建分类';
      create.setAttribute('aria-label',create.title);
      create.onclick=()=>editGroup();
      row.append(create);
    }
    function expand(on){
      folds[group]=on;
      fold.setAttribute('aria-expanded',on);
      if(count==null)title.setAttribute('aria-expanded',on);
      list.hidden=!on;
    }
    fold.onclick=()=>{expand(!folds[group]);prefs.folds[group]=folds[group];persist()};
    if(section)row.dataset.section=group;
    else bindGroup(row,group,title);
    expand(folds[group]);
    parent.append(row,list);
    return list;
  }
  function children(list,subset){
    for(const b of subset){
      const el=item(String(b.id),b.name+(b.enabled===false?' · 停用':''),b.count,icon(b.isSystem||b.locked?'lock':'user'));
      el.title=bookCaption(b);
      bindBook(el,b,el);
      list.append(el);
    }
  }
  const tree=$('books'),users=branch(tree,'users','用户词库',icon('user'),null,true);
  for(const {id,label} of [...prefs.folders,{id:'pending',label:groups.pending}]){
    const subset=ordered.filter(b=>category(b)===id);
    if(id==='pending'&&!subset.length)continue;
    children(branch(users,id,label,folderDot(id),subset.length),subset);
  }
  const system=ordered.filter(b=>category(b)==='system');
  if(system.length)children(branch(tree,'system',groups.system,icon('lock'),system.length,true),system);
  const other=branch(tree,'other','其他',icon('grid'),null,true);
  for(const [id,label] of Object.entries(otherLabels)){
    const book=otherBook(id);
    const button=item(id,label,book?.count??0,icon(id));
    button.title=book&&!book.pendingCreation?bookCaption(book):label+' · 暂无数据文件';
    if(book?.unreadable)button.lastChild.textContent='—';
    if(id==='temp'&&book)bindBook(button,book,button);
    other.append(button);
  }
  const phrases=ordered.filter(b=>b.isPhrase);
  if(phrases.length)phraseTree(branch(tree,'phrase',groups.phrase,icon('phrase'),phrases.length,true),phrases,item);
  updateKeyHint('phrases');
  $('books').scrollTop=scroll;
}
function closeDetail(manual=false){
  const point=manual&&variableRows()?resultAnchor():null;
  detailId++;
  $('detail').hidden=true;
  $('single').replaceChildren();
  $('entryNotes').replaceChildren();
  $('phraseState').replaceChildren();
  $('results').querySelector('.selected')?.classList.remove('selected');
  if(manual===true){
    showCodeNotice();
    if(point){sizeColumns();alignResult(point)}
    recordView();
  }
}
function search(index=0,delay=0,position=null){
  // 聚焦搜索框或取消输入法组字时保留编码，清空或改搜才结束快捷加词。
  if(addition?.quick){
    if(saving||$('query').value===addition.query)return;
    cancelEditor();
  }
  $('notice').hidden=true;
  $('notice').textContent='';
  pendingPosition=position;
  if(tempMode()&&!slice)sessionTempFilters.set(tempSessionKey(),tempCriteria());
  clearTimeout(timer);
  closeDetail();
  const query=$('query').value;
  $('clear').hidden=!query;
  $('hint').hidden=!!query||!$('hint').textContent;
  ++ticket;
  prepareSelection();
  typingSearch=delay>0;
  $('results').inert=true;
  $('codeNotice').hidden=true;
  if(sortState.sort)$('count').textContent='正在排序……';
  $('allRows').disabled=true;
  $('selectMatches').disabled=true;
  if(loading) return;
  $('next').disabled=$('previous').disabled=$('page').disabled=true;
  resetLookup(query);
  timer=setTimeout(()=>{
    post('search',{ticket,scope,query,exact,page:index,marker:position?.marker,...sortState,...searchScope()});
    requestLookup(query);
  },delay);
}
function source(b,info=null){
  const tag=node('span',null,'source');
  const mixed=b.isPhrase&&!phraseMode();
  if(mixed)tag.append(node('small',b.isSystem?'系统短语':'短语','systemBadge'));
  else tag.append(b.isSystem?node('small',b.isPhrase?'只读':b.thirdParty?'第三方':'系统','systemBadge'):folderDot(category(b),b.enabled===false));
  if(mixed&&info?.issue)tag.append(node('small',info.issue,'different'));
  tag.append(node('b',b.name+(!b.isPhrase&&b.enabled===false?' · 停用':'')));
  if(b.locked)tag.prepend(icon('lock'));
  tag.title=groups[category(b)]+' · '+bookCaption(b)+(info?' · '+phraseDescription(b,info):'');
  return tag;
}
// 用排版后的实际行数判断长短，避免字体边界或缩放取整让单行标题出现滚动条。
function fitDetailWord(){
  const word=$('word');
  if(!word.offsetWidth)return;
  const {points,size}=settingsData.font;
  word.classList.remove('scrollWord');
  function lines(px){
    word.style.fontSize=px+'px';
    return Math.round(word.getBoundingClientRect().height/parseFloat(getComputedStyle(word).lineHeight));
  }
  if(lines(points)<=3)return;
  let low=Math.min(points,Math.max(16,size)),high=points;
  const count=lines(low);
  if(count>3){
    word.classList.toggle('scrollWord',count>8);
    return;
  }
  // 只在较长的词条上寻找仍能排进三行的最大字号。
  while(high-low>1){
    const mid=Math.floor((low+high)/2);
    if(lines(mid)<=3)low=mid;
    else high=mid;
  }
  word.style.fontSize=low+'px';
}
let detailWidth=0;
new ResizeObserver(([entry])=>{
  if(entry.contentRect.width===detailWidth)return;
  detailWidth=entry.contentRect.width;
  fitDetailWord();
}).observe($('detail'));
function details(row,button){
  if(button.classList.contains('selected')) return closeDetail(true);
  const point=variableRows()?resultAnchor(false,button.parentElement):null;
  closeDetail();
  button.classList.add('selected');
  showCodeNotice(row);
  const b=rowBook(row);
  $('word').textContent=row.word;
  $('origin').textContent=(b.isSystem?(b.thirdParty?'第三方方案 · 只读 · ':'系统词库 · 只读 · '):'')+b.name+(b.enabled===false?' · 已停用':b.enabled===true?' · 已启用':'')+' · '+b.file+' · 第 '+row.line+' 行';
  $('spelling').replaceChildren(markedCode(row));
  describeCode($('codeDetails'),row.inspection);
  usageDetail(b.group==='temp'||b.group==='freq',row.temp);
  $('adjustmentInfo').hidden=!row.adjustment;
  if(row.adjustment){
    const {action,position,candidateId}=row.adjustment;
    $('weightFact').hidden=true;
    $('adjustmentInfo').textContent=[actionLabel(row),action==='pin'?'第 '+(Number(position)+1)+' 位':'',
      candidateId?'候选 ID '+candidateId:''].filter(Boolean).join(' · ');
  }
  $('weight').textContent=b.group==='temp'?'':row.weight||'—';
  $('other').replaceChildren();
  $('matchLabel').textContent=b.isPhrase?'相同内容':'同词收录';
  $('matches').textContent='查询中……';
  rememberGeometry();
  $('detail').hidden=false;
  if(point){sizeColumns();alignResult(point)}
  singleActions(row,b);
  showEntryNote(row);
  showPeers(row,b);
  $('other').dataset.code=row.code;
  $('phraseInfo').hidden=!row.phrase;
  showPhraseSwitch(row,b);
  if(row.phrase){
    const info=row.phrase;
    $('origin').textContent=b.file+' · '+(b.isSystem?'第 '+row.line+' 项 · 只读':'第 '+row.line+' 行');
    $('phraseInfo').textContent=phraseDescription(b,info,!$('phraseState').hidden);
  }
  fitDetailWord();
  $('word').scrollTop=$('detail').scrollTop=0;
  post('detail',{ticket:detailId,query:row.word,phrases:phraseMode()});
  recordView();
}
function render(result,marks,notes){
  currentRows=result.rows;
  $('results').inert=false;
  $('selectMatches').disabled=false;
  page=result.page;
  pages=Math.max(1,Math.ceil(result.total/size));
  $('count').textContent=number(result.total)+' 条'+(recordMode()?(otherBook(scope)?.canManageRecords?'':' · 只读'):' · '+result.sources+(phraseMode()?' 个文件':scope==='all'?' 个来源':' 个词库'));
  $('pages').textContent=pages;
  $('page').value=page+1;
  $('previous').disabled=!page;
  $('next').disabled=page>=pages-1;
  $('page').disabled=pages===1;
  $('range').textContent=result.total?number(page*size+1)+' – '+number(page*size+result.rows.length)+' / '+number(result.total):'';
  const fragment=document.createDocumentFragment();
  for(const [index,row] of result.rows.entries()){
    const button=node('button',null,'columns');
    const b=rowBook(row);
    const pinned=page*size+index<result.pinned;
    for(const key of resultColumns){
      const cell=key==='book'?source(b,row.phrase):key==='status'?phraseStatus(row.phrase,pinned&&row.inspection):
        key==='code'?codeCell(row,pinned):
        ['uses','lastUsed','idle'].includes(key)?usageCell(key,row.temp):
        key==='action'?node('span',actionLabel(row)):
        key==='position'?node('span',row.adjustment.action==='pin'?Number(row.adjustment.position)+1:'—'):
        node('span',key==='weight'&&b.group==='temp'?'—':row[key]||'—');
      cell.dataset.col=key;
      button.append(cell);
    }
    const note=notes?.[keyOf(row)];
    if(note){
      row.note=note;
      button.append(node('small',note,'entryNote'));
    }
    button.title=row.word+' · '+row.code+' · '+(b.isPhrase?phraseDescription(b,row.phrase):b.name);
    button.onclick=e=>rowClick(e,row,button);
    const line=selectable(button,row,b);
    if(resultColumns.includes('status')&&canSwitchPhrase(row,b)){
      button.querySelector('[data-col=status]').classList.add('withSwitch');
      line.append(phraseSwitch(row,b,false));
    }
    fragment.append(line);
  }
  if(!result.rows.length) fragment.append(node('div',Object.hasOwn(otherLabels,scope)?otherEmpty():
    books.length?(phraseMode()?'当前范围内没有匹配的短语':'当前范围内没有匹配的词条'):'没有读取到词库，请在设置中核对路径。','empty'));
  $('results').replaceChildren(fragment);
  setCodeNotice(result);
  updateSelection();
  $('results').scrollTop=0;
  restoreResults(result,marks);
  focusPhraseSwitch();
  finishNavigation();
}
function warn(text,state='warn'){
  $('warning').dataset.state=state;
  $('warning').hidden=!text;
  $('warning').textContent=text;
}
// 宿主可能在读盘、保存或保留草稿时修改共用短语。合并通知，等当前操作结束再读取。
let pendingPhraseRefresh=false,phraseRefreshTimer;
function schedulePhraseRefresh(){
  if(!pendingPhraseRefresh||phraseRefreshTimer)return;
  phraseRefreshTimer=setTimeout(()=>{
    phraseRefreshTimer=null;
    if(!pendingPhraseRefresh||loading||operationBusy()||organizationBusy()||pendingExit||
      settingsDraft&&(dirtySettings()||pathsEdited())||dirtyEditor())return;
    if(editing)cancelEditor();
    $('refresh').click();
  },0);
}
document.addEventListener('close',schedulePhraseRefresh,true);
bridge.addEventListener('message',({data:m})=>{
  if(m.id)return;
  if(m.templateData!==undefined||m.templateError){Templates.load(m);return}
  if(m.hostPhrasesChanged){
    pendingPhraseRefresh=true;
    return;
  }
  if(m.memoryError){warn(m.memoryError);return}
  if(overrideMessage(m)||compatibilityMessage(m)||libraryActionMessage(m))return;
  const carrySearch=m.moved&&changingDomain&&m.rootKey===rootKey&&!$('browse').hidden
    ?{query:$('query').value,exact}:null;
  if(domainMessage(m))return;
  if(organizationMessage(m))return;
  if(m.navigate)return sideNavigate(m.navigate);
  if(libraryMessage(m)||editorMessage(m))return;
  if(m.toggleSettings) return settings($('preferences').hidden);
  if(m.refreshBusy){
    loading=false;
    $('refresh').disabled=false;
    syncCaptionSettings();
    warn(m.refreshBusy,'error');
    search(page);
    return;
  }
  if(m.error){
    restoring=null;
    $('selectMatches').disabled=false;
    loading=false;
    syncCaptionSettings();
    $('refresh').disabled=false;
    warn(m.error,'error');
    $('count').textContent='读取失败，请刷新重试';
  }
  if(m.books){
    setCodeNotice(null);
    // 详情按钮持有上一份词库的行号，换快照时必须同时作废。
    closeDetail();
    clearTimeout(timer);
    ticket++;
    $('results').replaceChildren();
    currentRows=[];
    $('count').textContent='正在读取词库……';
    resetNavigation();
    const old=books[+scope];
    books=m.books;
    tables=m.tables??[];
    applyOrganization();
    pickedBooks.clear();
    clearSlice();
    report=null;
    const initial=!revision||m.moved;
    revision=m.revision;
    $('add').disabled=!books.some(b=>b.editable);
    resetSelection();
    if(old) scope=String(books.find(b=>b.identity===old.identity)?.id??(old.isPhrase?'phrase':'all'));
    const libraryTop=pendingLibrary&&!$('library').hidden?pageTop('library'):null;
    const libraryChange=!!pendingLibrary;
    finishLibraryAction();
    size=m.size;
    loading=false;
    $('refresh').disabled=false;
    warn(m.warnings.length?m.warnings[0]+(m.warnings.length>1?'，更多信息见设置':''):'');
    $('issues').replaceChildren(...m.warnings.map(w=>node('div',w)));
    const stay=m.staySettings||(!$('preferences').hidden&&!m.moved);
    navigation();
    if(initial)startView(m,carrySearch);
    else if(libraryChange){
      const p=restoreListing(scope);
      choose(scope,false,p?.page||0,p);
    }else choose(scope);
    if(libraryTop!=null){
      manage();
      document.querySelector('.bookTable').scrollTop=libraryTop;
      if(m.status)orgNote(m.status);
    }
    if(stay)switchPage('preferences');
    finishOverride(m);
    // 保存也会自动搜索一次，在它发起后再显示本次结果。
    $('notice').textContent=m.status||'';
    $('notice').hidden=!m.status;
    Templates.afterSave(m);
  }
  if(m.op==='search'&&m.ticket===ticket) render(m.result,m.marks,m.notes);
  if(m.op==='detail'&&m.ticket===detailId){
    $('matches').textContent=m.result.sources+(phraseMode()?' 个文件 · ':' 个来源 · ')+m.result.total+' 条'+(m.result.total>size?'（前 '+size+' 条）':'');
    for(const row of m.result.rows){
      const line=node('div'),note=node('p');
      const key=s=>s.replaceAll(' ','').toLowerCase();
      const same=key(row.code)===key($('other').dataset.code);
      note.append(markedCode(row),node('span',rowMetric(row)));
      if(!same)note.prepend(node('small','异码','different'));
      line.append(source(books[row.book],row.phrase),note);
      $('other').append(line);
    }
  }
});
bridge.addEventListener('message',schedulePhraseRefresh);
$('query').oncompositionstart=()=>composing=true;
$('query').oncompositionend=()=>{composing=false;search(0,130)};
$('query').oninput=()=>{if(!composing)search(0,130)};
$('query').onkeydown=e=>{if(!e.isComposing&&e.key==='Enter')search()};
$('clear').onclick=()=>{$('query').value='';search();$('query').focus()};
$('everywhere').onclick=()=>choose(phraseMode()?'phrase':'all');
$('dismiss').onclick=()=>closeDetail(true);
$('previous').onclick=()=>search(page-1);
$('next').onclick=()=>search(page+1);
$('page').onkeydown=e=>{
  if(!e.isComposing&&e.keyCode!==229&&e.key==='Enter'){
    const n=Number(e.target.value);
    if(Number.isInteger(n)&&n>=1&&n<=pages) search(n-1);
    else e.target.value=page+1;
  }
};
$('page').onblur=()=>$('page').value=page+1;
$('refresh').onclick=()=>{
  if(loading||operationBusy()||editing||organizationBusy())return;
  pendingPhraseRefresh=false;
  loading=true;
  syncCaptionSettings();
  clearTimeout(timer);
  ticket++;
  resetLookup();
  setCodeNotice(null);
  closeDetail();
  $('results').replaceChildren();
  $('count').textContent='正在读取词库……';
  $('refresh').disabled=$('previous').disabled=$('next').disabled=$('page').disabled=true;
  post('refresh');
};
for(const el of $('mode').children) el.onclick=()=>{
  exact=el.dataset.match==='exact';
  for(const button of $('mode').children)button.setAttribute('aria-pressed',button===el);
  search();
};
document.addEventListener('keydown',e=>{
  if(e.defaultPrevented||e.isComposing||e.keyCode===229||composing||loading||$('compatibility').open||changingPaths||organizationBusy())return;
  if(editing){
    if(e.key==='Escape') cancelEditor();
    return;
  }
  if(e.key==='Escape'){
    if(columnDrag)columnDrag.cancel();
    else if(pendingExit)stayInSettings();
    else if(!$('preferences').hidden)settings(false);
    else if(!$('templates').hidden)TemplateStudio.back();
    else if($('browse').hidden)switchPage('browse');
    else if(!$('detail').hidden)closeDetail(true);
    else if($('query').value)$('clear').click();
  }
});
