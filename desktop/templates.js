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
    const d=dialog('插入功能'),q=node('input',null,'wt-input'),list=node('div',null,'tplInserts');
    q.placeholder='搜索日期、剪贴板或函数';q.setAttribute('aria-label','查找功能');
    d.append(q,node('p','点击一项插入到光标处。清风会在输入时取值，例如「明天」每天都会变。'),list);
    function show(){
      list.replaceChildren();
      let last;
      for(const {name,value,category} of M.inserts){
        if(!(name+value+category).toLowerCase().includes(q.value.trim().toLowerCase()))continue;
        if(last!==category)list.append(node('h3',category));
        last=category;
        const b=button(name,()=>{d.close();insert(input,value,start,end)},'');
        b.append(node('code',value));list.append(b);
      }
      if(!last)list.append(node('p','没有匹配的功能'));
      list.scrollTop=0;
    }
    q.oninput=show;
    q.onkeydown=e=>{if(e.key==='Enter'&&!e.isComposing&&e.keyCode!==229){e.preventDefault();list.querySelector('button')?.click()}};
    show();q.focus();
  }
  function inputFor(f,index,initial){
    const item=node('div',null,'tplItem'),label=node('label',f.name),row=node('div',null,'tplInput');
    const el=node(f.type==='choice'?'select':['multi','list'].includes(f.type)?'textarea':'input',null,'wt-input');
    label.htmlFor=el.id='templateValue'+index;
    label.prepend(node('span',M.tag(f.slot),'tplChip'));
    if(f.type==='choice')for(const o of f.options)el.add(new Option(o,o));
    else{el.spellcheck=false;el.autocomplete='off';el.maxLength=10000}
    if(f.type==='number')el.inputMode='numeric';
    if(f.type==='list')el.placeholder='每行一项，按行排列候选';
    el.value=initial??f.initial;
    row.append(el);
    if(['file','folder'].includes(f.type)){
      const browse=button('浏览',async()=>{
        try{
          const path=await send('templatePath',{scope:f.type});
          if(path&&el.isConnected){el.value=path;el.dispatchEvent(new Event('input',{bubbles:true}));el.focus()}
        }catch(e){$('failure').textContent=e.message}
      },'wt-btn control');
      row.append(browse);
    }
    item.append(label,row);
    if(f.type==='list'){
      const tools=node('div',null,'tplListTools');
      function arrange(action){
        const lines=el.value.split('\n'),i=el.value.slice(0,el.selectionStart).split('\n').length-1;
        let to=i;
        if(action==='add'){to=i+1;lines.splice(to,0,'')}
        else if(action==='remove'){lines.splice(i,1);to=Math.max(0,Math.min(i,lines.length-1))}
        else{
          to=i+action;
          if(to<0||to>=lines.length)return;
          [lines[i],lines[to]]=[lines[to],lines[i]];
        }
        el.value=lines.join('\n');
        const offset=lines.slice(0,to).reduce((sum,s)=>sum+s.length+1,0);
        el.focus();el.setSelectionRange(offset,offset+(lines[to]?.length||0));
        el.dispatchEvent(new Event('input',{bubbles:true}));
      }
      for(const [label,action] of [['加一行','add'],['上移',-1],['下移',1],['移除','remove']])
        tools.append(button(label,()=>arrange(action)));
      item.append(tools);
    }
    return {item,el};
  }
  function editor({word,code,target,weight,position,enabled,first},opts){
    const b=books[target?target.value:first.book],adding=!!target;
    if(target){
      const dest=node('div',null,'tplSelectRow'),caption=target.previousElementSibling;
      caption.textContent='分库';
      caption.before(dest);dest.append(caption,target);
    }
    let id=opts?.template??defaultId(b),recovered;
    if(first){
      id='';
      for(const t of [find(defaultId(b)),...all()].filter(Boolean)){
        recovered=M.match(t,word.value);
        if(recovered&&t.id==='web'&&!/^https?:\/\//i.test(recovered.get('网址'))&&t.id!==defaultId(b)){recovered=null;continue}
        if(recovered){id=t.id;break}
      }
    }
    if(opts?.again){code.value='';weight.value=opts.weight;position.value=opts.position;enabled.value=opts.enabled}
    const label=word.previousElementSibling,form=node('div',null,'tplValues'),raw=node('div',null,'tplRaw');
    const menu=select('templateSelect',id,'普通短语');
    menu.setAttribute('aria-label','选择短语模板');
    const row=node('div',null,'tplSelectRow'),title=node('label','模板');
    title.htmlFor=menu.id;row.append(title,menu);
    code.previousElementSibling.before(row);
    code.placeholder='用英文字母，例如 shd';
    const insertButton=button('插入功能',()=>insertMenu(word));
    const plainHead=node('div',null,'tplLine');
    word.before(raw);plainHead.append(label,insertButton);raw.append(plainHead,word);
    const hint=node('div',null,'tplHint'),status=node('div',null,'tplCustom');
    const restore=button('还原模板',()=>{
      if(independent){
        alternate=word.value;refresh();
      }else{
        word.value=alternate;alternate=null;syncSource();
      }
      word.focus();if(addition)scheduleAdditionCheck();
    });
    status.append(node('span'),restore);
    raw.before(hint,form);raw.append(status);
    $('saveNext').hidden=!adding;
    const drafts=new Map([['',{text:word.value}]]);
    if(recovered)drafts.set(id,{values:recovered,text:word.value});
    let current,inputs=[],independent=false,alternate=null,repeat=null;
    const values=()=>new Map(inputs.map(([f,el])=>[f.name,el.value]));
    function read(previewOnly){
      if(!current)return word.value;
      // 原文始终可编辑。切换焦点不做校验，保存时才拦截未替换的编号。
      function reject(message,el){
        if(!previewOnly){$('failure').textContent=message;el.focus()}
        return previewOnly?'':null;
      }
      if(independent){
        const pending=current.fields.find(f=>word.value.includes(M.tag(f.slot)));
        if(pending)return reject('原文中还有 '+M.tag(pending.slot)+'，请替换后保存。',word);
        return word.value;
      }
      for(const [f,el] of inputs){
        if(!el.value.length||(f.type==='list'&&!el.value.trim()))
          return reject('请补全 '+M.tag(f.slot)+'「'+f.name+'」。',el);
        if(f.type==='number'&&(!/^-?\d+$/.test(el.value)||current.id==='keys'&&(+el.value<0||+el.value>5000)||current.id==='last'&&+el.value<1))
          return reject(current.id==='keys'?'等待时间应为 0 到 5000 毫秒。':current.id==='last'?'序号应为正整数。':'请填写整数。',el);
      }
      return word.value;
    }
    function link(detached){
      independent=detached;
      form.inert=detached;
      status.hidden=!detached&&alternate===null;
      status.firstChild.textContent=detached?'格式已改变，按原文保存。':'已恢复模板。';
      restore.textContent=detached?'还原模板':'撤销还原';
    }
    function refresh(){
      if(!current)return;
      repeat=null;
      link(false);
      word.value=M.render(current,values(),true);
    }
    function syncSource(){
      if(!current)return;
      const matched=M.match(current,word.value,true);
      link(!matched);
      if(matched)for(const [f,el] of inputs)el.value=matched.get(f.name);
    }
    // 点选重复编号后，只联动这段选区。改动编号外的文字立即停止联动。
    function sourceChanged(e){
      if(e.isComposing)return;
      alternate=null;
      if(repeat){
        const {sections,index,start,end}=repeat;
        const text=word.value;
        if(!text.startsWith(start)||!text.endsWith(end)||text.length<start.length+end.length)repeat=null;
        else{
          const value=text.slice(start.length,text.length-end.length);
          if(value&&value.length*(sections.length-1)<=10000){
            const raw=sections.join(value);
            if(raw!==text&&raw.length<=10000&&M.match(current,raw,true)){
              const caret=word.selectionStart-start.length;
              repeat.start=sections.slice(0,index+1).join(value);
              repeat.end=sections.slice(index+1).join(value);
              word.value=raw;
              word.setSelectionRange(repeat.start.length+caret,repeat.start.length+caret);
            }
          }
        }
      }
      syncSource();
    }
    word.oninput=sourceChanged;
    word.addEventListener('compositionend',sourceChanged);
    word.onblur=()=>repeat=null;
    function markers(){
      return [...word.value.matchAll(/__(\d+)__/g)].filter(m=>current?.fields.some(f=>f.slot===m[1]));
    }
    function selectMarker(m){
      repeat=null;
      if(!m)return;
      const start=word.value.slice(0,m.index),end=word.value.slice(m.index+m[0].length);
      const sections=word.value.split(m[0]);
      if(!independent&&sections.length>2&&current.body.split(m[0]).length===sections.length)
        repeat={sections,index:start.split(m[0]).length-1,start,end};
      word.setSelectionRange(m.index,m.index+m[0].length);
    }
    word.onclick=()=>{
      if(current&&word.selectionStart===word.selectionEnd)
        selectMarker(markers().find(m=>word.selectionStart>=m.index&&word.selectionStart<m.index+m[0].length));
    };
    function switchTo(next,initial=false){
      if(!initial)drafts.set(id,{text:word.value,values:values(),independent,alternate});
      id=next;current=find(id);menu.value=current?id:'';
      const draft=drafts.get(id);
      inputs=[];repeat=null;form.replaceChildren();hint.textContent='';
      label.textContent=current?'短语原文':'短语内容';
      word.title=current?'点击编号可直接替换，按 Tab 跳到下一个编号。':'';
      word.rows=current?2:4;raw.classList.toggle('tplCode',!!current);
      form.hidden=!current?.fields.length;
      alternate=draft?.alternate??null;
      link(!!draft?.independent);
      if(current){
        for(const [i,f] of current.fields.entries()){
          const {item,el}=inputFor(f,i,draft?.values?.get(f.name));
          if(!el.value&&current.sample?.[i]&&!el.placeholder)el.placeholder='例如 '+current.sample[i];
          inputs.push([f,el]);form.append(item);
        }
        menu.title=current.description;
        hint.textContent=inputs.length?'':current.description;
        if(draft)word.value=draft.text;
        else refresh();
      }else{menu.title='';word.value=draft?.text??''}
      if(!initial&&addition)scheduleAdditionCheck();
    }
    switchTo(id,true);
    form.oninput=form.onchange=()=>{alternate=null;refresh()};
    let followLibrary=!opts;
    menu.onchange=()=>{followLibrary=false;switchTo(menu.value)};
    if(target)target.addEventListener('change',()=>{
      if(followLibrary&&!independent&&(!current?!word.value:inputs.every(([f,el])=>el.value===f.initial)))
        switchTo(defaultId(books[target.value]));
    });
    // 编码行仍支持 Enter 追加编码；Tab 直接到正文或下一个填写项。
    function jump(e,back){
      if(e.key!=='Tab'||e.altKey||e.ctrlKey||e.isComposing)return;
      if(e.target===word&&current){
        const next=back?markers().reverse().find(m=>m.index<word.selectionStart):markers().find(m=>m.index>=word.selectionEnd);
        if(next){e.preventDefault();selectMarker(next);return}
      }
      const fields=independent?[word]:[...inputs.map(([,el])=>el),word];
      const all=[...(addition?.inputs()??[code]),...fields],to=all[all.indexOf(e.target)+(back?-1:1)];
      if(to){
        e.preventDefault();to.focus();
        if(to===word&&current)selectMarker(markers()[0]);
      }
    }
    const tab=e=>{
      if(e.key==='Tab'&&[...(addition?.inputs()??[code]),word,...inputs.map(([,el])=>el)].includes(e.target))jump(e,e.shiftKey);
      if(adding&&e.key==='Enter'&&e.ctrlKey&&!e.altKey&&!e.shiftKey&&!e.isComposing&&e.keyCode!==229&&!e.repeat&&
          !Object.values(bindings).includes('Ctrl+Enter')){
        e.preventDefault();$('saveNext').click();
      }
    };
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
