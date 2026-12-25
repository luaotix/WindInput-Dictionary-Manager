// 颜色与占位标记仅用于展示。DOM 文本仍是原始编码，复制和再次编辑都不经过标记替换。
document.addEventListener('copy',event=>{
  if(!event.clipboardData||event.target.closest?.('input,textarea'))return;
  const selection=getSelection();
  if(selection.rangeCount!==1||selection.isCollapsed)return;
  const range=selection.getRangeAt(0),start=range.startContainer;
  const box=(start.nodeType===Node.TEXT_NODE?start.parentElement:start).closest?.('.codeText');
  if(box?.contains(range.endContainer)){
    event.clipboardData.setData('text/plain',range.cloneContents().textContent);
    event.preventDefault();
  }
});
const issueClass=check=>check.error?'codeError':'codeWarning';
const markInfo=m=>m.name+' · '+m.unicode+' · 第 '+m.position+' 个字符\n'+m.reason;
function markedCode({code,inspection}){
  const text=node('span',null,'codeText');
  if(!inspection){text.textContent=code||'—';return text}
  let offset=0;
  for(const m of inspection.marks){
    if(offset<m.start)text.append(code.slice(offset,m.start));
    const end=m.start+m.length;
    const mark=node('i',null,'codeMark '+issueClass(m));
    mark.title=markInfo(m);
    mark.setAttribute('aria-label',mark.title);
    const original=code.slice(m.start,end);
    if(m.token){
      mark.dataset.token=m.token;
      mark.append(node('b',original));
    }else mark.textContent=original;
    text.append(mark);
    offset=end;
  }
  text.append(code.slice(offset)||(!code?'—':''));
  return text;
}
function issueSummary(check){
  if(check.problem)return check.problem;
  const m=check.marks.find(m=>m.error)||check.marks[0];
  const count=check.marks.length>1?' 等 '+check.marks.length+' 处':'';
  return '第 '+m.position+' 个字符为'+m.name+count+'，'+m.reason;
}
function codeCell(row,pinned){
  const cell=node('span');
  cell.append(markedCode(row));
  if(pinned&&row.inspection){
    cell.className='flaggedCode '+issueClass(row.inspection);
    cell.title=issueSummary(row.inspection);
  }
  return cell;
}
function describeCode(box,check){
  box.hidden=!check;
  box.replaceChildren();
  if(!check)return;
  if(check.problem)box.append(node('div',check.problem,'codeError'));
  for(const mark of check.marks)box.append(node('div',markInfo(mark),'markInfo '+issueClass(mark)));
}
function sampleLine(row,prefix='',suffix=''){
  const line=node('p',prefix+row.word+' · ');
  line.append(markedCode(row),suffix);
  return line;
}

// 默认提示第一条。打开其他置顶记录的详情时，操作随当前记录切换。
let firstNotice=null,pinnedCount=0;
function setCodeNotice(result){
  firstNotice=result?.notice;
  pinnedCount=result?.pinned||0;
  showCodeNotice();
}
function showCodeNotice(selected=null){
  const bar=$('codeNotice'),reason=$('codeReason'),repair=$('repairCode'),ignore=$('ignoreCode');
  const row=selected||firstNotice;
  bar.hidden=!row||!!selected&&page*size+currentRows.indexOf(selected)>=pinnedCount;
  if(bar.hidden)return;
  const check=row.inspection,book=rowBook(row);
  const writable=(book.editable&&!row.phrase?.overrides)||(book.group==='shadow'&&book.canManageRecords);
  const suggested=writable&&check.repairable&&!(book.group==='shadow'&&check.cleaned==='*');
  const label=node('span',row.word+' · ');
  label.append(markedCode(row));
  if(suggested)label.append(' → '+check.cleaned);
  else if(!writable)label.append(' · 不支持直接编辑');
  const mark=check.marks.find(m=>m.error)||check.marks[0];
  const hint=check.problem||('第 '+mark.position+' 位是'+mark.name);
  label.title=book.name+' · '+row.word+' · '+issueSummary(check);
  reason.replaceChildren(node('strong',number(pinnedCount)+' 条编码需核对'),label,node('span',hint));
  const current=ticket;
  const ready=()=>current===ticket&&!loading&&!editing&&!saving&&!$('results').inert&&!bar.hidden;
  repair.hidden=!writable;
  repair.title=suggested?'预填修正后的编码，确认保存后生效':'打开编辑栏修正编码';
  repair.onclick=async()=>{
    if(!ready())return;
    await openEditor('edit',[row]);
    const input=$(book.group==='shadow'?'adjustCode':'editCode');
    if(!input||!editing||current!==ticket)return;
    if(suggested){
      input.value=check.cleaned;
      input.dispatchEvent(new Event('input',{bubbles:true}));
    }
    input.focus();
    if(!suggested&&mark)input.setSelectionRange(mark.start,mark.start+mark.length);
  };
  ignore.onclick=async()=>{
    if(!ready()||ignore.disabled)return;
    ignore.disabled=true;
    try{
      await send('ignoreCode',{revision,rows:[{book:row.book,line:row.line}]});
      if(current===ticket&&!loading&&!editing){
        anchor=null;
        search(page);
      }
    }catch(error){if(current===ticket)warn(error.message,'error')}
    finally{ignore.disabled=false}
  };
}

// 快捷输入、补码的附加行和单条编辑共用检查。只接收当前输入的回执。
const codeInputs='#quickCode,#editCode,#adjustCode,.extraCodes input';
function inputBook(input){
  if(input.closest('#quick'))return $('quickBook').value;
  if(input.id==='adjustCode')return otherBook('shadow')?.id;
  return $('destination')?.value??$('editCode')?.dataset.book;
}
async function inspectInput(input){
  if(!input?.isConnected)return;
  const query=input.value,book=inputBook(input),version=revision;
  const boxId=input.id+'Check';
  $(boxId)?.remove();
  input.removeAttribute('aria-invalid');
  if(!query||input.hidden||book==null||book==='')return;
  const current=()=>input.isConnected&&input.value===query&&inputBook(input)===book&&revision===version&&!input.hidden;
  try{
    const check=await send('inspectCode',{revision,book:Number(book),query});
    if(!current()||!check||$(boxId))return;
    const box=node('div',null,'codeCheck '+issueClass(check));
    box.id=boxId;
    box.setAttribute('role','status');
    box.append(markedCode({code:query,inspection:check}),node('div',issueSummary(check)));
    if(check.error)input.setAttribute('aria-invalid','true');
    if(check.cleaned!=null&&!input.readOnly&&!(input.id==='adjustCode'&&check.cleaned==='*')){
      const clean=node('button','清除异常字符','link');
      clean.type='button';
      clean.onclick=()=>{
        if(!current()||saving)return;
        input.value=check.cleaned;
        input.focus();
        input.dispatchEvent(new Event('input',{bubbles:true}));
      };
      const preview=node('div','修正后 · '+check.cleaned,'cleanPreview');
      preview.append(clean);
      box.append(preview);
    }
    if(input.id==='quickCode')$('quickSave').after(box);
    else if(input.closest('.codeRow')){
      const row=input.closest('.codeRow');
      row.insertBefore(box,row.querySelector('.removeCode'));
    }else input.after(box);
  }catch(error){if(current())editorFailure().textContent=error.message}
}
for(const type of ['input','compositionend'])document.addEventListener(type,e=>{
  if(!e.isComposing&&e.target.matches(codeInputs))inspectInput(e.target);
});
document.addEventListener('change',e=>{
  if(e.target.matches('#destination,#quickBook')){
    const form=e.target.closest('#quick,#fields');
    form?.querySelectorAll(codeInputs).forEach(inspectInput);
  }
});

// 目标切换后只检查实际移动的行。服务器在同一次事务中按原行重新计算修正并查重。
function prepareMove(moving,list,action,target,label){
  const checkFor=r=>r.inspection||r.moveCheck;
  const apply=$('apply'),issues=moving.filter(checkFor);
  const invalid=issues.filter(r=>checkFor(r).error);
  const blocked=invalid.some(r=>!checkFor(r).repairable);
  const optional=issues.some(r=>!checkFor(r).error&&checkFor(r).repairable);
  const verb=action==='transferTemp'?'转移':'移动';
  const include=node('input');
  include.type='checkbox';
  if(issues.length){
    const preview=node('div',null,'moveChecks');
    preview.append(node('strong',invalid.length?'有 '+invalid.length+' 条编码不符合要求':'有 '+issues.length+' 条编码含可疑字符',
      invalid.length?'codeError':'codeWarning'));
    const sample=[];
    for(const r of issues){
      if(r.inspection)sample.push(r);
      if(sample.length===size)break;
    }
    if(issues.length>sample.length)preview.append(node('p','共 '+number(issues.length)+' 条编码需核对，预览 '+sample.length+
      ' 条，另有 '+number(issues.length-sample.length)+' 条未展示。修正选项对全部待移动记录生效。'));
    for(const r of sample){
      const check=r.inspection,line=sampleLine(r,'',' · '+rowBook(r).name);
      line.append(node('small',issueSummary(check),issueClass(check)));
      if(check.repairable)line.append(node('small',(check.error?'修正后':'可选修正')+' · '+check.cleaned));
      preview.append(line);
    }
    if(blocked)preview.append(node('p','有编码无法直接修正，请取消后单独编辑。','codeError'));
    else if(optional){
      const option=node('label');
      option.append(include,' 同时清除可疑的空白和不可见字符');
      preview.append(option);
    }
    list.append(preview);
  }
  function update(){
    const repair=invalid.length>0||include.checked;
    apply.disabled=blocked||!moving.length||target==null;
    apply.textContent=repair&&!blocked?'修正后'+verb:label;
    buildChange=()=>apply.disabled?null:{action,target,rows:moving.map(r=>{
      const row={book:r.book,line:r.line},check=checkFor(r);
      if(check?.repairable&&(check.error||include.checked)){
        if(r.inspection)row.correction=check.cleaned;
        else row.repair=true;
      }
      return row;
    })};
  }
  include.onchange=update;
  update();
}
