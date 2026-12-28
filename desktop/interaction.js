// 排序只作用于查询结果。第三次点击回到磁盘顺序。
let sortState={sort:'',descending:false};
const descendingFirst=key=>['weight','uses','lastUsed','idle'].includes(key);
function paintOrder(){
  for(const button of document.querySelectorAll('[data-sort]')){
    const active=button.dataset.sort===sortState.sort;
    const order=active?(sortState.descending?'descending':'ascending'):'none';
    button.parentElement.setAttribute('aria-sort',order);
    button.dataset.order=order;
    const highFirst=descendingFirst(button.dataset.sort);
    const label=button.textContent;
    button.title=active && sortState.descending!==highFirst?'恢复原顺序':
      button.dataset.sort==='status'?(active?'启用优先':'停用优先'):
      '按'+label+((active?!highFirst:highFirst)?'降序':'升序');
    button.title+=' · 拖动或按 Ctrl + 左右方向键调整列顺序';
  }
}
for(const button of document.querySelectorAll('[data-sort]')){
  button.onclick=e=>{
    if(loading||editing||e.detail&&button.dataset.dragged)return;
    const sort=button.dataset.sort,first=descendingFirst(sort);
    if(sortState.sort!==sort)sortState={sort,descending:first};
    else if(sortState.descending===first)sortState.descending=!first;
    else sortState={sort:'',descending:false};
    paintOrder();
    search();
  };
}
paintOrder();

let filteredSelection='',anchor=null,selectionContext='',pendingRange=null;
function prepareSelection(){
  pendingRange=null;
  const criteria=[revision,scope,$('query').value,exact,searchScope()];
  const filtered=tempMode()||recordMode()?JSON.stringify(criteria):'';
  if(filtered!==filteredSelection)resetSelection();
  filteredSelection=filtered;
  const context=JSON.stringify([...criteria,sortState]);
  if(context!==selectionContext)anchor=null;
  selectionContext=context;
}
function setRange(rows,append){
  if(rows.length+(append?selection.size-rows.filter(r=>selection.has(keyOf(r))).length:0)>100000){
    warn('最多选择 10 万条，请缩小选择范围。');updateSelection();return;
  }
  if(!append)selection.clear();
  for(const r of rows)if(editable(r))selection.set(keyOf(r),r);
  updateSelection();
}
function clickSelection(e,row,checkbox=false){
  if(!editable(row)||editing||loading||$('results').inert)return;
  const first=page*size,pos=first+currentRows.indexOf(row);
  pendingRange=null;
  $('selectMatches').disabled=false;
  if(e.shiftKey&&anchor!==null){
    const from=Math.min(anchor,pos),to=Math.max(anchor,pos),append=e.ctrlKey||e.metaKey;
    if(from>=first&&to<first+currentRows.length)setRange(currentRows.slice(from-first,to-first+1).filter(editable),append);
    else{
      pendingRange={append};
      $('selectMatches').disabled=true;
      post('selectRange',{ticket,revision,scope,query:$('query').value,exact,from,to,...sortState,...searchScope()});
      updateSelection();
    }
    return;
  }
  anchor=pos;
  if(checkbox||e.ctrlKey||e.metaKey||e.shiftKey){
    const key=keyOf(row);
    if(selection.has(key))selection.delete(key);
    else if(selection.size<100000)selection.set(key,row);
    else warn('最多选择 10 万条。');
    updateSelection();
  }
}
function rowClick(e,row,button){
  clickSelection(e,row);
  if(!e.shiftKey&&!e.ctrlKey&&!e.metaKey)details(row,button);
}
function receiveRange(m){
  if(!pendingRange||m.ticket!==ticket||editing)return;
  const {append}=pendingRange;
  pendingRange=null;
  $('selectMatches').disabled=false;
  if(m.result.total>m.result.rows.length){warn('最多选择 10 万条，请缩小选择范围。');return}
  setRange(m.result.rows,append);
}

// 只在当前快照中保留浏览轨迹。目录、保存或刷新改变行号时清空。
let trail=[],cursor=-1,restoring=null,typingSearch=false;
function resetNavigation(){
  trail=[];cursor=-1;restoring=null;anchor=null;pendingRange=null;
}
function recordView(typing=false){
  if(restoring||loading||editing||!revision)return;
  const view=document.body.dataset.page||'browse';
  let state={view};
  if(view==='browse'){
    const selected=[...$('results').querySelectorAll('button.columns')].findIndex(el=>el.classList.contains('selected'));
    state={view,scope,query:$('query').value,exact,page,...sortState,
      detail:currentRows[selected]?keyOf(currentRows[selected]):null};
    if(tempMode())state.temp=tempCriteria();
    if(slice)Object.assign(state,{kind:slice.kind,peer:slice.peer,label:$('sliceLabel').textContent,pool:$('pool').value});
  }else if(view==='analysis')Object.assign(state,{subject:+$('subject').value,pool:$('pool').value});
  if(view==='browse')savePosition();
  const key=JSON.stringify(state);
  if(key===trail[cursor]?.key)return;
  const now=Date.now();
  if(typing&&trail[cursor]?.typing&&now-trail[cursor].when<1200)cursor--;
  trail.splice(cursor+1);
  trail.push({state,key,typing,when:now,scroll:view==='browse'?$('results').scrollTop:0,
    point:view==='browse'?resultAnchor():null});
  if(trail.length>80)trail.shift();
  cursor=trail.length-1;
}
let positionFrame=0;
$('results').addEventListener('scroll',()=>{
  if(!restoring&&!$('results').inert&&trail[cursor]?.state.view==='browse'){
    trail[cursor].scroll=$('results').scrollTop;
    if(!positionFrame)positionFrame=requestAnimationFrame(()=>{
      positionFrame=0;
      if(!restoring&&!$('results').inert&&trail[cursor]?.state.view==='browse'){
        trail[cursor].point=resultAnchor();
        savePosition();
      }
    });
  }
},{passive:true});
function finishNavigation(){
  if(restoring){
    const {state,scroll,point}=restoring;
    if(state.view!=='browse'||restoring.waiting)return;
    // 忽略提示会改变行次，返回时按记录定位，避免打开相同位置上的另一条记录。
    const index=state.detail?currentRows.findIndex(row=>keyOf(row)===state.detail):-1;
    if(index>=0)details(currentRows[index],$('results').children[index].querySelector('button'));
    if(point&&$('results').children[point.index])alignResult(point);
    else $('results').scrollTop=scroll;
    restoring=null;
    savePosition();
  }else if(!$('browse').hidden)recordView(typingSearch);
}
function resumeComparison(){
  if(!restoring?.waiting)return;
  const s=restoring.state;
  restoring.waiting=false;
  slice={peer:s.peer,kind:s.kind,comparison};
  $('sliceLabel').textContent=s.label;
  $('slice').hidden=false;
  $('query').value=s.query;
  choose(s.scope,true,s.page);
}
function sideNavigate(direction){
  if(organizationBusy())return;
  if(editing||changingPaths||loading||quickSaving||composing||restoring||!trail[cursor+direction])return;
  if(guardSettings(()=>sideNavigate(direction)))return;
  cursor+=direction;
  restoring=trail[cursor];
  const s=restoring.state;
  if(s.view==='browse'){
    clearSlice();
    setTempCriteria(s.temp);
    exact=s.exact;
    for(const el of $('mode').children)el.setAttribute('aria-pressed',(el.dataset.match==='exact')===exact);
    sortState={sort:s.sort,descending:s.descending};
    paintOrder();
    $('query').value=s.query;
    if(s.kind){
      restoring.waiting=true;
      startCompare(+s.scope,s.pool);
    }else choose(s.scope,false,s.page);
    return;
  }
  if(s.view==='analysis')startCompare(s.subject,s.pool);
  if(s.view==='library')manage();
  if(s.view==='templates')TemplateStudio.open();
  if(s.view==='preferences')settings(true);
  restoring=null;
}
window.addEventListener('mouseup',e=>{
  if(e.button===3||e.button===4){e.preventDefault();sideNavigate(e.button===3?-1:1)}
},true);
window.addEventListener('auxclick',e=>{if(e.button===3||e.button===4)e.preventDefault()},true);

function initSidebar(savedWidth){
  const sidebar=$('sidebar'),grip=$('sidebarGrip');
  let preferred=savedWidth;
  const min=156;
  const max=()=>Math.max(min,Math.min(Math.floor(innerWidth*.42),innerWidth-560));
  function resize(width){
    const limit=max();
    sidebar.style.width=width?Math.max(min,Math.min(width,limit))+'px':'';
    const actual=sidebar.offsetWidth;
    // 从 224px 到最窄宽度连续收紧，拉宽后恢复用户配置。
    sidebar.style.setProperty('--sidebar-tight',Math.max(0,Math.min(1,(224-actual)/(224-min))));
    grip.setAttribute('aria-valuemin',min);
    grip.setAttribute('aria-valuemax',limit);
    grip.setAttribute('aria-valuenow',actual);
  }
  function commit(width){
    resize(width);
    preferred=width?sidebar.offsetWidth:0;
    post('sidebar',{width:preferred});
  }
  resize(preferred);
  // 缩小窗口时仅临时限制侧栏，不覆盖用户拖出的宽度。
  window.addEventListener('resize',()=>resize(preferred));
  grip.onpointerdown=e=>{
    if(!e.isPrimary||e.button!==0)return;
    e.preventDefault();
    const start=e.clientX,base=sidebar.offsetWidth;
    grip.setPointerCapture(e.pointerId);
    grip.classList.add('dragging');
    grip.onpointermove=ev=>{
      if(ev.pointerId===e.pointerId)resize(base+ev.clientX-start);
    };
    grip.onlostpointercapture=()=>{
      grip.onpointermove=null;
      grip.classList.remove('dragging');
      if(sidebar.offsetWidth!==base)commit(sidebar.offsetWidth);
      else resize(preferred);
    };
  };
  grip.ondblclick=()=>commit(0);
  grip.onkeydown=e=>{
    const width={ArrowLeft:sidebar.offsetWidth-8,ArrowRight:sidebar.offsetWidth+8,Home:min,End:max(),Enter:0}[e.key];
    if(width===undefined)return;
    e.preventDefault();
    commit(width);
  };
}
function bindAutoScroll(list){
  let hideTimer;
  function revealScrollbar(){
    list.classList.add('scrolling');
    clearTimeout(hideTimer);
    hideTimer=setTimeout(()=>list.classList.remove('scrolling'),900);
  }
  for(const event of ['scroll','pointerenter','pointermove'])list.addEventListener(event,revealScrollbar,{passive:true});
}
document.querySelectorAll('.autoScroll').forEach(bindAutoScroll);
