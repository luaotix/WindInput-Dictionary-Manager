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
function choose(id,keepSlice=false,index=null,position=null,keepQuery=false){
  if(guardSettings(()=>choose(id,keepSlice,index,position,keepQuery)))return;
  if(index===null&&(id!==scope||$('browse').hidden)&&!keepSlice&&!restoring&&!slice){
    position=restoreListing(id,keepQuery);
    index=position?.page;
  }
  if(tempMode(id)!==tempMode()||phraseMode(id)!==phraseMode()){
    resetSelection();
    if(!restoring&&!isOpening&&!position&&phraseMode(id)!==phraseMode())$('query').value='';
  }
  if(!keepSlice)clearSlice();
  scope=id;
  if(!tempMode())setTempCriteria();
  $('tempFilters').hidden=!tempMode();
  $('allRows').title=tempMode()?'选择本页临时词条':'选择本页可编辑词条';
  $('allRows').setAttribute('aria-label',$('allRows').title);
  $('selectMatches').title=tempMode()?'用当前筛选下的全部临时词条替换已选项':'用当前范围全部可编辑的匹配项替换已选项';
  $('add').hidden=tempMode();
  switchPage('browse');
  document.querySelectorAll('[data-scope]').forEach(el=>el.classList.toggle('active',el.dataset.scope===scope));
  $('title').textContent=phraseBranches[scope]||groups[scope]||((books[+scope]?.isSystem&&!phraseMode()?(books[+scope].thirdParty?'第三方 · ':'系统 · '):'')+books[+scope]?.name);
  $('title').title=$('title').textContent;
  const phrases=phraseMode();
  updateLibraryTools(phrases);
  $('add').disabled=tempMode()||!books.some(b=>b.editable && b.isPhrase===phrases);
  $('add').textContent=phrases?'＋ 新增短语':'＋ 新增词条';
  $('everywhere').textContent=phrases?'搜索全部短语':'搜索全部'+domain.label+'词库';
  $('everywhere').prepend(icon('layers'));
  document.querySelector('[data-sort=word]').textContent=phrases?'短语':'词条';
  document.querySelector('[data-sort=book]').textContent=phrases?'来源':'所属词库';
  layoutColumns(phrases);
  if(sortState.sort&&!resultColumns.includes(sortState.sort))sortState={sort:'',descending:false};
  paintOrder();
  const queryLabel=phrases?'短语或编码':domain.id==='english'?'英文词条或编码':domain.table?'词条或'+domain.codeLabel:'词条或拼音';
  $('query').placeholder=phrases?'搜索短语或编码':scope==='all'?'搜索'+queryLabel+'，未收录的词可直接添加':'在当前范围内搜索'+queryLabel;
  $('query').setAttribute('aria-label','搜索'+queryLabel);
  $('everywhere').hidden=scope==='all'||scope==='phrase';
  $('overrideDetails').hidden=!books[+scope]?.hasOverride||!!slice;
  $('compareCurrent').hidden=phrases||!books[Number(scope)]||!!slice;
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
  for(const [group,label] of Object.entries(groups)){
    const subset=orderedBooks().filter(b=>group==='all'?!b.isPhrase:category(b)===group);
    if(group==='all')$('groups').append(item(group,label,subset.length,icon('layers')));
    if(group==='all'||(!subset.length&&!customGroup(group)&&group!=='pending'))continue;
    const fold=node('button',null,'fold'),list=node('div'),row=node('div',null,'foldRow');
    fold.append(icon('right'));
    fold.setAttribute('aria-label','展开或收起'+label);
    const system=group==='system';
    const title=item(group,label,subset.length,system?icon('lock'):folderDot(group));
    if(system){
      title.title=groups.system+' · 只读，允许与自管词库重叠';
      title.setAttribute('aria-label',title.title);
    }
    row.append(fold,title);
    function expand(on){
      folds[group]=on;
      fold.setAttribute('aria-expanded',on);
      list.hidden=!on;
    }
    fold.onclick=()=>{expand(!folds[group]);prefs.folds[group]=folds[group];persist()};
    bindGroup(row,group,title);
    expand(folds[group]);
    if(group==='phrase')phraseTree(list,subset,item);
    else for(const b of subset){
      const el=item(String(b.id),b.name+(b.enabled===false?' · 停用':''),b.count,icon(b.isSystem||b.locked?'lock':'user'));
      el.title=bookCaption(b);
      bindBook(el,b,el);
      list.append(el);
    }
    $('books').append(row,list);
  }
  updateKeyHint('phrases');
  $('books').scrollTop=scroll;
}
function closeDetail(manual=false){
  detailId++;
  $('detail').hidden=true;
  $('single').replaceChildren();
  $('results').querySelector('.selected')?.classList.remove('selected');
  if(manual===true)recordView();
}
function search(index=0,delay=0,position=null){
  pendingPosition=position;
  $('clearRestored').hidden=!(position&&($('query').value||exact||slice||tempMode()&&($('maxUses').value||$('minIdle').value)));
  clearTimeout(timer);
  closeDetail();
  const query=$('query').value;
  $('clear').hidden=!query;
  $('hint').hidden=!!query||!$('hint').textContent;
  ++ticket;
  prepareSelection();
  typingSearch=delay>0;
  $('results').inert=true;
  if(sortState.sort)$('count').textContent='正在排序…';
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
function source(b,separateStatus=false){
  const tag=node('span',null,'source');
  tag.append(b.isSystem?node('small',b.isPhrase?'只读':b.thirdParty?'第三方':'系统','systemBadge'):folderDot(category(b),b.enabled===false),node('b',b.name+(!separateStatus&&b.enabled===false?' · 停用':'')));
  if(b.locked)tag.prepend(icon('lock'));
  tag.title=groups[category(b)]+' · '+bookCaption(b);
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
  closeDetail();
  button.classList.add('selected');
  const b=books[row.book];
  $('word').textContent=row.word;
  $('origin').textContent=(b.isSystem?(b.thirdParty?'第三方方案 · 只读 · ':'系统词库 · 只读 · '):'')+b.name+(b.enabled===false?' · 已停用':b.enabled===true?' · 已启用':'')+' · '+b.file+' · 第 '+row.line+' 行';
  $('spelling').textContent=row.code||'—';
  usageDetail(b.group==='temp',row.temp);
  $('weight').textContent=b.group==='temp'?'':row.weight||'—';
  $('other').replaceChildren();
  $('matchLabel').textContent=b.isPhrase?'相同内容':'同词收录';
  $('matches').textContent='查询中…';
  rememberGeometry();
  $('detail').hidden=false;
  singleActions(row,b);
  showPeers(row,b);
  $('other').dataset.code=row.code;
  $('phraseInfo').hidden=!row.phrase;
  if(row.phrase){
    const info=row.phrase;
    $('origin').textContent=b.file+' · '+(b.isSystem?'第 '+row.line+' 项 · 只读':'第 '+row.line+' 行');
    $('phraseInfo').textContent=phraseDescription(b,info);
  }
  fitDetailWord();
  $('word').scrollTop=$('detail').scrollTop=0;
  post('detail',{ticket:detailId,query:row.word,phrases:b.isPhrase});
  recordView();
}
function render(result,marks){
  currentRows=result.rows;
  $('results').inert=false;
  $('selectMatches').disabled=false;
  page=result.page;
  pages=Math.max(1,Math.ceil(result.total/size));
  $('count').textContent=number(result.total)+' 条 · '+result.sources+(phraseMode()?' 个文件':' 个词库');
  $('pages').textContent=pages;
  $('page').value=page+1;
  $('previous').disabled=!page;
  $('next').disabled=page>=pages-1;
  $('page').disabled=pages===1;
  $('range').textContent=result.total?number(page*size+1)+' – '+number(page*size+result.rows.length)+' / '+number(result.total):'';
  const fragment=document.createDocumentFragment();
  for(const row of result.rows){
    const button=node('button',null,'columns');
    const b=books[row.book];
    for(const key of resultColumns){
      const cell=key==='book'?source(b,b.isPhrase):key==='status'?phraseStatus(row.phrase):
        ['uses','lastUsed','idle'].includes(key)?usageCell(key,row.temp):
        node('span',key==='weight'&&b.group==='temp'?'—':row[key]||'—');
      cell.dataset.col=key;
      button.append(cell);
    }
    button.title=row.word+' · '+row.code+' · '+b.name;
    button.onclick=e=>rowClick(e,row,button);
    fragment.append(selectable(button,row,b));
  }
  if(!result.rows.length) fragment.append(node('div',books.length?(phraseMode()?'当前范围内没有匹配的短语':'当前范围内没有匹配的词条'):'没有读取到词库，请在设置中核对路径。','empty'));
  $('results').replaceChildren(fragment);
  updateSelection();
  $('results').scrollTop=0;
  restoreResults(result,marks);
  finishNavigation();
}
function warn(text,state='warn'){
  $('warning').dataset.state=state;
  $('warning').hidden=!text;
  $('warning').textContent=text;
}
bridge.addEventListener('message',({data:m})=>{
  if(m.id)return;
  if(m.memoryError){warn(m.memoryError);return}
  if(overrideMessage(m)||compatibilityMessage(m)||libraryActionMessage(m))return;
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
    // 详情按钮持有上一份词库的行号，换快照时必须同时作废。
    closeDetail();
    clearTimeout(timer);
    ticket++;
    $('results').replaceChildren();
    currentRows=[];
    $('count').textContent='正在读取词库…';
    resetNavigation();
    const old=books[+scope];
    books=m.books;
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
    if(initial)startView(m);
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
  }
  if(m.op==='search'&&m.ticket===ticket) render(m.result,m.marks);
  if(m.op==='detail'&&m.ticket===detailId){
    $('matches').textContent=m.result.sources+(phraseMode()?' 个文件 · ':' 库 · ')+m.result.total+' 条'+(m.result.total>size?'（前 '+size+' 条）':'');
    for(const row of m.result.rows){
      const line=node('div'),note=node('p');
      const key=s=>s.replaceAll(' ','').toLowerCase();
      const same=key(row.code)===key($('other').dataset.code);
      note.append(node('span',row.code),node('span',rowMetric(row)));
      if(!same)note.prepend(node('small','异码','different'));
      line.append(source(books[row.book]),note);
      $('other').append(line);
    }
  }
});
$('query').oncompositionstart=()=>composing=true;
$('query').oncompositionend=()=>{composing=false;search(0,130)};
$('query').oninput=()=>{if(!composing)search(0,130)};
$('query').onkeydown=e=>{if(!e.isComposing&&e.key==='Enter')search()};
$('clear').onclick=()=>{$('query').value='';search();$('query').focus()};
$('everywhere').onclick=()=>choose(phraseMode()?'phrase':'all',false,null,null,true);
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
  loading=true;
  syncCaptionSettings();
  clearTimeout(timer);
  ticket++;
  resetLookup();
  closeDetail();
  $('results').replaceChildren();
  $('count').textContent='正在读取词库…';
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
    else if($('browse').hidden)switchPage('browse');
    else if(!$('detail').hidden)closeDetail(true);
    else if($('query').value)$('clear').click();
  }
});
