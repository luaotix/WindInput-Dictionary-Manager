const selection=new Map();
const keyOf=r=>r.book+':'+r.line;
let editing=false,saving=false,revision=0,currentRows=[],buildChange,actionOpen='';
let initialFields={};
function editorValues(){
  return Object.fromEntries([...$('fields').querySelectorAll('input[id],textarea[id],select[id]')].map(el=>[el.id,el.value]));
}
function dirtyEditor(){
  return editing&&['add','edit','weight','move'].includes(actionOpen)&&
    JSON.stringify(editorValues())!==JSON.stringify(initialFields);
}
$('editStay').onclick=()=>$('editExit').close();
$('editDiscard').onclick=()=>{
  $('editExit').close();
  saveWorkspace();
  post('closeEditor');
};
const editable=r=>tempMode()?books[r.book].canManageTemp:books[r.book].editable;
function selectable(button,row,b){
  const line=node('div',null,'rowWrap');
  line.append(button);
  if(editable(row)){
    const check=node('input');
    check.type='checkbox';
    check.setAttribute('aria-label','选择 '+row.word+' · '+b.name);
    check.dataset.row=keyOf(row);
    check.onclick=e=>clickSelection(e,row,true);
    check.title='Ctrl 点选多条，Shift 连选，Ctrl + Shift 追加范围';
    line.append(check);
    if(b.editable)button.ondblclick=e=>{if(!e.ctrlKey&&!e.shiftKey&&!e.metaKey)openEditor('edit',[row])};
  }
  return line;
}
function updateSelection(){
  const inputs=[...$('results').querySelectorAll('input[data-row]')];
  inputs.forEach(el=>el.checked=selection.has(el.dataset.row));
  const count=inputs.filter(el=>el.checked).length;
  $('allRows').disabled=!inputs.length;
  $('allRows').checked=inputs.length>0&&count===inputs.length;
  $('allRows').indeterminate=count>0&&count<inputs.length;
  $('batch').hidden=!selection.size||editing;
  $('weights').hidden=tempMode();
  $('move').textContent=tempMode()?'转移到…':'移动到';
  $('move').hidden=phraseMode()&&!canMovePhrases([...selection.values()]);
  $('selectedCount').textContent='已选 '+number(selection.size)+' 条'+(selection.size>count?'（含其他页或范围）':'');
}
function resetSelection(){
  anchor=null;pendingRange=null;selection.clear();updateSelection();
  if(!$('results').inert)$('selectMatches').disabled=false;
}
$('allRows').onchange=()=>{
  const rows=currentRows.filter(editable);
  if($('allRows').checked)return setRange(rows,true);
  for(const r of rows)selection.delete(keyOf(r));
  updateSelection();
};
$('unselect').onclick=resetSelection;
$('selectMatches').onclick=()=>{
  if(loading||editing)return;
  $('selectMatches').disabled=true;
  post('selectMatches',{ticket,revision,scope,query:$('query').value,exact,...searchScope()});
};
$('weights').onclick=()=>openEditor('weight',[...selection.values()]);
$('move').onclick=()=>openEditor('move',[...selection.values()]);
$('remove').onclick=()=>openEditor('delete',[...selection.values()]);
$('add').onclick=()=>openEditor('add',[]);
let historyTicket=0;
async function requestHistory(){
  const request=++historyTicket,version=revision;
  const current=()=>historyTicket===request&&version===revision&&actionOpen==='restore'&&!saving;
  try{
    const history=await send('history',{revision});
    if(current())showHistory(history);
  }catch(error){
    if(!current())return;
    $('fields').replaceChildren();
    $('failure').textContent=error.message;
  }
}
$('history').onclick=()=>{
  if(loading||editing||guardSettings(()=>$('history').click()))return;
  switchPage('browse');
  openEditor('restore',[]);
  requestHistory();
};
function singleActions(row,b){
  const bar=$('single');
  bar.replaceChildren();
  if(b.origin==='systemPhrase')return systemActions(row,b,bar);
  if(b.hasOverride){
    const inspect=node('button','查看覆盖差异','wt-btn control');
    inspect.onclick=()=>showOverride(b);
    bar.append(inspect);
    return;
  }
  if(!b.editable&&!b.canManageTemp){
    bar.append(node('span',b.locked?'已开启只读保护，可在词库管理中解除。':'此词库只读'));
    return;
  }
  const actions=b.canManageTemp?[['move','转移到…'],['delete','删除']]:[['edit','编辑'],['move','移动'],['delete','删除']];
  for(const [op,title] of actions){
    if(b.isPhrase&&op==='move'&&!canMovePhrases([row]))continue;
    const el=node('button',title,op==='delete'?'danger':'wt-btn control');
    el.id='single-'+op;
    el.onclick=()=>openEditor(op,[row]);
    bar.append(el);
    if(op==='edit')updateKeyHint('edit');
  }
}
function lock(open){
  editing=open;
  for(const el of document.querySelectorAll('aside,header,#tablebox,.heading,#tempFilters,#batch,#lookup,#slice')) el.inert=open;
  $('lookup').hidden=open||!hasLookup;
  $('editor').hidden=!open;
  updateSelection();
}
function cancelEditor(){
  if(saving)return;
  historyTicket++;
  actionOpen='';
  initialFields={};
  buildChange=null;
  readings.delete('editCode');
  lock(false);
  $('fields').replaceChildren();
  $('failure').textContent='';
  $('query').focus();
}
$('cancel').onclick=$('abandon').onclick=cancelEditor;
function field(id,title,value,options){
  const caption=node('label',title),el=node(options?'select':id==='phraseText'?'textarea':'input');
  caption.htmlFor=el.id=id;
  el.className='wt-input';
  if(options)for(const [key,label] of options)el.add(new Option(label,key));
  else { el.autocomplete='off'; el.spellcheck=false; }
  el.value=value;
  $('fields').append(caption,el);
  return el;
}
function targetField(rows,temporary=false){
  const sources=new Set(rows.map(r=>r.book));
  const phrases=phraseMode();
  const preferred=phrases?(lastPhraseTarget.get(roots.user)??prefs.phraseTarget):prefs.target;
  const options=orderedBooks().filter(b=>b.editable&&b.isPhrase===phrases&&!sources.has(b.id)&&(!temporary||['main','sub'].includes(b.origin))).map(b=>[b.id,b.name+(b.enabled===false?'（停用）':'')]);
  if(!options.length){
    $('failure').textContent='没有其他可用的目标词库。';
    $('apply').disabled=true;
  }
  if(temporary){
    const target=field('destination','目标词库','',[['','请选择目标词库'],...options]);
    target.options[0].disabled=true;
    target.required=true;
    $('apply').disabled=true;
    target.onchange=()=>{$('apply').disabled=!target.value};
    return target;
  }
  return field('destination',phrases?'用户短语库':'目标词库',options.find(o=>String(o[0])===scope)?.[0]??options.find(o=>books[o[0]].identity===preferred)?.[0]??options[0]?.[0],options);
}
function describe(rows){
  const groups=new Map();
  for(const r of rows) groups.set(r.book,(groups.get(r.book)||0)+1);
  $('fields').append(node('p','共 '+number(rows.length)+' 条 · '+[...groups].map(([id,n])=>books[id].name+' '+n+' 条').join('、')));
}
async function openEditor(action,rows){
  if(loading||editing)return;
  const sample=rows.slice(0,100);
  if(sample.some(r=>r.word===undefined)){
    const version=revision,identity=ticket;
    try{
      const preview=await send('selectionPreview',{revision,rows:sample.map(({book,line})=>({book,line}))});
      if(loading||editing||revision!==version||ticket!==identity||$('browse').hidden||
        selection.size!==rows.length||rows.some(r=>!selection.has(keyOf(r))))return;
      rows.splice(0,preview.length,...preview);
    }catch(error){warn('无法读取选中项。'+error.message,'error');return}
  }
  const temporary=rows.length>0&&books[rows[0].book].group==='temp';
  if(temporary&&!['move','delete'].includes(action))return;
  pendingRange=null;
  $('selectMatches').disabled=false;
  actionOpen=action;
  buildChange=null;
  closeDetail();
  lock(true);
  $('editor').scrollTop=0;
  $('notice').hidden=true;
  const fields=$('fields'),first=rows[0],apply=$('apply');
  fields.replaceChildren();
  $('failure').textContent='';
  $('failure').dataset.state='error';
  $('editTitle').textContent=({edit:'编辑词条',add:'新增词条',weight:'修改权重',move:'跨库移动',delete:'删除词条',restore:'保存记录'})[action];
  apply.textContent=({delete:'确认删除',move:'保存移动',restore:'恢复到保存前'})[action]||'保存';
  if(temporary){
    $('editTitle').textContent=action==='move'?'转移临时词条':'删除临时词条';
    if(action==='move')apply.textContent='确认转移';
  }
  updateKeyHint('save');
  apply.classList.toggle('danger',action==='delete');
  apply.disabled=false;
  const base={action:temporary?(action==='move'?'transferTemp':'deleteTemp'):action,rows:rows.map(({book,line})=>({book,line}))};
  if(temporary)fields.append(node('p','已选 '+number(rows.length)+' 条临时词条'));
  else if(first)describe(rows);
  if(phraseMode()&&action!=='restore')$('editTitle').textContent=$('editTitle').textContent.replace('词条','短语');
  if(phraseMode()&&(action==='add'||action==='edit')){
    const info=first?.phrase;
    const target=action==='add'?targetField([]):null;
    const code=field('editCode','短语编码',first?.code??$('query').value.trim());
    const word=field('phraseText','短语内容',first?.word??'');
    const weight=field('editWeight','权重（0 至 10000）',first?.weight??(Number(defaultWeight())>=0&&Number(defaultWeight())<=10000?defaultWeight():'1000'));
    const position=field('phrasePosition','顺序',info?.position??0);
    const enabled=field('phraseEnabled','状态',info?.enabled===false?'0':'1',[['1','启用'],['0','停用']]);
    position.type='number';position.min='0';position.max='2147483647';position.required=true;
    if(info?.overrides){
      word.readOnly=code.readOnly=true;
      fields.append(node('p','这是对系统短语的覆盖，仅调整权重、顺序和状态。'));
    }
    const original=word.value;
    buildChange=()=>{
      if(!position.reportValidity())return null;
      return {...base,target:target?Number(target.value):first.book,word:first&&word.value===original?first.word:word.value,code:code.value,weight:weight.value,position:position.valueAsNumber,enabled:enabled.value==='1'};
    };
    (info?.overrides?weight:code).focus();
  }else if(action==='add'||action==='edit'){
    const target=action==='add'?targetField([]):null;
    const word=field('editWord','词条',first?.word??$('query').value.trim());
    const code=field('editCode',domain.codeLabel,first?.code??'');
    const weight=field('editWeight','权重',first?.weight??defaultWeight());
    weight.placeholder='可留空';
    code.placeholder=domain.example?'例如 '+domain.example:'输入方案编码';
    setupPronunciation(word,code,action);
    buildChange=()=>({...base,word:word.value,code:code.value,weight:weight.value,target:target?Number(target.value):-1});
    word.focus();word.select();
  }
  if(action==='move'){
    const target=targetField(rows,temporary);
    if(temporary)target.focus();
    fields.append(node('p',temporary?'转移后从临时词库移除，保留词条、编码和原文件权重。目标库有同词同码时整批取消。':phraseMode()?'短语将从来源库移除，保留权重、顺序和状态。遇到同词同码、分类或系统覆盖记录时，整批取消。':'原词条将从来源库移除。遇到同词同码的记录时，整批取消。'));
    buildChange=()=>target.value?{...base,target:Number(target.value)}:null;
  }
  if(action==='weight'){
    const mode=field('weightMode','调整方式','set',[['set','统一设置'],['add','增加或减少'],['multiply','乘以倍率']]);
    const value=field('weightValue','调整值','');
    const preview=node('div',null,'sample');
    fields.append(preview);
    function show(){
      value.placeholder=({set:'如 5000',add:'如 500 或 -500',multiply:'如 1.5'})[mode.value];
      preview.replaceChildren();
      for(const r of rows.slice(0,20)){
        let v=Number(value.value),n=Number(r.weight);
        const result=mode.value==='set'?v:mode.value==='add'?n+v:n*v;
        const next=!value.value.trim()||!Number.isFinite(result)||(!r.weight&&mode.value!=='set')?'—':Math.sign(result)*Math.round(Math.abs(result));
        preview.append(node('p',r.word+' · '+books[r.book].name+'  '+(r.weight||'—')+' → '+next));
      }
      if(rows.length>20)preview.append(node('p','仅预览前 20 条'));
    }
    mode.onchange=value.oninput=show;
    show();
    value.focus();
    buildChange=()=>({...base,mode:mode.value,weight:value.value});
  }
  if(action==='delete'||action==='move'){
    const list=node('div',null,'sample');
    for(const r of rows.slice(0,100))list.append(node('p',r.word+' · '+r.code+' · '+(temporary?rowMetric(r):books[r.book].name)));
    if(rows.length>100)list.append(node('p','仅预览前 100 条'));
    fields.append(list);
    if(action==='delete'&&rows.some(r=>r.phrase?.overrides))fields.append(node('p','选中项包含系统短语的覆盖记录，删除后可能恢复系统默认设置。'));
    if(action==='delete')buildChange=()=>base;
  }
  if(action==='restore'){
    apply.disabled=true;
    fields.append(node('p','正在读取本机备份…'));
  }
  if(action!=='restore')fields.append(node('p','保存前自动备份涉及的词库。'));
  initialFields=editorValues();
}
function showHistory(history){
  const fields=$('fields');
  fields.replaceChildren();
  $('apply').disabled=true;
  $('failure').textContent='';
  buildChange=null;
  const manage=node('button','清理备份…','wt-btn control');
  manage.id='historyData';
  manage.onclick=()=>showLocalData($('backupId')?.value);
  if(!history.length){fields.append(node('p','还没有保存记录。'),manage);return}
  const pick=field('backupId','选择要撤销的操作',history[0].id,history.map(h=>[h.id,h.title]));
  const files=node('p');
  fields.append(files,node('p','将还原涉及词库的完整文件，并为当前内容再做一份备份。文件有后续改动时会停止恢复。'));
  pick.onchange=()=>{
    const items=history[pick.selectedIndex].files;
    const blocked=items.some(f=>books[f.book]?.locked);
    files.textContent=items.map(f=>{
      const b=books[f.book];
      return f.file+(b?.locked?'（已保护）':'');
    }).join('、');
    $('apply').disabled=blocked;
    $('failure').textContent=blocked?'这次保存涉及只读词库，请先在词库管理中解除保护。':'';
  };
  pick.onchange();
  fields.append(manage);
  buildChange=()=>({action:'restore',backup:pick.value});
}
function busy(on){
  saving=on;
  $('fields').inert=on;
  $('cancel').disabled=$('abandon').disabled=$('apply').disabled=on;
}
$('apply').onclick=()=>{
  if(!editing||saving||!buildChange)return;
  const change=buildChange();
  if(!change)return;
  if(change.action==='add')rememberAdd(change);
  busy(true);
  $('failure').dataset.state='';
  $('failure').textContent='正在保存…';
  post('save',{change,revision});
};
function editorMessage(m){
  if(m.op==='selectRange'||m.op==='selectMatches'){
    if(m.ticket!==ticket)return true;
    if(m.selectionError){
      pendingRange=null;
      $('selectMatches').disabled=false;
      warn(m.selectionError,'error');
      return true;
    }
    for(const [book,line,flag] of m.result.rest)
      m.result.rows.push({book,line,phrase:flag?{category:flag===1,overrides:flag===2}:null});
  }
  if(m.op==='selectRange'){receiveRange(m);return true}
  if(m.op==='selectMatches'){
    $('selectMatches').disabled=false;
    if(editing||m.ticket!==ticket)return true;
    if(m.result.total>m.result.rows.length){
      warn('可编辑的匹配项超过 10 万条，请按词库或关键词缩小范围。');
      return true;
    }
    selection.clear();
    for(const row of m.result.rows)selection.set(keyOf(row),row);
    updateSelection();
    return true;
  }
  if(m.saveError||m.error&&editing){
    busy(false);
    $('failure').dataset.state='error';
    $('failure').textContent=m.saveError||m.error;
    $('failure').scrollIntoView({block:'nearest'});
    return true;
  }
  if(m.books){
    busy(false);
    if(editing)cancelEditor();
    $('notice').textContent=m.status||'';
    $('notice').hidden=!m.status;
  }
  return false;
}

