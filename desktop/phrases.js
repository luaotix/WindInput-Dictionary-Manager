function compatibilityMessage(m){
  const gate=$('compatibility');
  if(m.incompatible){
    loading=true;
    // 版本检查可以在切换方案的正常回执之前中断请求。
    finishDomainChange();
    if(pendingExit)stayInSettings();
    $('versionDraft').hidden=!settingsDraft||!(dirtySettings()||pathsEdited());
    pendingLibrary=pendingOverride=pendingOrg=null;
    if(quickSaving)receiveAdd({saveError:m.incompatible});
    if(saving)busy(false);
    pendingAdd=null;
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
function canMovePhrases(rows){
  if(!rows.length||rows.some(r=>r.phrase?.overrides||r.phrase?.category))return false;
  const sources=new Set(rows.map(r=>r.book));
  return books.some(b=>b.isPhrase&&b.editable&&!sources.has(b.id));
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
      el.title=[bookCaption(b),note,phraseScopeSummary(b),'右键管理'].filter(Boolean).join(' · ');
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
function phraseStatus(info){
  const cell=node('span');
  if(info.issue)cell.append(node('small',info.issue,'different'));
  if(info.overrides)cell.append(node('small','覆盖','systemBadge'));
  if(info.overrideEnabled!=null)cell.append(node('small','已覆盖','systemBadge'));
  cell.title=Array.from(cell.children,el=>el.textContent).join(' · ')||'启用';
  return cell;
}
function phraseDescription(book,info){
  const schema=phraseSchemas.find(s=>s.id===activeSchema);
  const state=info.overrideEnabled??info.enabled;
  const platform={windows:'Windows',desktop:'桌面端',mobile:'移动端',macos:'macOS',linux:'Linux'}[info.platform]||info.platform;
  const summary=[book.name,book.enabled===false?'整'+(book.isSystem?'组':'库')+'停用':'',
    state?'单条启用':'单条停用','顺序 '+info.position,info.overrides?'覆盖系统短语':'',
    info.overrideEnabled!=null?'已被默认库覆盖':'',info.category,platform];
  if(schema){
    if(!schema.enabled)summary.push(schema.name+'方案未加载短语');
    else if(book.phraseSource.offSchemas.includes(schema.id))summary.push('已在'+schema.name+'中停用');
    else if(info.issue==='分类受限')summary.push(schema.name+'已过滤此分类');
  }
  return summary.filter(Boolean).join(' · ');
}
function systemActions(row,b,bar){
  const info=row.phrase;
  if(!info.windows){bar.append(node('span','此短语仅适用于其他平台。'));return}
  if(!books.some(x=>x.origin==='userPhrase'&&x.editable)){bar.append(node('span','默认库不可写，无法保存覆盖记录。'));return}
  const turnOn=!(info.overrideEnabled??info.enabled);
  function action(reset){
    const label=reset?'恢复原值':turnOn?'启用此条':'停用此条';
    const button=node('button',label,'wt-btn control');
    button.id=reset?'systemReset':'systemEnabled';
    button.onclick=()=>{
      const body=libraryDialog(label,label,()=>saveLibrary({action:button.id,rows:[{book:b.id,line:row.line}],enabled:turnOn}));
      body.append(node('p',row.code+' · '+row.word),node('p',reset?
        '将删除默认库中的这条覆盖记录。启用状态、权重和顺序都会恢复为系统原值。':
        '修改将保存在默认库中，适用于同编码、同内容的系统短语。分组和输入方案的开关保持不变。'));
    };
    bar.append(button);
  }
  action(false);
  if(info.overrideEnabled!=null)action(true);
}
