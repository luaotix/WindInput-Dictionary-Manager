// 快捷加词和编辑栏共用编码行、查重及保存流程，输入框留在各自的表单里。
function appendOnEnter(e,append){
  if(e.key!=='Enter'||e.isComposing||e.keyCode===229||e.ctrlKey||e.altKey||e.shiftKey||e.metaKey)return;
  e.preventDefault();
  if(!e.repeat)append();
}
$('quickMore').onclick=()=>{
  if(addition?.quick&&!saving)return addition.append();
  if(quickSaving||editing||loading||!hasLookup||$('quick').hidden)return;
  actionOpen='add';
  buildChange=quickChange;
  lock(true,true);
  $('quickCancel').hidden=$('quickRegen').hidden=$('quickExtras').hidden=false;
  bindCodeRows({quick:true,fields:$('quick'),first:$('quickCode'),list:$('quickExtras'),
    more:$('quickMore'),summary:$('quickSummary'),apply:$('quickSave')});
  addition.query=$('query').value;
  initialFields=editorValues();
};
$('quickCancel').onclick=cancelEditor;
$('quickRegen').onclick=()=>autoCode($('query').value.trim(),$('quickCode'),$('quickVariants'));
$('quickCode').onkeydown=e=>appendOnEnter(e,()=>$('quickMore').click());

let addition=null,checkTimer,checkSequence=0;
function stopAdditionCheck(){
  clearTimeout(checkTimer);
  checkSequence++;
}
function resetAddition(){
  stopAdditionCheck();
  addition?.fields.removeEventListener('compositionend',scheduleAdditionCheck);
  if(addition?.quick){
    $('quick').oninput=$('quick').onchange=null;
    $('quickExtras').replaceChildren();
    $('quickCancel').hidden=$('quickRegen').hidden=$('quickExtras').hidden=true;
    $('quickSummary').textContent=$('quickFailure').textContent='';
    $('quickSave').textContent='添加并保存';
    $('quickSave').disabled=!$('quickCode').value.trim();
  }
  addition=null;
  $('fields').oninput=$('fields').onchange=null;
}
function scheduleAdditionCheck(){
  if(!addition||saving)return;
  stopAdditionCheck();
  const {inputs,summary,existing,supplement,quick,apply}=addition,seq=checkSequence;
  const change=buildChange(true);
  const defaultLabel=quick?'添加并保存':'保存';
  if(!quick)apply.textContent=defaultLabel;
  apply.disabled=!change||!change.word.trim()||!change.code.trim();
  if(!quick||apply.disabled){
    summary.textContent='';
    for(const note of addition.fields.querySelectorAll('.codeRow small'))note.textContent='';
  }
  if(!change){
    summary.dataset.issue='error';
    summary.textContent='顺序须为 0 到 2147483647 的整数。';
    return;
  }
  if(!change.word.trim())return;
  const current=()=>seq===checkSequence&&editing&&!saving;
  checkTimer=setTimeout(async()=>{
    if(!current())return;
    try{
      const batch=await send('checkAddition',{change,revision});
      if(!current())return;
      const fields=inputs(),many=fields.length>1||supplement;
      if(supplement){
        existing.replaceChildren('已有编码 · ');
        batch.existing.forEach((code,i)=>{
          if(i)existing.append('、');
          existing.append(markedCode({code,inspection:batch.existingChecks[i]}));
        });
      }
      fields.forEach((input,i)=>{
        if(quick&&!i)return; // 快捷加词首行保留原有出码提示，错误由汇总显示。
        const note=input.nextElementSibling;
        note.textContent=batch.notes[i]==='可新增'&&!many?'':batch.notes[i]??'';
        note.dataset.issue=batch.notes[i]==='请检查'?'error':'';
      });
      const incomplete=batch.notes.length>0&&!fields.some(el=>el.value.trim());
      summary.dataset.issue=batch.error&&!incomplete?'error':'';
      const countText=many&&(!quick||batch.skipped)?
        (batch.skipped?'跳过重复 '+batch.skipped+' 条，':'')+'将新增 '+batch.count+' 条':'';
      summary.textContent=incomplete?'':batch.error||(!batch.count?'目标库已收录所有编码。':countText);
      apply.disabled=!!batch.error||!batch.count;
      apply.textContent=many&&!apply.disabled&&(!quick||batch.count>1)?'保存 '+batch.count+' 条':defaultLabel;
    }catch(error){
      if(!current())return;
      apply.textContent=defaultLabel;
      summary.dataset.issue='error';
      summary.textContent=error.message;
    }
  },100);
}
function setupAddition(supplement){
  const first=$('editCode'),fields=$('fields');
  const more=node('button','＋ 添加编码','link'),list=node('div',null,'extraCodes');
  const summary=node('div',null,'codeSummary'),existing=node('div',null,'existingCodes');
  summary.setAttribute('role','status');
  more.id='addCode';
  more.type='button';
  more.title='添加编码（在编码框中按 Enter）';
  if(supplement)first.previousElementSibling.before(existing);
  const actions=node('div',null,'codeActions');
  actions.append(more,summary);
  if($('templateSelect')){
    const caption=first.previousElementSibling,heading=node('div',null,'tplLine');
    caption.before(heading);heading.append(caption,more);
  }
  first.after(list,actions);
  const coverage=$('addCoverage');
  if(coverage){
    const regen=coverage.previousElementSibling,variants=regen.previousElementSibling;
    const tools=node('div',null,'codeTools');
    regen.title='只重新生成第一个编码';
    tools.append(variants,regen);
    coverage.before(tools);
  }
  bindCodeRows({first,fields,list,more,summary,existing,supplement,apply:$('apply')});
}
function bindCodeRows({first,fields,list,more,summary,existing,supplement,apply,quick=false}){
  const original=buildChange,inputs=()=>[first,...list.querySelectorAll('input')];
  addition={inputs,summary,existing,supplement,apply,quick,fields,append};
  buildChange=preview=>{
    const change=original(preview);
    if(change)change.extraCodes=inputs().slice(1).map(input=>input.value);
    return change;
  };
  let serial=0;
  function wrap(input,extra){
    const row=node('div',null,'codeRow'),note=node('small');
    note.id=input.id+'Note';
    input.setAttribute('aria-describedby',note.id);
    input.onkeydown=e=>appendOnEnter(e,append);
    if(extra)list.append(row);else input.before(row);
    row.append(input,note);
    if(!extra)return;
    const remove=node('button',null,'removeCode');
    remove.type='button';
    remove.title='移除此编码';
    remove.setAttribute('aria-label','移除此编码');
    remove.append(icon('close'));
    remove.onclick=()=>{
      const next=row.nextElementSibling?.firstChild||row.previousElementSibling?.firstChild||first;
      row.remove();
      if(quick&&!list.childElementCount){
        cancelEditor();
        first.focus();
        return;
      }
      next.focus();
      scheduleAdditionCheck();
    };
    row.append(remove);
  }
  function append(){
    const input=node('input',null,'wt-input');
    input.id=(quick?'quickExtra':'extraCode')+(++serial);
    input.setAttribute('aria-label','附加编码 '+serial);
    input.placeholder='输入另一个编码';
    input.autocomplete='off';
    input.spellcheck=false;
    wrap(input,true);
    input.focus();
    if(!quick)more.scrollIntoView({block:'nearest'});
    scheduleAdditionCheck();
  }
  // WebView2 上屏时最后一个 input 仍可能处于组字中，结束后按最终内容重新查重。
  fields.oninput=e=>{if(e.isComposing)stopAdditionCheck();else scheduleAdditionCheck()};
  fields.addEventListener('compositionend',scheduleAdditionCheck);
  fields.onchange=e=>{if(e.target.tagName==='SELECT')scheduleAdditionCheck()};
  if(quick)append();
  else{
    wrap(first,false);
    more.onclick=append;
    if(supplement||$('phraseText'))first.focus();
    scheduleAdditionCheck();
  }
}
