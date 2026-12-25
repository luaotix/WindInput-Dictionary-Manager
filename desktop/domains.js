let domain={id:'pinyin',label:'拼音',codeLabel:'全拼编码',example:'xing he'};
let changingDomain=false;
function closeDomains(){
  $('domainMenu').hidden=true;
  $('moreDomains')?.setAttribute('aria-expanded','false');
}
document.addEventListener('pointerdown',e=>{if(!e.target.closest('.domainSwitch'))closeDomains()},true);
document.addEventListener('focusin',e=>{if(!e.target.closest('.domainSwitch'))closeDomains()});
document.addEventListener('keydown',e=>{
  if(e.key==='Escape'&&!$('domainMenu').hidden){
    e.preventDefault();e.stopImmediatePropagation();closeDomains();$('moreDomains')?.focus();
  }
},true);
$('scanDomains').onclick=()=>changeDomain(domain.id,null,true,'rescan');
let domainObserver;
function arrangeDomains(buttons){
  const tabs=$('domainTabs'),menu=$('domainMenu'),measure=$('domainMeasure');
  const more=node('button','……','domainMore');
  more.title='其他已开启方案';
  more.setAttribute('aria-label',more.title);
  more.setAttribute('aria-expanded','false');
  more.setAttribute('aria-controls','domainMenu');
  more.onclick=()=>{
    menu.hidden=!menu.hidden;
    more.setAttribute('aria-expanded',!menu.hidden);
    if(!menu.hidden)menu.firstElementChild.focus();
  };
  // 独立测量未压缩的按钮，避免折叠结果反过来改变下一次测量。
  const samples=buttons.map(b=>b.cloneNode(true));
  const dots=more.cloneNode(true);
  measure.replaceChildren(...samples,dots);
  more.id='moreDomains';
  const current=Math.max(0,buttons.findIndex(b=>b.getAttribute('aria-pressed')==='true'));
  let previous;
  function fit(){
    const style=getComputedStyle(tabs),gap=parseFloat(style.columnGap);
    const width=tabs.getBoundingClientRect().width-['paddingLeft','paddingRight','borderLeftWidth','borderRightWidth']
      .reduce((n,key)=>n+parseFloat(style[key]),0);
    const widths=samples.map(b=>b.getBoundingClientRect().width);
    const total=widths.reduce((sum,w)=>sum+w,0)+gap*(widths.length-1);
    const visible=new Set([current]);
    if(total>width){
      // 按用户的优先级分配剩余宽度，长名称放不下时继续尝试后面的方案。
      let left=width-dots.getBoundingClientRect().width-gap-widths[current];
      for(const i of widths.keys()){
        if(i===current||widths[i]+gap>left)continue;
        left-=widths[i]+gap;
        visible.add(i);
      }
    }
    const shown=buttons.filter((b,i)=>total<=width||visible.has(i));
    if(previous && shown.length===previous.length && shown.every((b,i)=>previous[i]===b))return;
    previous=shown;
    const focused=document.activeElement;
    closeDomains();
    tabs.replaceChildren(...shown);
    menu.replaceChildren(...buttons.filter((b,i)=>total>width&&!visible.has(i)));
    if(menu.childElementCount)tabs.append(more);
    if(buttons.includes(focused)||focused===more){
      (tabs.contains(focused)?focused:menu.childElementCount?more:buttons[current]).focus({preventScroll:true});
    }
  }
  fit();
  domainObserver=new ResizeObserver(fit);
  domainObserver.observe(tabs);
  for(const sample of measure.children)domainObserver.observe(sample);
}
let orderFocus;
function showDomainOrder(selected,labelFor){
  const row=$('domainOrder');
  row.replaceChildren();
  $('orderRow').hidden=selected.length<2;
  selected.forEach((d,from)=>{
    const b=node('button');
    b.dataset.domain=d.id;
    b.title=labelFor(d)+' · 拖动排序，或按左右方向键移动';
    b.setAttribute('aria-label',labelFor(d)+'，第 '+(from+1)+' 位');
    b.append(icon('grip'),node('span',labelFor(d)));
    row.append(b);
    function move(to){
      if(from===to||to<0||to>=selected.length)return;
      const ids=selected.map(item=>item.id);
      ids.splice(from,1);
      ids.splice(to,0,d.id);
      if(changeDomain(domain.id,ids,true,'domainOrder'))orderFocus=d.id;
    }
    b.onkeydown=e=>{
      const to={ArrowLeft:from-1,ArrowRight:from+1,Home:0,End:selected.length-1}[e.key];
      if(!Number.isInteger(to))return;
      e.preventDefault();
      move(to);
    };
    b.onpointerdown=e=>{
      if(e.button!==0||!e.isPrimary)return;
      b.setPointerCapture(e.pointerId);
      let target;
      function mark(ev){
        target?.removeAttribute('data-insert');
        target=null;
        const hit=document.elementFromPoint(ev.clientX,ev.clientY)?.closest('#domainOrder button');
        if(!hit||hit===b)return;
        target=hit;
        target.dataset.insert=from<[...row.children].indexOf(hit)?'after':'before';
      }
      b.onpointermove=ev=>{
        if(ev.pointerId!==e.pointerId)return;
        b.classList.add('moving');
        mark(ev);
      };
      b.onpointerup=ev=>{
        if(ev.pointerId!==e.pointerId)return;
        mark(ev);
        if(target)move([...row.children].indexOf(target));
      };
      b.onlostpointercapture=()=>{
        b.classList.remove('moving');
        target?.removeAttribute('data-insert');
        b.onpointermove=b.onpointerup=null;
      };
    };
    if(orderFocus===d.id)b.focus({preventScroll:true});
  });
  orderFocus=null;
}
function showDomains(all,enabled,active){
  domainObserver?.disconnect();
  const tabs=$('domainTabs'),choices=$('domainChoices');
  tabs.replaceChildren();$('domainMenu').replaceChildren();$('domainMeasure').replaceChildren();choices.replaceChildren();closeDomains();
  const selected=enabled.map(id=>all.find(d=>d.id===id));
  const labelFor=d=>all.some(other=>other.id!==d.id&&other.label===d.label)?d.label+' · '+d.id:d.label;
  showDomainOrder(selected,labelFor);
  function tab(d){
    const b=node('button');
    b.append(node('span',labelFor(d)));
    b.dataset.domain=d.id;
    b.setAttribute('aria-pressed',d.id===active);
    b.title=labelFor(d)+' · '+d.id;
    b.onclick=()=>{closeDomains();if(d.id!==active)changeDomain(d.id,enabled,false)};
    return b;
  }
  if(!selected.length){
    const empty=node('button','选择词库方案');
    empty.id='chooseSchemes';
    empty.onclick=()=>settings(true);
    tabs.append(empty);
    updateKeyHint('settings');
  }else arrangeDomains(selected.map(tab));
  for(const [heading,filter] of [['常规方案',d=>!d.imported&&!d.auxiliary],['辅助方案',d=>!d.imported&&d.auxiliary],['用户安装',d=>d.imported]]){
    const items=all.filter(filter);
    if(!items.length)continue;
    const row=node('div',null,'domainRow'),options=node('div');
    row.append(node('strong',heading),options);
    choices.append(row);
    for(const d of items){
      const label=node('label'),toggle=node('input');
      label.dataset.domain=d.id;
      label.title=d.label+' · '+d.id+(d.table?' · 码长 '+d.maxLength:'');
      toggle.type='checkbox';toggle.value=d.id;toggle.checked=enabled.includes(d.id);
      toggle.onchange=()=>{
        const ids=Array.from(choices.querySelectorAll('input:checked'),item=>item.value);
        if(!ids.length){
          toggle.checked=true;$('domainNote').dataset.state='error';$('domainNote').textContent='请至少保留一个词库方案。';return;
        }
        if(!changeDomain(ids.includes(active)?active:enabled.find(id=>ids.includes(id))??ids[0],ids,true))toggle.checked=enabled.includes(d.id);
      };
      label.append(toggle,node('span',labelFor(d)));options.append(label);
    }
  }
}
function changeDomain(scope,enabled,open,op='domain'){
  if(loading||changingPaths||editing||quickSaving||organizationBusy())return;
  const reload=op==='rescan'||scope!==domain.id;
  if(reload&&guardSettings(()=>changeDomain(scope,enabled,open,op),'domain'))return false;
  if(reload)saveWorkspace();
  changingDomain=changingPaths=true;
  document.body.inert=true;
  document.body.setAttribute('aria-busy','true');
  $('domainNote').dataset.state='';
  $('domainNote').textContent=op==='rescan'?'正在扫描……':'正在更新……';
  post(op,{scope,schemes:enabled,open,revision});
  return true;
}
function finishDomainChange(){
  changingPaths=changingDomain=false;
  document.body.inert=false;
  document.body.removeAttribute('aria-busy');
}
function domainMessage(m){
  if(m.op==='sameCode'){
    if(m.scope==='quickCode'||m.scope==='editCode'){
      const item=readings.get(m.scope);
      if(!item||item.preview!==m.ticket||!item.input.isConnected||!domain.table)return true;
      const hits=m.result;
      const label=hits.total?'同码 '+number(hits.total)+' 条 · '+hits.rows.slice(0,5).map(r=>r.word+' '+rowMetric(r)).join('、'):'当前词库中无同码候选';
      item.holder.append(node('span',label,'samePreview'));
      return true;
    }
    if(m.ticket!==detailId||!domain.table)return true;
    const box=$('codePeers'),result=m.result;
    box.replaceChildren();
    box.hidden=false;
    box.append(node('h3','同码候选 · '+m.query+'（'+number(result.total)+'）'));
    for(const r of result.rows.slice(0,8)){
      const b=books[r.book],line=node('div',null,'peerCode');
      line.append(node('b',r.word),node('span',b.name+(b.enabled===false?' · 停用':'')),node('small',rowMetric(r)));
      line.title=r.word+' · '+bookCaption(b);
      box.append(line);
    }
    box.append(node('small',(result.total>8?'仅列前 8 条，':'')+(domain.natural?'按码表顺序显示。':'按文件权重排列，实际候选顺序可能不同。')));
    return true;
  }
  if(!m.domains)return false;
  const {active,enabled,all,notes}=m.domains;
  $('domainIssues').textContent=notes.join(' ');
  if(changingDomain){
    finishDomainChange();
    $('domainNote').dataset.state=m.domainError?'error':'ok';
    $('domainNote').textContent=m.domainError||($('domainNote').textContent==='正在扫描……'?'已识别 '+all.length+' 个方案，已开启 '+enabled.length+' 个。':'已保存');
    if(m.domainError)orgNote(m.domainError,'error');
  }
  domain=all.find(d=>d.id===active)??{id:'',label:'',codeLabel:'编码',example:''};
  document.body.dataset.domain=active;
  document.querySelector('#library h1').textContent=domain.label+'词库管理';
  document.querySelector('#analysis h1').textContent=domain.label+'词库对比';
  $('codeLabel').textContent=domain.codeLabel;
  showDomains(all,enabled,active);
  startupDomains(all,enabled,m.moved);
  if(m.moved){
    clearTimeout(timer);
    setTempCriteria();
    exact=false;sortState={sort:'',descending:false};
    for(const el of $('mode').children)el.setAttribute('aria-pressed',el.dataset.match==='contains');
    $('books').scrollTop=0;
    $('bookList').replaceChildren();$('other').replaceChildren();$('peers').replaceChildren();
    $('quickBook').replaceChildren();$('quickCode').value='';
    $('codePeers').hidden=true;
    $('orgStatus').hidden=true;
  }
  return !m.books;
}
function showPeers(row,b){
  $('codePeers').hidden=true;
  if(domain.table&&!b.isPhrase&&!recordMode()&&row.code)
    post('sameCode',{revision,ticket:detailId,query:row.code});
}
function previewPeers(item){
  if(!domain.table)return;
  clearTimeout(item.timer);
  item.holder.querySelector('.samePreview')?.remove();
  const query=item.input.value.trim(),ticket=item.preview=++requestId;
  if(!query||query.length>domain.maxLength)return;
  item.timer=setTimeout(()=>{
    if(item.input.isConnected&&readings.get(item.input.id)===item)
      post('sameCode',{revision,ticket,query,scope:item.input.id});
  },130);
}
