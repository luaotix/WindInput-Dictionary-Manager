// 启动偏好随设置草稿保存。位置以词库身份索引，不能跨刷新复用临时序号。
const startupDefaults=s=>({mode:['last','all','fixed'].includes(s?.mode)?s.mode:'last',sort:s?.sort!==false,
  domain:s?.domain||'',scope:s?.scope||'all',root:s?.root||''});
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
  // 改动排序时，保留暂时不可用的指定位置，直到明确选取位置或提交。
  settingsDraft.patch(d=>({startup:{...d.startup,...values}}));
}
function paintStartup(s){
  $('keepSort').checked=s.sort;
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
  box.replaceChildren(new Option('正在读取……','all'));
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
    const categories=p.folders.map(f=>[f.id,f.label]);
    if(hasPending(list,p))categories.push(['pending','未分类']);
    group('分类',[...categories,['system','系统词库']]);
    group('其他',Object.entries(otherLabels));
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

let positions=new Map(),renderedMarks=[],pendingPosition=null,activePosition='';
let resumeAnalysis=null,visibleView='',hiddenTop=0;
const scopeName=id=>tempMode(id)?'temp':books[+id]?.identity??id;
const positionKey=()=>slice?'@comparison':scopeName(scope);
function resolveScope(name){
  if(typeof name!=='string')return 'all';
  if(Object.hasOwn(otherLabels,name))return name;
  if(name==='pending'&&!hasPending(books,prefs))return 'all';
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
// 多行正文和短语状态都可能撑高单行。用可见记录相对视口的位置定位，避免累积行高误差。
function resultAnchor(keepDetail=false,preferred=null){
  const pane=$('results'),rows=pane.children;
  if(!pane.clientHeight||!currentRows.length)return null;
  const top=pane.getBoundingClientRect().top;
  const selected=preferred||pane.querySelector('.columns.selected')?.parentElement;
  if(selected){
    const rect=selected.getBoundingClientRect();
    if(keepDetail||rect.bottom>top&&rect.top<top+pane.clientHeight)
      return {index:Array.prototype.indexOf.call(rows,selected),offset:rect.top-top,detail:true};
  }
  let low=0,high=rows.length;
  while(low<high){
    const mid=(low+high)>>1;
    if(rows[mid].getBoundingClientRect().bottom<=top)low=mid+1;
    else high=mid;
  }
  return rows[low]?{index:low,offset:rows[low].getBoundingClientRect().top-top,detail:false}:null;
}
function alignResult(point,restore=false){
  const pane=$('results'),row=point&&pane.children[point.index];
  if(!row||!pane.clientHeight)return;
  const rect=row.getBoundingClientRect();
  // 收起跨越视口的长行时，至少保留这一条。
  const offset=!restore&&point.offset<=-rect.height?0:point.offset;
  pane.scrollTop+=rect.top-pane.getBoundingClientRect().top-offset;
}
function rememberGeometry(){
  const pane=$('results'),point=resultAnchor(true);
  if(point)geometry={...point,scroll:pane.scrollTop,left:pane.scrollLeft};
}
function savePosition(){
  if(!revision||loading||editing||pendingPosition||$('results').inert||$('browse').hidden||activePosition!==positionKey())return;
  rememberGeometry();
  const {index,offset,detail,scroll,left}=geometry||{scroll:0,left:0};
  const entry=currentRows[index];
  const p={...sortState,page,scroll:Math.round(scroll),left:Math.round(left),
    query:$('query').value,exact,...(tempMode()?tempCriteria():{})};
  if(entry&&renderedMarks[index]&&(detail||page||scroll)){
    p.marker={book:rowBook(entry).identity,line:entry.line,mark:renderedMarks[index],detail,
      offset:Math.round(offset)};
  }
  positions.set(activePosition,p);
}
function trimPositions(){
  if(settingsData.startup.sort)return;
  for(const p of positions.values()){
    if(p.sort){
      p.page=p.scroll=p.left=0;delete p.marker;
    }
    p.sort='';p.descending=false;
  }
}
function savedPositions(){
  // 查询条件只用于判断本窗口内的位置是否仍匹配，筛选结果的页码和行号不能用于完整列表。
  const saved={};
  for(const [key,p] of positions){
    if(key==='@comparison')continue;
    const {sort,descending,page,scroll,left,marker}=p;
    saved[key]=p.query||p.maxUses!=null||p.minIdle!=null
      ?{sort,descending}:{sort,descending,page,scroll,left,marker};
  }
  return saved;
}
function workspaceSnapshot(){
  if(!revision||!rootKey||!domain.id||$('compatibility').open)return null;
  savePosition();
  const view=visibleView==='templates'?'browse':visibleView||'browse';
  const memory={view,scope:scopeName(scope),positions:savedPositions(),sidebar:Math.round($('books').scrollTop)};
  if(view==='browse'&&!slice&&$('results').inert&&!pendingPosition&&!loading){
    memory.positions[positionKey()]={...sortState};
  }
  if(view==='analysis'){
    memory.subject=books[$('subject').value]?.identity||'';
    memory.pool=$('pool').value;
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
function restoreListing(id){
  const key=scopeName(id),p=positions.get(key);
  const options=settingsData.startup;
  sortState=options.sort&&p?{sort:p.sort||'',descending:!!p.descending}:{sort:'',descending:false};
  // 空搜索也是明确的选择。切换范围只读取位置，不回填搜索词或匹配方式。
  if(tempMode(id))setTempCriteria(sessionTempFilters.get(tempSessionKey()));
  const query=$('query').value;
  const same=p&&query===(p.query||'')&&(!query||exact===!!p.exact)&&p.sort===sortState.sort&&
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
  if(button&&p.marker)alignResult({index,offset:p.marker.offset},true);
  else pane.scrollTop=p.scroll||0;
  pane.scrollLeft=p.left||0;
  if(button&&p.marker?.detail)details(currentRows[index],button);
}
function startView(m,carrySearch){
  rootKey=m.rootKey;
  activePosition='';
  pendingPosition=resumeAnalysis=null;
  const data=m.resume||{};
  positions=new Map(Object.entries(data.positions||{}).filter(([,p])=>p));
  trimPositions();
  $('query').value=carrySearch?.query??'';
  setMatch(carrySearch?.exact);
  if(carrySearch?.query){
    const p=restoreListing('all');
    choose('all',false,p?.page||0,p);
    return;
  }
  const fixed=m.launchScope!=null;
  const id=resolveScope(fixed?m.launchScope:data.scope);
  const same=!fixed&&scopeName(id)===data.scope;
  const view=same?data.view:'browse';
  if(!fixed)$('books').scrollTop=data.sidebar||0;
  // 从对比或管理返回时可以直接显示浏览页，先让它绑定当前方案。
  const requested=fixed?m.launchScope:data.scope;
  if(requested&&id==='all'&&requested!=='all')positions.delete('all');
  const p=restoreListing(id);
  choose(id,false,p?.page||0,p);
  if(view==='analysis'&&data.subject){
    const subject=books.find(b=>b.identity===data.subject&&!b.isPhrase);
    if(subject){
      resumeAnalysis={top:data.top};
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
