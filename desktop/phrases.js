function compatibilityMessage(m){
  const gate=$('compatibility');
  if(m.incompatible){
    loading=true;
    // 版本检查可以在切换方案的正常回执之前中断请求。
    finishDomainChange();
    if(pendingExit)stayInSettings();
    $('versionDraft').hidden=!settingsDraft||!(dirtySettings()||pathsEdited());
    if(pendingLibrary?.quickSwitch)finishPhraseSwitch(false);
    pendingLibrary=pendingOverride=pendingOrg=null;
    if(quickSaving)receiveAdd({saveError:m.incompatible});
    if(saving)busy(false);
    pendingAdd=null;
    Templates.saveFailed();
    $('organizer').inert=false;
    $('domainNote').textContent='';
    $('versionInstall').value=m.install;
    $('versionUser').value=m.user;
    $('versionReason').textContent=m.incompatible;
    gate.inert=false;
    if(!gate.open)gate.showModal();
    syncCaptionSettings();
    return true;
  }
  if(!gate.open)return false;
  if(m.folder){
    $(m.folder==='install'?'versionInstall':'versionUser').value=m.path;
    return true;
  }
  if(m.pathError){
    $('versionReason').textContent=m.pathError;
    gate.inert=false;
    return true;
  }
  if(m.books){
    // 目录验证成功后才结束旧草稿。新快照的首次导航不能再被旧设置的离开确认拦截。
    if(settingsDraft){
      if(document.documentElement.dataset.uiTheme!==settingsData.uiTheme)applyUiTheme(settingsData.uiTheme);
      switchPage('browse');
    }
    gate.inert=false;
    gate.close();
    // 切换安装目录后清除原快照的编辑状态。
    if($('organizer').open)$('organizer').close();
    saving=false;
    pendingAdd=null;
  }
  return m.toggleSettings||m.navigate;
}
$('compatibility').oncancel=e=>e.preventDefault();
$('versionPick').onclick=()=>post('browsePath',{scope:'install',query:$('versionInstall').value});
$('versionUserPick').onclick=()=>post('browsePath',{scope:'user',query:$('versionUser').value});
$('versionRetry').onclick=()=>{
  $('compatibility').inert=true;
  post('paths',{install:$('versionInstall').value,user:$('versionUser').value});
};
$('compatibility').onkeydown=e=>{
  if(e.key==='Enter'&&!e.isComposing&&e.target.tagName==='INPUT')$('versionRetry').click();
};
// 短语的开关跟随清风真实方案，不随 WDM 浏览的词库方案切换。
const phraseBranches={phraseUsers:'用户短语',phraseSystems:'系统短语'};
const isPhraseBranch=id=>Object.hasOwn(phraseBranches,id);
const lastPhraseTarget=new Map();
let phraseSchemas=[],activeSchema='';
// 全选时，前 100 条以外只传行号、覆盖、分类和编码检查标记。
function fixedPhrase(row){
  return row.phrase?.overrides?'系统覆盖':row.phrase?.category?'带分类':'';
}
function setupPhraseMove(rows){
  const fields=$('fields'),apply=$('apply');
  $('editTitle').textContent=rows.length>1?'批量移动短语':'移动短语';
  describe(rows);
  const movable=rows.filter(r=>!fixedPhrase(r));
  const sources=new Set(movable.map(r=>r.book));
  const targets=orderedBooks().filter(b=>b.isPhrase&&b.editable&&(sources.size>1||!sources.has(b.id)));
  if(!movable.length||!targets.length){
    apply.disabled=true;
    $('failure').textContent=!movable.length?'所选短语均为系统覆盖记录或带有分类，只能保留在默认库。':
      '没有其他可写的用户短语库。请先在「短语」中点击「新建分库」。';
    $('abandon').focus();
    return;
  }
  const preferred=lastPhraseTarget.get(roots.user)??prefs.phraseTarget;
  const outside=targets.filter(b=>!sources.has(b.id));
  const initial=outside.find(b=>String(b.id)===scope)??outside.find(b=>b.identity===preferred)??outside[0];
  const options=targets.map(b=>[b.id,b.name+(b.enabled===false?'（停用）':'')]);
  if(!initial)options.unshift(['','请选择目标库']);
  const target=field('destination','移入用户短语库',initial?.id??'',options);
  if(!initial)target.options[0].disabled=true;
  const summary=node('p'),list=node('div',null,'sample');
  summary.setAttribute('aria-live','polite');
  const overrides=rows.filter(r=>r.phrase?.overrides).length;
  const classified=rows.length-movable.length-overrides;
  const kept=[];
  if(overrides)kept.push(number(overrides)+' 条系统覆盖记录');
  if(classified)kept.push(number(classified)+' 条带分类的短语');
  const retained=kept.length?kept.join('、')+'留在默认库。':'';
  const checks=node('div');
  fields.append(summary,checks,node('p','保留内容、权重、顺序和单条启停状态，适用方案随目标库变化。遇到同词同码时整批取消。'),list,
    node('p','保存前自动备份涉及的短语库。'));
  target.onchange=()=>{
    $('failure').textContent='';
    const id=target.value===''?null:Number(target.value);
    const moving=movable.filter(r=>r.book!==id);
    const already=moving.length<movable.length?number(movable.length-moving.length)+' 条已在目标库。':'';
    const scopeNote=id!==null&&books[id].phraseSource.offSchemas.length?'目标库'+phraseScopeSummary(books[id])+'。':'';
    summary.textContent=(id===null?'请选择要归入的短语库。':'将移动 '+number(moving.length)+' 条。')+retained+already+scopeNote;
    checks.replaceChildren();
    prepareMove(moving,checks,'move',id,id===null||!moving.length?'保存移动':'移动 '+number(moving.length)+' 条');
    list.replaceChildren();
    for(const r of rows.slice(0,100)){
      const reason=fixedPhrase(r)||(r.book===id?'已在目标库':'');
      if(reason||!r.inspection)list.append(sampleLine(r,reason?'留在原库（'+reason+'） · ':'',' · '+books[r.book].name));
    }
    if(rows.length>100)list.append(node('p','仅预览所选的前 100 条'));
  };
  target.onchange();
  target.focus();
}
function phraseTree(list,subset,item){
  list.className='phraseTree';
  for(const [key,text] of Object.entries(phraseBranches)){
    const system=key==='phraseSystems',sources=subset.filter(b=>b.isSystem===system);
    if(!sources.length)continue;
    const header=node('div',null,'foldRow'),toggle=node('button',null,'fold'),children=node('div',null,'phraseFiles');
    const branch=item(key,text,sources.length,icon(system?'lock':'user'));
    const expand=on=>{
      toggle.setAttribute('aria-expanded',on);
      children.hidden=!on;
    };
    toggle.setAttribute('aria-label','展开或收起'+text);
    toggle.append(icon('right'));
    toggle.onclick=()=>{expand(children.hidden);prefs.folds[key]=!children.hidden;persist()};
    expand(prefs.folds[key]??true);
    header.append(toggle,branch);
    for(const b of sources){
      const note=b.enabled===false?'停用':b.isSystem&&b.count&&!b.phraseSource.windows?'其他平台':'';
      const el=item(String(b.id),b.name,b.count,folderDot('phrase',b.enabled===false));
      el.title=[bookCaption(b),note,phraseScopeSummary(b),sources.length>1?'拖动调整顺序':'','右键管理'].filter(Boolean).join(' · ');
      if(note)el.querySelector('span').after(node('em',note));
      bindBook(el,b,el);
      children.append(el);
    }
    list.append(header,children);
  }
}
function phraseScopeSummary(book){
  const off=book.phraseSource?.offSchemas||[];
  return off.length?'未启用的方案 · '+off.map(id=>phraseSchemas.find(s=>s.id===id)?.name||id).join('、'):'未限制方案';
}
function phraseStatus(info,inspection){
  const cell=node('span');
  if(inspection)cell.append(node('small',inspection.error?'编码异常':'可疑字符',inspection.error?'codeError':'codeWarning'));
  if(info.issue)cell.append(node('small',info.issue,'different'));
  if(info.overrides)cell.append(node('small','覆盖','systemBadge'));
  if(info.overrideEnabled!=null)cell.append(node('small','已覆盖','systemBadge'));
  cell.title=Array.from(cell.children,el=>el.textContent).join(' · ')||'启用';
  return cell;
}
function phraseDescription(book,info,showingSwitch=false){
  const schema=phraseSchemas.find(s=>s.id===activeSchema);
  const state=info.overrideEnabled??info.enabled;
  const platform={windows:'Windows',desktop:'桌面端',mobile:'移动端',macos:'macOS',linux:'Linux'}[info.platform]||info.platform;
  const summary=[book.name,book.enabled===false?'整'+(book.isSystem?'组':'库')+'停用':'',
    showingSwitch?'':state?'单条启用':'单条停用','顺序 '+info.position,info.overrides?'覆盖系统短语':'',
    info.overrideEnabled!=null?'已被默认库覆盖':'',info.category,platform];
  if(schema){
    if(!schema.enabled)summary.push(schema.name+'方案未加载短语');
    else if(book.phraseSource.offSchemas.includes(schema.id))summary.push('已在'+schema.name+'中停用');
    else if(info.issue==='分类受限')summary.push(schema.name+'已过滤此分类');
  }
  return summary.filter(Boolean).join(' · ');
}
// 开关只控制单条记录。分库、分组和方案的生效范围由各自设置控制。
function canSwitchPhrase(row,b){
  if(!row.phrase)return false;
  return b.origin==='systemPhrase'?row.phrase.windows&&books.some(x=>x.origin==='userPhrase'&&x.editable):
    b.editable&&(b.origin==='userPhrase'||b.origin==='phraseLib');
}
let pendingSwitchFocus=null;
function phraseSwitch(row,b,detail){
  const info=row.phrase,enabled=info.overrideEnabled??info.enabled,system=b.origin==='systemPhrase';
  const el=node('button',null,'phrasePower');
  el.type='button';
  el.setAttribute('role','switch');
  el.setAttribute('aria-checked',String(enabled));
  el.setAttribute('aria-label','启用短语 '+row.code+' · '+row.word.slice(0,60));
  el.title=(enabled?'停用':'启用')+'此条，立即保存。'+(system||info.overrides?'在默认库中覆盖同编码、同内容的系统短语。':'')+
    '分库、分组和方案设置保持不变。';
  if(detail)el.id=system?'systemEnabled':'phraseEnabledSwitch';
  el.onclick=e=>{
    if(!el.isConnected||editing||loading||operationBusy()||organizationBusy()||$('results').inert||!currentRows.includes(row))return;
    if(e.ctrlKey||e.shiftKey||e.metaKey||e.altKey||e.detail>1)return;
    saveLibrary({action:system?'systemEnabled':'phraseEnabled',enabled:!enabled,rows:[{book:b.id,line:row.line}]},
      {button:el,detail,keyboard:e.detail===0,book:b.identity,line:row.line,mark:renderedMarks[currentRows.indexOf(row)]});
  };
  return el;
}
function showPhraseSwitch(row,b){
  const state=$('phraseState');
  state.replaceChildren();
  state.hidden=!canSwitchPhrase(row,b);
  if(state.hidden)return;
  const active=row.phrase.overrideEnabled??row.phrase.enabled;
  state.append(node('span',active?'单条启用':'单条停用'),phraseSwitch(row,b,true));
  if(b.origin==='systemPhrase')state.append(node('small','开关写入默认库，覆盖同码同内容的系统短语。'));
}
function finishPhraseSwitch(saved){
  const target=pendingLibrary.quickSwitch;
  $('browse').inert=$('sidebar').inert=false;
  target.button.removeAttribute('aria-busy');
  if(!target.keyboard)return;
  if(saved)pendingSwitchFocus=target;
  else target.button.focus({preventScroll:true});
}
function focusPhraseSwitch(){
  const target=pendingSwitchFocus;
  pendingSwitchFocus=null;
  if(!target)return;
  const index=currentRows.findIndex((r,i)=>rowBook(r).identity===target.book&&r.line===target.line&&renderedMarks[i]===target.mark);
  if(index<0)return;
  const field=target.detail?$('phraseState'):$('results').children[index];
  field.querySelector('.phrasePower')?.focus({preventScroll:true});
}
function systemActions(row,b,bar){
  if(!row.phrase.windows){bar.append(node('span','此短语仅适用于其他平台。'));return}
  if(!canSwitchPhrase(row,b)){bar.append(node('span','默认库不可写，无法保存覆盖记录。'));return}
  if(row.phrase.overrideEnabled==null)return;
  const reset=node('button','恢复原值','wt-btn control');
  reset.id='systemReset';
  reset.onclick=()=>{
    const body=libraryDialog('恢复原值','恢复原值',()=>saveLibrary({action:'systemReset',rows:[{book:b.id,line:row.line}]}));
    body.append(node('p',row.code+' · '+row.word),node('p','将删除默认库中的这条覆盖记录。启用状态、权重和顺序都会恢复为系统原值。'));
  };
  bar.append(reset);
}
