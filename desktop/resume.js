// 启动偏好随设置草稿保存。位置以词库身份索引，不能跨刷新复用临时序号。
const startupDefaults=s=>({mode:['last','all','fixed'].includes(s?.mode)?s.mode:'last',sort:s?.sort!==false,
  filters:s?.filters===true,domain:s?.domain||'',scope:s?.scope||'all',root:s?.root||''});
let rootKey='',locationTicket=0,locationKey='';
const locationId=id=>JSON.stringify([rootKey,id,revision]);
function startupDomains(all,enabled,moved){
  const picker=$('startDomain');
  picker.replaceChildren(...enabled.map(id=>new Option(all.find(d=>d.id===id)?.label||id,id)));
  locationKey='';
  if(settingsDraft&&!moved){
    paintStartup(settingsDraft.value.startup);
    updateSettingsStatus();
  }
}
function validStartup(s){
  if(s.mode!=='fixed')return s;
  if(s.root!==rootKey||![...$('startDomain').options].some(o=>o.value===s.domain))
    return {...s,mode:domain.id?'fixed':'all',domain:domain.id,scope:'all',root:rootKey};
  const box=$('startScope');
  if(locationKey===locationId(s.domain)&&!box.disabled&&![...box.options].some(o=>o.value===s.scope))
    return {...s,scope:'all'};
  return s;
}
function patchStartup(values){
  // 改动排序或筛选时，保留暂时不可用的指定位置，直到明确选取位置或提交。
  settingsDraft.patch(d=>({startup:{...d.startup,...values}}));
}
function paintStartup(s){
  $('keepSort').checked=s.sort;
  $('keepFilters').checked=s.filters;
  $('startMode').value=s.mode;
  $('fixedLocation').hidden=s.mode!=='fixed';
  if(s.mode!=='fixed'){locationTicket++;locationKey='';return}
  const id=s.domain;
  $('startDomain').value=id;
  const key=locationId(id);
  if(key!==locationKey){
    locationKey=key;
    fillLocations(id,++locationTicket);
  }
  $('startScope').value=s.scope;
  if($('startScope').selectedIndex<0)$('startScope').value='all';
}
async function fillLocations(id,token){
  const box=$('startScope');
  box.disabled=true;
  box.replaceChildren(new Option('正在读取…','all'));
  try{
    const result=id===domain.id?{books,options:JSON.stringify(prefs)}:await send('locations',{scope:id});
    if(token!==locationTicket||!settingsDraft)return;
    const p=JSON.parse(result.options),list=result.books;
    normalizeOrganization(p);
    const options=[new Option('全部词库','all')];
    function group(label,items){
      if(!items.length)return;
      const g=node('optgroup');g.label=label;
      for(const [key,text] of items)g.append(new Option(text,key));
      options.push(g);
    }
    group('分类',[...p.folders.map(f=>[f.id,f.label]),['pending','未分类'],['system','系统词库']]);
    if(list.some(b=>b.group==='temp'))options.push(new Option('临时词库','temp'));
    for(const [key,label] of Object.entries(phraseBranches))
      if(list.some(b=>b.isPhrase&&b.isSystem===(key==='phraseSystems')))options.push(new Option(label,key));
    if(list.some(b=>b.isPhrase))options.push(new Option('全部短语','phrase'));
    for(const [label,test] of [['用户词库',b=>!b.isSystem&&!b.isPhrase],['系统词库',b=>b.isSystem&&!b.isPhrase],
      ['用户短语',b=>b.isPhrase&&!b.isSystem],['系统短语',b=>b.isPhrase&&b.isSystem]])
      group(label,list.filter(b=>b.group!=='temp'&&test(b)).map(b=>[b.identity,b.name]));
    box.replaceChildren(...options);
    box.disabled=false;
    const s=settingsDraft.value.startup;
    box.value=id===s.domain&&s.root===rootKey?s.scope:'all';
    updateSettingsStatus();
  }catch(error){
    if(token!==locationTicket)return;
    locationKey='';
    box.replaceChildren(new Option('全部词库','all'));
    updateSettingsStatus('读取启动位置失败，暂用全部词库。'+error.message,'error');
  }
}
$('startMode').onchange=e=>{
  const mode=e.target.value,s=settingsDraft.value.startup;
  patchStartup(mode==='fixed'&&(!s.domain||s.root!==rootKey||![...$('startDomain').options].some(o=>o.value===s.domain))
    ?{mode,domain:domain.id,root:rootKey,scope:scopeName(scope)}:{mode});
};
$('startDomain').onchange=e=>patchStartup({domain:e.target.value,root:rootKey,scope:'all'});
$('startScope').onchange=e=>patchStartup({domain:$('startDomain').value,root:rootKey,scope:e.target.value});
$('keepSort').onchange=e=>patchStartup({sort:e.target.checked});
$('keepFilters').onchange=e=>patchStartup({filters:e.target.checked});

let positions=new Map(),renderedMarks=[],pendingPosition=null,activePosition='';
let resumeAnalysis=null,visibleView='',isOpening=false,hiddenTop=0;
const scopeName=id=>tempMode(id)?'temp':books[+id]?.identity??id;
const positionKey=()=>slice?'@comparison':scopeName(scope);
function resolveScope(name){
  if(typeof name!=='string')return 'all';
  if(name==='temp'&&!books.some(b=>b.group==='temp'))return 'all';
  if(isPhraseBranch(name))return books.some(b=>b.isPhrase&&b.isSystem===(name==='phraseSystems'))?name:'all';
  if(name==='phrase'&&!books.some(b=>b.isPhrase))return 'all';
  if(Object.hasOwn(groups,name))return name;
  return String(books.find(b=>b.identity===name)?.id??'all');
}
function setMatch(value){
  exact=!!value;
  for(const button of $('mode').children)button.setAttribute('aria-pressed',(button.dataset.match==='exact')===exact);
}
let geometry=null;
function rememberGeometry(){
  const pane=$('results'),height=pane.querySelector('.rowWrap')?.getBoundingClientRect().height;
  if(height)geometry={height,scroll:pane.scrollTop,left:pane.scrollLeft};
}
function savePosition(){
  if(!revision||loading||editing||pendingPosition||$('results').inert||$('browse').hidden||activePosition!==positionKey())return;
  const pane=$('results'),row=pane.querySelector('button.selected')?.closest('.rowWrap');
  rememberGeometry();
  const {height,scroll,left}=geometry||{height:1,scroll:0,left:0};
  const index=row?[...pane.children].indexOf(row):Math.floor(scroll/height);
  const entry=currentRows[index];
  const p={...sortState,page,scroll:Math.round(scroll),left:Math.round(left),
    query:$('query').value,exact,...(tempMode()?tempCriteria():{})};
  if(entry&&renderedMarks[index]&&(row||page||scroll)){
    p.marker={book:books[entry.book].identity,line:entry.line,mark:renderedMarks[index],detail:!!row,
      offset:Math.round(index*height-scroll)};
  }
  positions.set(activePosition,p);
}
function trimPositions(){
  const {filters,sort}=settingsData.startup;
  for(const [key,p] of positions){
    if(!filters&&key==='@comparison'){positions.delete(key);continue}
    if(!filters&&(p.query||p.minIdle!=null||p.maxUses!=null)||!sort&&p.sort){
      p.page=p.scroll=p.left=0;delete p.marker;
    }
    if(!filters){p.query='';p.exact=false;p.maxUses=p.minIdle=null}
    if(!sort){p.sort='';p.descending=false}
  }
}
function workspaceSnapshot(){
  if(!revision||!rootKey||!domain.id||$('compatibility').open)return null;
  savePosition();
  const view=visibleView||'browse';
  const memory={view,scope:scopeName(scope),positions:Object.fromEntries(positions),sidebar:Math.round($('books').scrollTop)};
  if(view==='browse'&&$('results').inert&&!pendingPosition&&!loading){
    memory.positions[positionKey()]={...sortState,query:$('query').value,exact,...(tempMode()?tempCriteria():{})};
  }
  if(view==='analysis'||slice){
    memory.subject=books[$('subject').value]?.identity||'';
    memory.pool=$('pool').value;
    if(slice&&view==='browse')Object.assign(memory,{peer:books[slice.peer]?.identity||'',kind:slice.kind,label:$('sliceLabel').textContent});
  }
  if(view==='library'||view==='analysis')memory.top=$(view).hidden?hiddenTop:pageTop(view);
  return {revision,memory};
}
function saveWorkspace(){
  const data=workspaceSnapshot();
  if(data)post('remember',data);
}
function closeSnapshot(){
  if(guardWindowClose())return true;
  return workspaceSnapshot()||false;
}
function pageTop(view){
  return Math.round((view==='library'?document.querySelector('.bookTable'):$('analysis')).scrollTop);
}
function beforePage(name){
  if(name==='preferences'){
    if($('preferences').hidden)hiddenTop=pageTop(visibleView);
    return;
  }
  visibleView=name;
}
function restoreListing(id,keepQuery=false,first=false){
  const key=scopeName(id),p=positions.get(key);
  const options=settingsData.startup;
  sortState=options.sort&&p?{sort:p.sort||'',descending:!!p.descending}:{sort:'',descending:false};
  const include=options.filters&&!keepQuery;
  if(include||first){
    $('query').value=include?p?.query||'':'';
    setMatch(include&&p?.exact);
    setTempCriteria(include&&p?p:{});
  }
  const same=p&&$('query').value===(p.query||'')&&exact===!!p.exact&&p.sort===sortState.sort&&
    (!tempMode(id)||((p.maxUses??null)===tempCriteria().maxUses&&(p.minIdle??null)===tempCriteria().minIdle));
  if(!same)return null;
  return p;
}
function restoreResults(result,marks){
  geometry=null;
  activePosition=positionKey();
  renderedMarks=marks||[];
  const p=pendingPosition;
  pendingPosition=null;
  if(!p)return;
  const pane=$('results'),index=result.located>=0?result.located-page*size:-1;
  const button=index>=0?pane.children[index]?.querySelector('button'):null;
  pane.scrollTop=button?index*button.parentNode.getBoundingClientRect().height-p.marker.offset:p.scroll||0;
  pane.scrollLeft=p.left||0;
  if(button&&p.marker?.detail)details(currentRows[index],button);
}
function startView(m){
  rootKey=m.rootKey;
  activePosition='';
  pendingPosition=resumeAnalysis=null;
  const data=m.resume||{};
  positions=new Map(Object.entries(data.positions||{}).filter(([,p])=>p));
  trimPositions();
  const fixed=m.launchScope!=null;
  const id=resolveScope(fixed?m.launchScope:data.scope);
  const same=!fixed&&scopeName(id)===data.scope;
  const view=same?data.view:'browse';
  if(!fixed)$('books').scrollTop=data.sidebar||0;
  // 从对比或管理返回时可以直接显示浏览页，先让它绑定当前方案。
  const requested=fixed?m.launchScope:data.scope;
  if(requested&&id==='all'&&requested!=='all')positions.delete('all');
  const p=restoreListing(id,false,true);
  isOpening=true;
  try{choose(id,false,p?.page||0,p)}finally{isOpening=false}
  if(!fixed&&data.subject&&(view==='analysis'||same&&data.kind)){
    const subject=books.find(b=>b.identity===data.subject&&!b.isPhrase);
    if(subject){
      const other=data.peer?books.find(b=>b.identity===data.peer)?.id:-1;
      resumeAnalysis={...data,peer:other,kind:other==null?'':data.kind};
      startCompare(subject.id,data.pool);
      return;
    }
  }
  if(view==='library'){
    manage();
    document.querySelector('.bookTable').scrollTop=data.top||0;
  }
}
function finishComparison(){
  const state=resumeAnalysis;
  if(!state)return;
  resumeAnalysis=null;
  $('analysis').scrollTop=state.top||0;
  const p=positions.get('@comparison');
  if(!state.kind||!p||state.pool!==$('pool').value||state.subject!==books[report.source].identity||
    state.peer>=0&&!report.peers.some(r=>r.id===state.peer))return;
  slice={peer:state.peer,kind:state.kind,comparison};
  $('sliceLabel').textContent=state.label;
  $('slice').hidden=false;
  $('query').value=p.query||'';
  setMatch(p.exact);
  setTempCriteria(p);
  sortState={sort:p.sort,descending:p.descending};
  choose(String(report.source),true,p.page,p);
}
function remapPosition(original,next){
  if(!original||next===original)return;
  const p=positions.get(original);
  if(p&&next)positions.set(next,p);
  positions.delete(original);
  for(const value of positions.values())if(value.marker?.book===original){
    if(next)value.marker.book=next;
    else delete value.marker;
  }
  const s=settingsData.startup;
  if(s.root===rootKey&&s.scope===original&&(s.domain===domain.id||original.startsWith('phraseLib/')))s.scope=next||'all';
}
$('clearRestored').onclick=()=>{
  $('query').value='';
  setMatch(false);
  setTempCriteria();
  if(slice)clearSlice();
  choose(scope,false,0);
};
