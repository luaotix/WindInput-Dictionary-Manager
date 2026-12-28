let prefs={categories:{}},previousPage='browse',report=null,comparison=0,slice=null;
let hasLookup=false,requestId=0,lookupId=0,editLookup=0,pendingAdd=null,quickSaving=false;
let quickOverridden=false,preferenceWrite=0;
$('quickWeight').oninput=()=>quickOverridden=true;
const readings=new Map();
function persist(atRevision=revision){
  post('options',{options:JSON.stringify(prefs),revision:atRevision,sequence:++preferenceWrite});
}
function category(b){
  if(b.isPhrase)return 'phrase';
  if(b.isSystem)return 'system';
  if(b.group==='temp')return 'temp';
  const id=prefs.categories[b.identity];
  return customGroup(id)?id:'pending';
}
function switchPage(name){
  if(quickSaving||changingPaths)return;
  if(name==='preferences'&&$('preferences').hidden)
    previousPage=document.querySelector('main:not([hidden])').id;
  if(name!=='browse')savePosition();
  beforePage(name);
  const wasOpen=!$('preferences').hidden;
  if(wasOpen&&name!=='preferences')endSettings();
  for(const main of document.querySelectorAll('main'))main.hidden=main.id!==name;
  if(!wasOpen&&name==='preferences')beginSettings();
  if(wasOpen&&(name==='library'||name==='analysis')&&name===previousPage)
    (name==='library'?document.querySelector('.bookTable'):$('analysis')).scrollTop=hiddenTop;
  for(const [id,view] of [['manage','library'],['compare','analysis'],['settings','preferences']])
    $(id).classList.toggle('active',view===name);
  document.body.dataset.page=name;
  schedulePhraseRefresh();
  syncCaptionSettings();
  if(name==='browse')$('query').focus();
  if(name!=='browse'&&name!=='analysis')recordView();
}
function searchScope(){
  const filters=tempMode()?tempCriteria():{};
  if(slice)return {...filters,filter:slice.kind,peer:slice.peer,comparison:slice.comparison};
  if(tempMode())return filters;
  if(isPhraseBranch(scope))filters.include=books.filter(b=>b.isPhrase&&b.isSystem===(scope==='phraseSystems')).map(b=>b.id);
  else if(scope!=='all'&&groups[scope])filters.include=books.filter(b=>category(b)===scope).map(b=>b.id);
  return filters;
}
function clearSlice(){
  if(slice)resetSelection();
  slice=null;
  $('slice').hidden=true;
}
function resetComparison(){
  if(!slice)return;
  clearSlice();
  $('compareCurrent').hidden=!books[+scope];
  search();
}
function rememberAdd(change){
  const phrases=books[change.target].isPhrase;
  pendingAdd={target:books[change.target].identity,word:phrases?change.word:change.word.trim(),phrases,code:change.code,
    multiple:!!change.supplementLine||!!change.extraCodes?.some(s=>s.trim())};
}
function receiveAdd(m){
  if(m.books && pendingAdd && m.status){
    if(pendingAdd.phrases){
      prefs.phraseTarget=pendingAdd.target;
      lastPhraseTarget.set(m.user,pendingAdd.target);
    }else prefs.target=pendingAdd.target;
    persist(m.revision);
    if(pendingAdd.multiple){
      // 单行搜索框无法容纳换行，用最长的非空行查找多行短语。
      const lines=pendingAdd.word.split(/[\r\n]+/).map(line=>line.trim());
      const query=lines.reduce((a,b)=>a.length>=b.length?a:b);
      $('query').value=query||pendingAdd.code.trim();
      setMatch(query===pendingAdd.word);
    }else $('query').value=pendingAdd.phrases?pendingAdd.code.trim():pendingAdd.word;
    scope=pendingAdd.phrases?String(books.find(b=>b.identity===pendingAdd.target)?.id??'phrase'):'all';
  }
  pendingAdd=null;
  if(quickSaving){
    quickSaving=false;
    $('browse').inert=document.querySelector('aside').inert=false;
    $('quickSave').textContent='添加并保存';
    if(m.saveError||m.error){warn(m.saveError||m.error,'error');return true}
  }
  return false;
}
function resetLookup(){
  lookupId=++requestId;
  hasLookup=false;
  $('lookup').hidden=true;
  readings.delete('quickCode');
}
function requestLookup(query){
  const q=query.trim();
  if(!tempMode()&&!recordMode()&&!phraseMode()&&!slice&&q&&(domain.id==='english'||/\p{Script=Han}/u.test(q)||domain.table&&/[^\x00-\x7f]/.test(q)))
    post('lookup',{query:q,ticket:lookupId});
}
function coverageText(q,result){
  const text='「'+q+'」';
  if(!result.total)return text+'未收录'+($('warning').hidden?'':'（仅检查了已读取的词库）');
  const sources=result.sourceIds.map(id=>books[id]).filter(b=>!b.isPhrase);
  const phrases=result.sources-sources.length;
  if(!sources.length)return text+'仅短语收录 · '+phrases+' 个短语来源';
  const active=sources.filter(b=>b.group!=='temp');
  const system=active.filter(b=>b.isSystem).length,managed=active.length-system;
  const status=!active.length?'仅临时词库收录':!managed?'仅'+groups.system+'收录，可加入自管库':active.every(b=>b.enabled===false)?'仅停用分库收录':'已收录';
  const counts=[managed?'自管库 '+managed:'',system?groups.system+' '+system:'',sources.length>active.length?'临时库 '+(sources.length-active.length):''].filter(Boolean);
  return text+status+' · '+sources.length+' 个词库（'+counts.join('，')+'）'+(phrases?' · 另有 '+phrases+' 个短语来源':'');
}
function showLookup(m){
  if(phraseMode()||m.ticket!==lookupId||m.query!==$('query').value.trim()||slice)return;
  hasLookup=true;
  $('lookup').hidden=editing;
  $('coverage').textContent=coverageText(m.query,m.result);
  $('seeWord').hidden=!m.result.total;
  $('quick').hidden=m.result.sourceIds.some(id=>!books[id].isPhrase&&!books[id].isSystem&&books[id].group!=='temp')||$('add').disabled;
  if(!$('quick').hidden){
    const dest=$('quickBook');
    dest.replaceChildren();
    for(const b of orderedBooks().filter(b=>b.editable&&!b.isPhrase))
      dest.add(new Option(b.name+(b.enabled===false?'（停用）':''),b.id));
    const preferred=books.find(b=>b.editable&&String(b.id)===scope)||books.find(b=>b.editable&&b.identity===prefs.target);
    if(preferred)dest.value=preferred.id;
    quickOverridden=false;
    $('quickWeight').value=defaultWeight();
    autoCode(m.query,$('quickCode'),$('quickVariants'));
  }
}
$('seeWord').onclick=()=>{
  $('mode').lastElementChild.click();
  choose('all');
};
function quickChange(){
  return {action:'add',target:Number($('quickBook').value),word:$('query').value.trim(),code:$('quickCode').value,weight:$('quickWeight').value};
}
$('quickSave').onclick=()=>{
  if(quickSaving||loading||!hasLookup||$('quick').hidden||composing||!$('quickCode').value.trim())return;
  if(editing)return addition?.quick&&saveEditor();
  const change=quickChange();
  rememberAdd(change);
  quickSaving=true;
  $('quickSave').textContent='正在保存……';
  $('browse').inert=document.querySelector('aside').inert=true;
  post('save',{change,revision});
};
function autoCode(q,input,holder,keep=false){
  const item={ticket:++requestId,input,holder,manual:keep};
  readings.set(input.id,item);
  holder.replaceChildren();
  if(!keep)input.value='';
  inspectInput(input);
  if(input.id==='quickCode'){
    $('quickSave').disabled=!input.value.trim();
    if(addition?.quick)scheduleAdditionCheck();
  }
  input.oninput=()=>{
    item.manual=true;
    if(domain.id==='english')holder.textContent=input.value.trim()?'手动编码':'请填写英文编码';
    previewPeers(item);
    if(input.id==='quickCode')$('quickSave').disabled=!input.value.trim();
  };
  if(q)post('encode',{query:q,ticket:item.ticket});
}
function showReading(m){
  const item=[...readings.values()].find(x=>x.ticket===m.ticket);
  if(!item||!item.input.isConnected)return;
  const {input,holder}=item;
  const r=m.reading;
  if(!item.manual){
    input.value=r.code;
    inspectInput(input);
    if(input.id==='editCode'&&actionOpen==='add'&&initialFields.editWord===$('editWord')?.value)
      initialFields.editCode=r.code;
  }
  if(input.id==='quickCode')$('quickSave').disabled=!input.value.trim();
  input.placeholder='请填写'+domain.codeLabel;
  if(input.id==='editCode'||addition?.quick)scheduleAdditionCheck();
  holder.replaceChildren();
  const source=domain.id==='english'?(item.manual?'保留当前编码':settingsData.lowercaseEnglishCode?'英文小写编码':'保留原文大小写'):
    r.partial?'含未识别字符，请核对编码':r.online?'清风出码':domain.table?'本地码表':'本地拼音表';
  holder.append(node('span',r.code?source:'未取得编码，请手动填写'));
  if(r.choices.length)holder.append(node('span','多音字'));
  previewPeers(item);
  for(const [ch,pos,...options] of r.choices){
    const pick=node('select',null,'wt-input');
    pick.setAttribute('aria-label',ch+'的读音');
    for(const py of options)pick.add(new Option(ch+' · '+py,py));
    const syllables=input.value.trim().split(/\s+/);
    pick.value=syllables[pos]||'';
    pick.onchange=()=>{
      const parts=input.value.trim().split(/\s+/);
      if(parts.length!==r.code.split(/\s+/).length){input.focus();return}
      parts[pos]=pick.value;
      input.value=parts.join(' ');
      input.dispatchEvent(new Event('input',{bubbles:true}));
    };
    holder.append(pick);
  }
}
function setupPronunciation(word,code,action){
  const holder=node('div',null,'variants'),note=node('p'),regen=node('button','重新出码','wt-btn control');
  code.after(holder,regen,note);
  regen.type='button';
  regen.onclick=()=>autoCode(word.value.trim(),code,holder);
  note.id='addCoverage';
  let debounce,ime=false;
  function update(initial=false){
    clearTimeout(debounce);
    const q=word.value.trim();
    const id=editLookup=++requestId;
    readings.delete(code.id);
    note.textContent='';
    if(!initial){code.value='';holder.replaceChildren();inspectInput(code)}
    if(!q)return;
    const run=()=>{
      if(!word.isConnected||id!==editLookup)return;
      post('lookup',{query:q,ticket:id});
      autoCode(q,code,holder,(initial&&action==='edit')||!!code.value);
    };
    if(initial)run();else debounce=setTimeout(run,180);
  }
  word.oncompositionstart=()=>ime=true;
  word.oncompositionend=()=>{ime=false;update()};
  word.oninput=()=>{if(!ime)update()};
  update(true);
}

function manage(){
  if(loading||editing||guardSettings(manage))return;
  switchPage('library');
  pickedBooks.clear();
  renderManagement();
}
$('manage').onclick=$('toLibrary').onclick=manage;
function startCompare(id,range){
  if(guardSettings(()=>startCompare(id,range)))return;
  if(loading||editing)return;
  switchPage('analysis');
  const src=$('subject'),pool=$('pool');
  const previous=src.value,oldRange=range??pool.value;
  src.replaceChildren();
  pool.replaceChildren();
  for(const b of orderedBooks().filter(b=>!b.isPhrase))src.add(new Option((b.isSystem?(b.thirdParty?'第三方 · ':'系统 · '):'')+b.name+(b.enabled===false?'（停用）':''),b.id));
  const valid=key=>books[key]&&!books[key].isPhrase;
  const choice=[id,previous,books.find(b=>!b.isPhrase&&b.origin==='sub')?.id].find(valid);
  if(choice!=null)src.value=String(choice);
  if(src.selectedIndex<0&&src.options.length)src.selectedIndex=0;
  pool.add(new Option('其他词库（不含临时）','normal'));
  pool.add(new Option('其他全部词库','all'));
  for(const [key,title] of Object.entries(groups))
    if(key!=='all'&&key!=='phrase'&&books.some(b=>category(b)===key))pool.add(new Option(title,key));
  if([...pool.options].some(o=>o.value===oldRange))pool.value=oldRange;
  runCompare();
}
$('compare').onclick=$('toCompare').onclick=()=>startCompare(currentDictionary()?.id);
$('compareCurrent').onclick=()=>startCompare(currentDictionary()?.id);
$('subject').onchange=$('pool').onchange=runCompare;
function runCompare(){
  report=null;
  resetComparison();
  resetSelection();
  $('report').hidden=true;
  comparison++;
  if($('subject').selectedIndex<0||!books[$('subject').value]||books[$('subject').value].isPhrase){
    restoring=resumeAnalysis=null;
    $('analysisNote').textContent='没有可对比的词库。';return;
  }
  recordView();
  const pool=$('pool').value,book=+$('subject').value;
  const include=books.filter(b=>!b.isPhrase&&b.id!==book&&(pool==='all'||(pool==='normal'?b.group!=='temp':category(b)===pool))).map(b=>b.id);
  if(!include.length){restoring=null;$('analysisNote').textContent='此范围没有其他词库，请更换对比范围。';return}
  $('analysisNote').textContent='正在对比 '+include.length+' 个词库……';
  post('compare',{book,include,revision,ticket:comparison});
}
function drill(peer,kind,label){
  const source=report.source;
  resetSelection();
  slice={peer,kind,comparison};
  $('query').value='';
  $('sliceLabel').textContent=label+' · 对照 '+(peer<0?$('pool').selectedOptions[0].text:books[peer].name);
  $('slice').hidden=false;
  choose(String(source),true);
}
$('returnCompare').onclick=()=>{switchPage('analysis');recordView()};
$('leaveSlice').onclick=()=>choose(scope);
function showReport(r){
  report=r;
  $('report').hidden=false;
  $('analysisNote').textContent='已对比 '+r.peers.length+' 个词库，包含停用分库。同词同码只计一次，忽略编码空格和大小写。'+($('warning').hidden?'':' 部分数据读取异常，请核对设置。');
  const ratio=n=>r.total?100*n/r.total:0;
  const percent=n=>ratio(n).toFixed(1)+'%';
  $('analysisTotal').textContent=(books[r.source].isSystem?(books[r.source].thirdParty?'第三方 · ':'系统 · '):'')+books[r.source].name+' · '+number(r.total)+' 条';
  $('coverageRatio').textContent='同词同码 '+number(r.overall.shared)+' 条 · '+percent(r.overall.shared);
  const tip=$('compareTip'),managed=r.managedOnly+r.both;
  tip.replaceChildren();
  if(books[r.source].isSystem)tip.append('当前查看的是只读'+groups.system+'。可选择自己的词库与它对比。');
  else{
    if(managed){
      const inspect=node('button','查看自管库重叠的 '+number(managed)+' 条','wt-btn control');
      inspect.id='inspectManaged';
      inspect.onclick=()=>drill(-1,'managed','与其他自管库同词同码');
      tip.append(inspect);
    }else tip.append('没有与其他自管库同词同码的词条。');
    if(r.systemOnly)tip.append('仅与'+groups.system+'重叠的 '+number(r.systemOnly)+' 条可保留，已单独列出。');
  }
  if($('pool').value==='all')tip.append('临时库只单列其独自命中的词条。');
  const bar=$('proportions'),summary=$('summary'),list=$('peers');
  bar.replaceChildren();summary.replaceChildren();list.replaceChildren();
  function counts(peer,container,top){
    const missed=r.total-peer.shared-peer.otherCode;
    const stats=top?[
      ['managedOnly','仅自管库',r.managedOnly],['both',domain.table?'自管与方案都有':'自管与系统都有',r.both],
      ['systemOnly','仅'+groups.system,r.systemOnly],
      ...(r.temporaryOnly?[['temporaryOnly','仅临时库',r.temporaryOnly]]:[]),
      ['other','仅编码不同',peer.otherCode],['only','范围内独有',missed]
    ]:[['same','同词同码',peer.shared],['other','仅编码不同',peer.otherCode],['only','对方未收录',missed]];
    for(const [kind,title,n] of stats){
      const button=node('button',null,'stat '+kind);
      if(top){
        const segment=node('i',null,kind);
        segment.style.width=ratio(n)+'%';
        bar.append(segment);
        const label=node('span',title);
        label.prepend(node('i',null,'dot '+kind));
        button.append(label);
      }
      button.append(node('strong',number(n)));
      button.title=title+' · '+number(n)+' 条';
      button.disabled=!n;
      const exact=['managedOnly','both','systemOnly','temporaryOnly'].includes(kind);
      button.onclick=()=>drill(peer.id,kind,exact?'同词同码 · '+title:title);
      container.append(button);
    }
  }
  counts(r.overall,summary,true);
  const section=p=>books[p.id].isSystem?groups.system:books[p.id].group==='temp'?'临时词库':'自管词库';
  const order=['自管词库',groups.system,'临时词库'];
  let last='';
  for(const peer of [...r.peers].sort((a,b)=>order.indexOf(section(a))-order.indexOf(section(b))||b.shared-a.shared||b.otherCode-a.otherCode)){
    if(last!==section(peer)){
      last=section(peer);
      list.append(node('div',last+(last===groups.system?' · 只读，允许重叠':last==='自管词库'?' · 包含未分类词库':''),'peerGroup'));
    }
    const row=node('div',null,'peerLine'),bar=node('div',null,'ratio'),track=node('div'),fill=node('i');
    if(books[peer.id].isSystem)fill.classList.add('systemOnly');
    fill.style.width=ratio(peer.shared)+'%';
    track.append(fill);bar.append(track,node('small',percent(peer.shared)));
    row.append(source(books[peer.id]),bar);
    counts(peer,row,false);
    list.append(row);
  }
}

function appearance(){
  document.documentElement.dataset.density=prefs.density||'normal';
  layoutColumns();
}
function loadBookOptions(value){
  try{prefs=JSON.parse(value)}catch{prefs={}}
  if(!prefs||typeof prefs!=='object'||Array.isArray(prefs))prefs={};
  normalizeOrganization(prefs);
  delete prefs.weight;
}
function libraryMessage(m){
  if(m.options!==undefined){
    loadBookOptions(m.options);
    preferenceMessage(m);
    appearance();
    return true;
  }
  preferenceMessage(m);
  if(m.op==='lookup'){
    if(m.ticket===editLookup&&$('addCoverage'))$('addCoverage').textContent=coverageText(m.query,m.result);
    else showLookup(m);
    return true;
  }
  if(m.op==='encode'){showReading(m);return true}
  if(m.op==='compare'){
    if(m.ticket===comparison){showReport(m.report);resumeComparison();finishComparison()}
    return true;
  }
  if(m.error&&!$('analysis').hidden){restoring=null;$('analysisNote').textContent=m.error;return true}
  if(m.books||m.saveError||m.error){
    if(m.books)comparison++;
    if(receiveAdd(m))return true;
  }
  return false;
}

