let pendingOverride=null;
$('overrideDetails').onclick=()=>showOverride(books[+scope]);
$('organizer').addEventListener('cancel',e=>{if(pendingOverride)e.preventDefault()});

function showOverride(book){
  if(!book?.hasOverride||pendingOverride)return;
  const dialog=$('organizer'),save=$('organizerSave');
  const title=book.name.replace(/ · 用户覆盖$/,'');
  let current,request=0,delay;
  const body=organizeDialog(title+' · 覆盖详情','恢复使用内置',()=>{
    if(!current||pendingOverride)return;
    const confirm=organizeDialog('恢复使用内置「'+title+'」？','确认恢复',()=>{
      if(pendingOverride)return;
      pendingOverride={view:document.body.dataset.page,scroll:document.querySelector('.bookTable').scrollTop};
      dialog.inert=true;
      $('organizerError').textContent='正在备份并恢复……';
      post('save',{revision,change:{action:'useBuiltIn',target:book.id}});
    });
    confirm.append(node('p','将完整备份用户覆盖文件并从清风词库目录移除，随后使用内置版。可在「保存记录」中撤销。'),
      node('p',current.userPath,'overridePath'));
    const changed=(current.counts.user||0)+(current.counts.code||0)+(current.counts.weight||0);
    if(changed)confirm.append(node('p','用户版的 '+number(changed)+' 条独有或改动记录将不再生效。','wt-notice'));
    if(current.skipped)confirm.append(node('p','差异统计未包含 '+number(current.skipped)+' 条无法识别的记录，请先核对原件。'));
    $('organizerCancel').focus();
  });
  if(!body)return;
  dialog.classList.add('overrideDialog');
  save.disabled=true;
  const summary=node('p','正在核对两个版本……','overrideSummary');
  const paths=node('details'),pathTitle=node('summary','文件位置');
  paths.append(pathTitle);
  const tools=node('div',null,'line overrideTools'),filter=node('select',null,'wt-input'),query=node('input');
  filter.id='overrideFilter';filter.setAttribute('aria-label','差异类型');
  query.id='overrideQuery';query.type='search';query.autocomplete='off';query.className='wt-input';
  query.placeholder='搜索差异中的词条或编码';query.setAttribute('aria-label',query.placeholder);
  const kinds={system:'仅内置有',user:'仅用户有',code:'编码不同',weight:'权重不同'};
  tools.append(filter,query);
  const box=node('div',null,'overrideList autoScroll'),foot=node('div',null,'line overrideFooter');
  bindAutoScroll(box);
  const previous=node('button','上一页','wt-btn control'),next=node('button','下一页','wt-btn control'),count=node('span');
  foot.append(count,previous,next);
  tools.hidden=paths.hidden=box.hidden=foot.hidden=true;
  body.append(summary,paths,tools,box,foot);
  const revisionAtOpen=revision;
  async function load(page=0){
    if(!dialog.open||!summary.isConnected)return;
    const ticket=++request;
    previous.disabled=next.disabled=save.disabled=true;
    $('organizerError').textContent='';
    let data;
    try{
      data=await send('overrideDiff',{book:book.id,revision:revisionAtOpen,page,filter:filter.value,query:query.value});
    }catch(error){
      if(ticket===request&&summary.isConnected){
        $('organizerError').textContent=error.message;
        summary.textContent='无法完成差异对比。';
      }
      return;
    }
    if(ticket!==request||!dialog.open||!summary.isConnected)return;
    if(!current){
      const total=Object.values(data.counts).reduce((a,b)=>a+b,0);
      summary.textContent='用户覆盖生效 · '+number(data.user)+' 条　内置 '+number(data.system)+' 条　相同 '+number(data.unchanged)+' 条';
      paths.hidden=false;
      paths.append(node('p','用户　'+data.userPath),node('p','内置　'+data.systemPath));
      if(data.skipped)body.insertBefore(node('p','有 '+number(data.skipped)+' 条无法识别，未计入对比。'),tools);
      if(!total){
        body.append(node('p',data.identical?'两个文件完全相同。保留覆盖时，以后的内置更新仍不会生效。':
          '可识别的词条、编码和权重相同，文件内容存在其他差异。'));
      }else{
        filter.add(new Option('全部差异 · '+number(total),''));
        for(const [key,label] of Object.entries(kinds))
          if(data.counts[key])filter.add(new Option(label+' · '+number(data.counts[key]),key));
        tools.hidden=box.hidden=false;
      }
    }
    current=data;
    save.disabled=false;
    box.replaceChildren();
    const line=(values,header=false)=>{
      const row=node('div',null,'overrideLine'+(header?' overrideHead':''));
      for(const value of values)row.append(node('span',value));
      box.append(row);
    };
    line(['词条','差异','用户版 · 生效中','内置版'],true);
    const cell=(code,weight)=>[code||'未编码',weight||'无权重'].join(' · ');
    for(const r of data.rows)line([r.word,kinds[r.kind],r.kind==='system'?'—':cell(r.userCode,r.userWeight),
      r.kind==='user'?'—':cell(r.systemCode,r.systemWeight)]);
    if(!data.total)box.append(node('p','未找到匹配的差异。'));
    box.scrollTop=0;
    const pages=Math.ceil(data.total/data.size);
    foot.hidden=pages<=1;
    count.textContent=number(data.total)+' 条　'+(data.page+1)+' / '+pages;
    previous.disabled=data.page===0;next.disabled=data.page+1>=pages;
  }
  previous.onclick=()=>load(current.page-1);
  next.onclick=()=>load(current.page+1);
  filter.onchange=()=>{clearTimeout(delay);load()};
  let composing=false;
  query.oncompositionstart=()=>{composing=true;clearTimeout(delay)};
  query.oncompositionend=()=>{composing=false;query.oninput()};
  query.oninput=e=>{
    clearTimeout(delay);
    if(composing||e?.isComposing||e?.keyCode===229)return;
    request++;
    delay=setTimeout(()=>load(),160);
  };
  load();
}
function overrideMessage(m){
  if(!pendingOverride)return false;
  if(m.saveError||m.error||m.incompatible){
    pendingOverride=null;
    $('organizer').inert=false;
    $('organizerError').textContent=m.saveError||m.error||'';
    return !m.incompatible;
  }
  return false;
}
function finishOverride(m){
  if(!pendingOverride)return;
  const {view,scroll}=pendingOverride;
  pendingOverride=null;
  $('organizer').inert=false;
  $('organizer').close();
  if(view==='library'){
    manage();
    document.querySelector('.bookTable').scrollTop=scroll;
    orgNote(m.status||'已恢复使用内置词库。');
  }
}
