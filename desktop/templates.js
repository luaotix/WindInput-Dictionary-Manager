const Templates=(()=>{
  const M=PhraseModel;
  let data={templates:[],defaults:{},recent:[]},error='',queued=0,queue=Promise.resolve();
  const all=()=>[...data.templates,...M.builtins];
  const find=id=>all().find(t=>t.id===id);
  const key=identity=>rootKey+'/'+identity;
  const defaultId=b=>b?find(data.defaults[key(b.identity)])?.id||'':'';
  function load(m){
    if(!m.templateData&&!m.templateError)return;
    try{
      if(m.templateError)throw Error(m.templateError);
      const d=JSON.parse(m.templateData),ids=new Set();
      if(!Array.isArray(d.templates)||!Array.isArray(d.recent)||!d.defaults||Array.isArray(d.defaults)||
          typeof d.defaults!=='object'||!d.recent.every(id=>typeof id==='string')||
          !Object.values(d.defaults).every(id=>typeof id==='string'))throw Error();
      for(const t of d.templates){
        M.upgrade(t);
        if(!/^user-[a-z0-9-]+$/.test(t.id)||ids.has(t.id)||typeof t.name!=='string'||typeof t.body!=='string'||
          typeof t.description!=='string'||!Array.isArray(t.fields)||t.fields.some(f=>typeof f.name!=='string'||
            typeof f.initial!=='string'||!Array.isArray(f.options)||!f.options.every(s=>typeof s==='string'))||
            new Set(t.fields.map(f=>f.name)).size!==t.fields.length||M.check(t))throw Error();
        ids.add(t.id);
      }
      data=d;
    }catch(e){error='无法读取个人模板，原文件已保留。'+e.message}
  }
  // 模板和分库默认值共用快照。宿主再核对磁盘版本，其他窗口的改动不会被覆盖。
  function update(change){
    queued++;
    const work=queue.then(async()=>{
      if(error)throw Error(error);
      const next=structuredClone(data);
      change(next);
      const options=JSON.stringify(next);
      if(options===JSON.stringify(data))return;
      if(options.length>1048576)throw Error('模板总长度超过限制，请缩短模板内容。');
      await send('templates',{options});
      data=next;
    }).finally(()=>queued--);
    queue=work.catch(()=>{});
    return work;
  }
  function select(id,current,ordinary){
    const el=node('select',null,'wt-input');
    el.id=id;
    el.add(new Option(ordinary,''));
    const groups=new Map();
    for(const t of all()){
      const label=t.group||'我的模板';
      if(!groups.has(label)){
        const group=node('optgroup');group.label=label;el.append(group);groups.set(label,group);
      }
      groups.get(label).append(new Option(t.name,t.id));
    }
    el.value=find(current)?current:'';
    return el;
  }
  function librarySelect(body,b){
    const label=node('label','默认模板'),el=select('libraryTemplate',defaultId(b),'普通短语');
    label.htmlFor=el.id;
    body.append(label,el);
    if(error){el.disabled=true;body.append(node('p',error))}
    return el;
  }
  function bindDefault(identity,id,old){
    const k=key(identity),previous=key(old);
    return update(d=>{
      if(old)delete d.defaults[previous];
      if(identity){
        if(id)d.defaults[k]=id;
        else delete d.defaults[k];
      }
    });
  }
  async function saveDefault(b,id){
    $('organizer').inert=true;
    try{
      await bindDefault(b.identity,id);
      $('organizer').close();
      $('notice').textContent='已保存「'+b.name+'」的默认模板';
      $('notice').hidden=false;
    }catch(e){$('organizerError').textContent=e.message}
    finally{$('organizer').inert=false}
  }
  function librarySaved(change,old,id){
    if(!['createLibrary','renameLibrary','deleteLibrary','phraseSettings'].includes(change.action))return;
    if(change.action==='phraseSettings'&&id===undefined)return;
    const b=change.action==='phraseSettings'?books.find(b=>b.identity===old):
      books.find(b=>b.origin==='phraseLib'&&b.phraseSource.id===change.name);
    if(change.action==='renameLibrary')id=data.defaults[key(old)];
    if(!id&&!data.defaults[key(old)]&&!data.defaults[key(b?.identity)])return;
    bindDefault(b?.identity,id,change.action==='createLibrary'?null:old)
      .catch(e=>warn('分库已保存，默认模板未更新。'+e.message,'error'));
  }
  const button=(label,action,cls='wt-btn quiet link')=>{
    const b=node('button',label,cls);b.type='button';b.onclick=action;return b;
  };
  function dialog(title){
    const box=$('templateDialog'),head=node('div',null,'line'),h=node('h2',title);
    h.id='templateDialogTitle';
    const x=button('',()=>box.close());x.append(icon('close'));x.setAttribute('aria-label','关闭');
    head.append(h,x);box.replaceChildren(head);
    box.onkeydown=e=>e.stopPropagation();
    box.showModal();
    return box;
  }
  function insert(input,text,start=input.selectionStart,end=input.selectionEnd){
    input.focus();
    input.setRangeText(text,start,end,'end');
    input.dispatchEvent(new Event('input',{bubbles:true}));
  }
  function insertMenu(input){
    const start=input.selectionStart,end=input.selectionEnd;
    const context=PhraseSource.scan(input.value.slice(0,start));
    const d=dialog('语法参考'),q=node('input',null,'wt-input'),list=node('div',null,'tplInserts autoScroll');
    q.placeholder='搜索明天、剪贴板、函数或变量';q.setAttribute('aria-label','查找语法');
    const info=node('p','选中一项查看示例，点「插入」放到光标处。');
    const detail=node('div',null,'tplInsertDetail'),sample=node('code'),put=button('插入',()=>{},'wt-btn primary');
    detail.append(info,sample,put);
    d.append(q,list,detail);
    const items=[...M.inserts.map(i=>({...i,group:'常用 · '+i.category,example:i.value,description:'在清风中输入编码时取值。'})),
      ...PhraseSyntax.entries.filter(t=>t.kind!=='slot')];
    function inspect(item,b){
      list.querySelector('[aria-pressed=true]')?.setAttribute('aria-pressed','false');
      b.setAttribute('aria-pressed','true');
      let value=item.example;
      if(context.call&&!context.quoted){
        if(item.call)value=item.call;
        else if(/^\{[a-z].*\)\}$/.test(value))value=value.slice(1,-1);
        else if(item.key==='prefix'||item.key==='on_error')value=item.signature;
      }
      sample.textContent=value;
      info.textContent=(item.signature?item.signature+'　':'')+item.description;
      put.onclick=()=>{d.close();insert(input,value,start,end)};
    }
    function show(){
      list.replaceChildren();
      let last;
      const text=q.value.trim().toLowerCase();
      const matches=items.filter(t=>PhraseSyntax.search(t,text));
      const exact=t=>t.key&&t.key===q.value.trim()?2:t.key&&t.key.toLowerCase()===text?1:0;
      if(text)matches.sort((a,b)=>exact(b)-exact(a));
      for(const t of matches){
        if(last!==t.group)list.append(node('h3',t.group));
        last=t.group;
        const b=button(t.name,()=>inspect(t,b),'tplEntry');
        b.append(node('code',t.key||t.value));list.append(b);
        if(t===matches[0])inspect(t,b);
      }
      detail.hidden=!last;
      if(!last)list.append(node('p','没有匹配的语法'));
      list.scrollTop=0;
    }
    q.oninput=show;
    q.onkeydown=e=>{if(e.key==='Enter'&&!e.isComposing&&e.keyCode!==229){e.preventDefault();if(!detail.hidden)put.click()}};
    show();q.focus();
  }
  function editor({word,code,target,weight,position,enabled,first},opts){
    const b=books[target?target.value:first.book],adding=!!target;
    if(target){
      const dest=node('div',null,'tplSelectRow'),caption=target.previousElementSibling;
      caption.textContent='分库';
      caption.before(dest);dest.append(caption,target);
    }
    let id=first?'':opts?.template??defaultId(b),current;
    if(opts?.again){code.value='';weight.value=opts.weight;position.value=opts.position;enabled.value=opts.enabled}
    const label=word.previousElementSibling,raw=node('div',null,'tplRaw');
    const menu=select('templateSelect',id,'普通短语');
    menu.setAttribute('aria-label','选择短语模板');
    const row=node('div',null,'tplSelectRow'),title=node('label','模板');
    title.htmlFor=menu.id;row.append(title,menu);
    code.previousElementSibling.before(row);
    code.placeholder='用英文字母，例如 shd';
    const head=node('div',null,'tplLine'),hint=node('div',null,'tplHint');
    const browse=button('浏览',async()=>{
      const el=source.range('2');
      if(!el)return;
      try{
        const path=await send('templatePath',{scope:current.id==='folder'?'folder':'file'});
        if(path&&word.isConnected){source.select(el);insert(word,M.escape(path))}
      }catch(e){$('failure').textContent=e.message}
    });
    head.append(label,browse,button('语法参考',()=>insertMenu(word)));
    word.before(raw);raw.append(head,word,hint);
    word.rows=4;
    $('saveNext').hidden=!adding;
    const drafts=new Map([['',{text:word.value}]]);
    if(opts?.text!==undefined)drafts.set(id,{text:opts.text});
    const source=PhraseSource.attach(word,x=>{
      const detail=x?PhraseSource.explain(x,current):'';
      hint.textContent=detail?(x.slot?'Tab 切换　'+detail:detail):guidance();
      browse.hidden=!['file','folder','run'].includes(id)||!source.range('2');
    });
    function guidance(){
      if(!current)return '';
      return M.slots(word.value).length?'直接替换编号，Tab 下一处，Shift+Tab 上一处。':'';
    }
    function read(previewOnly){
      const pending=current&&M.slots(word.value)[0];
      if(!pending)return word.value;
      if(previewOnly)return '';
      source.select(source.range(pending));
      $('failure').textContent='原文中还有 '+M.tag(pending)+'，替换后即可保存。';
      return null;
    }
    function initialText(t){
      return t?t.group?t.body:M.render(t,new Map(),true):'';
    }
    function switchTo(next,initial=false){
      if(!initial)drafts.set(id,{text:word.value,ranges:source.snapshot()});
      id=next;current=find(id);menu.value=current?id:'';
      const draft=drafts.get(id);
      label.textContent=current?'短语原文':'短语内容';
      raw.classList.toggle('tplCode',!!current);
      menu.title=current?.description||'';
      word.value=draft?.text??initialText(current);
      source.reset(!!current,draft?.ranges);
      hint.textContent=guidance();
      browse.hidden=!['file','folder','run'].includes(id)||!source.range('2');
      if(!initial&&addition)scheduleAdditionCheck();
    }
    switchTo(id,true);
    let followLibrary=!opts;
    menu.onchange=()=>{followLibrary=false;switchTo(menu.value)};
    if(target)target.addEventListener('change',()=>{
      if(followLibrary&&word.value===initialText(current))switchTo(defaultId(books[target.value]));
    });
    function tab(e){
      if(e.isComposing||e.keyCode===229||e.altKey||e.metaKey)return;
      if(e.key==='Tab'&&!e.ctrlKey){
        const inputs=addition?.inputs()??[code],index=inputs.indexOf(e.target);
        if(e.target===word){
          if(source.jump(e.shiftKey))e.preventDefault();
          else if(e.shiftKey){e.preventDefault();inputs.at(-1).focus()}
        }else if(index>=0){
          const next=inputs[index+(e.shiftKey?-1:1)];
          if(next){e.preventDefault();next.focus()}
          else if(!e.shiftKey){e.preventDefault();word.focus();source.jump(false,true)}
        }
      }
      if(adding&&e.key==='Enter'&&e.ctrlKey&&!e.shiftKey&&!e.repeat&&!Object.values(bindings).includes('Ctrl+Enter')){
        e.preventDefault();$('saveNext').click();
      }
    }
    if(adding)$('saveNext').title=Object.values(bindings).includes('Ctrl+Enter')?'保存并继续':'保存并继续（Ctrl+Enter）';
    $('fields').addEventListener('keydown',tab);
    unbind=()=>$('fields').removeEventListener('keydown',tab);
    return {read};
  }
  let unbind=null,again=false,submittedForm=null;
  function resetEditor(){
    unbind?.();unbind=null;
    $('saveNext').hidden=true;
  }
  function submitted(){
    submittedForm={again,template:$('templateSelect').value,weight:$('editWeight').value,
      position:$('phrasePosition').value,enabled:$('phraseEnabled').value,target:pendingAdd.target};
  }
  function afterSave(m){
    const saved=submittedForm;
    submittedForm=null;
    if(!saved||!m.status||m.moved)return;
    if(saved.again&&books[+scope]?.identity===saved.target&&books[+scope].editable){
      openEditor('add',[],null,saved);
      $('notice').hidden=false;
    }
  }
  $('saveNext').onclick=()=>{
    if($('apply').disabled||saving)return;
    again=true;
    try{saveEditor()}finally{again=false}
  };
  new MutationObserver(()=>$('saveNext').disabled=$('apply').disabled)
    .observe($('apply'),{attributes:true,attributeFilter:['disabled']});
  return {all,find,defaultId,librarySelect,saveDefault,librarySaved,button,dialog,insert,insertMenu,editor,
    resetEditor,submitted,saveFailed:()=>submittedForm=null,afterSave,load,update,
    get data(){return data},get error(){return error},get writing(){return queued>0}};
})();
