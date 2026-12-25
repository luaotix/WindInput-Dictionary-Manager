// 词频和候选调整只在自己的列表中出现，库序号接在实际词库之后。
let tables=[];
const otherLabels={temp:'临时词库',freq:'词频',shadow:'候选调整'};
const recordMode=(id=scope)=>id==='freq'||id==='shadow';
const otherBook=id=>id==='temp'?books.find(b=>b.group==='temp'):tables.find(b=>b.group===id);
const rowBook=row=>books[row.book]??tables[row.book-books.length];
const currentDictionary=()=>scope==='temp'?otherBook('temp'):books[+scope];
function actionLabel(row){
  return row.adjustment.action==='pin'?'置顶':row.code==='*'?'屏蔽整词':'屏蔽此编码';
}
function updateRecordTools(){
  $('recordTools').hidden=!recordMode();
  if(!recordMode())return;
  const b=otherBook(scope);
  $('editRecords').disabled=$('importRecords').disabled=!b?.canManageRecords;
  $('clearRecords').disabled=!b?.canManageRecords||!b.count;
  $('exportRecords').disabled=!b||b.unreadable||b.pendingCreation;
}
$('clearRecords').onclick=()=>openEditor('delete',[],{clear:true});
for(const op of ['editRecords','importRecords','exportRecords']){
  $(op).onclick=async()=>{
    if(loading||editing||!recordMode())return;
    const version=revision,id=scope;
    try{
      const content=await send(op,{scope,revision});
      if(content==null||editing||loading||version!==revision||id!==scope)return;
      if(op==='exportRecords')return warn('已导出到 '+content,'ok');
      openEditor('edit',[],{op,content});
    }catch(error){warn(error.message,'error')}
  };
}
function setupRecordEditor(action,rows,options){
  const b=otherBook(scope),fields=$('fields'),apply=$('apply'),title=$('editTitle');
  const base={target:b.id,rows:rows.map(({book,line})=>({book,line}))};
  const note=text=>fields.append(node('p',text));
  const shadow=scope==='shadow';
  note(domain.label+' · '+b.file+(domain.id==='pinyin'?' · 全拼与双拼共用':''));
  if(action==='delete'){
    const clear=options?.clear,verb=clear?'清空':shadow?'撤销':'删除';
    title.textContent=verb+b.name;
    apply.textContent='确认'+verb;
    note(clear?'将清空全部 '+number(b.count)+' 条'+b.name+'记录，包括当前搜索范围之外的记录。':
      '将'+verb+'选中的 '+number(rows.length)+' 条'+b.name+'记录。');
    note(shadow?'撤销后，对应的置顶或屏蔽规则将失效。':'只删除使用次数和最近使用时间，保留词库中的词条。');
    if(!clear){
      const list=node('div',null,'sample');
      for(const r of rows.slice(0,100))list.append(sampleLine(r,'',' · '+(shadow?actionLabel(r):number(r.temp.uses)+' 次')));
      fields.append(list);
      if(rows.length>100)note('仅展示前 100 条。');
    }
    buildChange=()=>({...base,action:clear?'clearRecords':'deleteRecords'});
    $('abandon').focus();
  }else if(options?.op){
    const importing=options.op==='importRecords';
    title.textContent=importing?'导入'+b.name:'编辑'+b.name+'文件';
    note(importing?'将追加 '+number(options.content.split('\n').length)+' 条记录。相同编码、词条'+(shadow?'和候选 ID':'')+'的记录保留原值。':
      '正在编辑全部记录，保留文件头。各列以制表符分隔，'+(shadow?'依次为编码、词条、操作（pin 或 delete）、位置（从 0 开始）、候选 ID。':'依次为编码、词条、次数、最近使用时间（Unix 秒）。'));
    const body=node('textarea',null,'wt-input');
    body.id='recordBody';
    body.wrap='off';
    body.spellcheck=false;
    body.readOnly=importing;
    body.setAttribute('aria-label',title.textContent);
    body.value=options.content;
    fields.append(body);
    if(importing)apply.textContent='确认导入';
    buildChange=()=>({...base,action:options.op,content:body.value});
    body.focus();
  }else{
    const row=rows[0],info=row?.adjustment;
    title.textContent=(row?'编辑':'添加')+'候选调整';
    const word=field('adjustWord','词条',row?.word??'');
    const original=word.value;
    const mode=field('adjustMode','类型',row?.code==='*'?'all':info?.action??'pin',
      [['pin','置顶'],['delete','屏蔽此编码'],['all','屏蔽整词']]);
    const code=field('adjustCode','编码',row?.code==='*'?'':row?.code??'');
    const position=field('adjustPosition','位置（从 1 开始）',info?.action==='pin'?Number(info.position)+1:1);
    position.type='number';position.min=1;position.max=2147483647;position.required=true;
    const hint=node('p');
    fields.append(hint);
    if(info?.candidateId)note('更改词条或编码后将解除原候选 ID 的限定。');
    function update(){
      const pin=mode.value==='pin',all=mode.value==='all';
      code.hidden=code.labels[0].hidden=all;
      if(all)$('adjustCodeCheck')?.remove();
      position.hidden=position.labels[0].hidden=!pin;
      hint.textContent=all?'编码为 *，在任何输入下都屏蔽这个词。':pin?'位置 1 表示排在第一位。':'仅在指定编码下屏蔽这个词。';
      apply.disabled=!word.value.trim()||!all&&(!code.value.trim()||code.value.trim()==='*')||pin&&!position.validity.valid;
    }
    code.oninput=()=>{
      if(code.value==='*'){mode.value='all';code.value='';mode.focus()}
      update();
    };
    mode.onchange=()=>{update();inspectInput(code)};
    word.oninput=position.oninput=update;
    update();
    inspectInput(code);
    buildChange=()=>apply.disabled?null:{...base,action:row?'editAdjustment':'addAdjustment',
      word:row&&word.value===original?row.word:word.value,code:mode.value==='all'?'*':code.value,mode:mode.value==='pin'?'pin':'delete',
      position:mode.value==='pin'?position.valueAsNumber:0};
    word.focus();
  }
  note('保存前自动备份，可在「保存记录」中恢复。');
}
function otherEmpty(){
  const book=otherBook(scope);
  if(book?.unreadable)return book.file+' 无法读取，请检查文件格式或权限。';
  if(scope==='temp'&&!book)return '当前方案没有可读取的临时词库。';
  if(!book||!book.count)return '当前方案暂无'+otherLabels[scope]+'记录。';
  return '没有匹配的'+otherLabels[scope]+'记录。';
}
// 临时库的筛选和转移目标均只在本窗口内按用户目录、方案区分。
const tempSessionKey=()=>JSON.stringify([rootKey,domain.id]);
const sessionTempFilters=new Map();
function tempMode(id=scope){
  return id==='temp'||books[+id]?.group==='temp';
}
function tempCriteria(){
  const value=id=>$(id).value===''?null:$(id).valueAsNumber;
  return {maxUses:value('maxUses'),minIdle:value('minIdle')};
}
function setTempCriteria(values={}){
  for(const id of ['maxUses','minIdle'])$(id).value=values[id]??'';
  $('resetTemp').disabled=!$('maxUses').value&&!$('minIdle').value;
}
for(const id of ['maxUses','minIdle']){
  $(id).oninput=()=>{
    const input=$(id);
    if(!input.validity.valid){
      input.value=Number.isFinite(input.valueAsNumber)?Math.max(0,Math.min(2147483647,Math.floor(input.valueAsNumber))):'';
    }
    $('resetTemp').disabled=!$('maxUses').value&&!$('minIdle').value;
    search(0,130);
  };
}
$('resetTemp').onclick=()=>{setTempCriteria();search()};
function usageTime(seconds,full=false){
  if(!seconds)return '—';
  const d=new Date(seconds*1000),pad=n=>String(n).padStart(2,'0');
  return d.getFullYear()+'-'+pad(d.getMonth()+1)+'-'+pad(d.getDate())+' '+pad(d.getHours())+':'+pad(d.getMinutes())+(full?':'+pad(d.getSeconds()):'');
}
function usageCell(key,usage){
  if(!usage)return node('span','—');
  if(key==='lastUsed'){
    const time=node('span',usageTime(usage.lastUsed));
    time.title=usageTime(usage.lastUsed,true)+(usage.created===usage.lastUsed?'（按创建时间）':'');
    return time;
  }
  return node('span',number(usage[key]));
}
function usageDetail(temporary,usage){
  $('weightFact').hidden=temporary;
  $('tempCount').hidden=$('tempInfo').hidden=!temporary;
  if(!temporary)return;
  $('useCount').textContent=usage?number(usage.uses):'—';
  const info=$('tempInfo');
  info.replaceChildren();
  if(!usage){info.textContent='无法读取这条记录的使用信息。';return}
  const facts=[['最近使用',usageTime(usage.lastUsed,true)],['闲置时间',number(usage.idle)+' 天']];
  if(usage.created)facts.push(['创建时间',usageTime(usage.created,true)]);
  for(const [label,value] of facts){
    const line=node('div');
    line.append(node('span',label),node('time',value));
    info.append(line);
  }
  if(usage.created===usage.lastUsed)info.append(node('small','未找到更晚的使用记录，按创建时间计算闲置天数。'));
}
function rowMetric(row){
  return books[row.book].group==='temp'?(row.temp?number(row.temp.uses)+' 次':'—'):row.weight||'—';
}
