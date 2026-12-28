// 一页浏览和管理模板。列表中的用法示例只作说明，不会执行命令。
const TemplateStudio=(()=>{
  const T=Templates,M=PhraseModel,{button}=T;
  const studio=$('templateStudio'),notice=$('templateNotice'),query=$('templateQuery');
  const list=$('templateList'),detail=$('templateDetail');
  let draft=null,original='';
  function action(id,title,callback,cls='wt-btn control'){
    const b=button(title,callback,cls);b.id=id;return b;
  }
  function open(){
    if(loading||editing||organizationBusy())return;
    switchPage('templates');notice.textContent=T.error;
    query.value='';show();query.focus();
  }
  function back(){
    if(draft){cancelEdit();return}
    switchPage('browse');
    if(!$('templateOpen').hidden)$('templateOpen').focus();
    recordView();
  }
  const S=PhraseSyntax,nav=$('templateNav'),compact=$('templateCompact'),trials=new Map();
  let reference=false;
  const chosen=['',''];
  function show(){
    const q=query.value.toLowerCase().trim();
    const examples=T.all().filter(t=>!q||[t.name,t.body,t.group,t.description,t.code,t.effect,t.help,...t.fields.map(f=>f.name),...t.sample||[]]
      .join(' ').toLowerCase().includes(q));
    const refs=S.entries.filter(t=>S.search(t,q));
    // 同时查两栏。精确函数名和变量名排在提到它们的条目前面。
    if(q)refs.sort((a,b)=>rank(b)-rank(a));
    function rank(t){return t.key===query.value.trim()?2:t.key.toLowerCase()===q?1:0}
    if(q&&(!refs.length||!examples.length))reference=!!refs.length;
    for(const [id,label,rows,on] of [['templateBrowse','模板与示例',examples,!reference],['templateReference','语法参考',refs,reference]]){
      const b=$(id);
      b.setAttribute('aria-pressed',String(on));b.disabled=!rows.length;
      b.textContent=label+(q?' '+rows.length:'');
    }
    list.replaceChildren();compact.replaceChildren();detail.replaceChildren();
    const items=reference?refs:examples;
    compact.disabled=!items.length;
    compact.onchange=()=>inspect(items[compact.selectedIndex]);
    if(!reference&&!q&&!T.data.templates.length)list.append(node('h3','我的模板'),node('p','还没有自建模板'));
    let group;
    for(const t of items){
      const title=reference?t.group:t.group?'预制示例 · '+t.group:'我的模板';
      if(group?.label!==title){
        list.append(node('h3',title));
        group=node('optgroup');group.label=title;compact.append(group);
      }
      const b=button(t.name,()=>inspect(t),'tplEntry');
      b.dataset.template=t.id;b.title=t.name;
      if(reference&&t.signature.startsWith(t.key))b.prepend(node('code',t.key));
      group.append(new Option(reference&&t.signature.startsWith(t.key)?t.key+'　'+t.name:t.name,t.id));
      list.append(b);
    }
    if(!items.length){
      compact.add(new Option('没有匹配项'));
      list.append(node('p','没有找到匹配项'));
      detail.append(node('p','试试「日期」「剪贴板」或「打开网址」。'));return;
    }
    const last=items.find(t=>t.id===chosen[+reference]);
    inspect(reference&&rank(items[0])?items[0]:last||items[0]);
    list.scrollTop=0;
    list.querySelector('[aria-pressed=true]')?.scrollIntoView({block:'nearest'});
  }
  $('templateReference').onclick=()=>{reference=true;show()};
  $('templateBrowse').onclick=()=>{reference=false;show()};
  function docs(label,scope){
    return button(label+' ↗',async()=>{
      try{await send('templateDocs',{scope})}catch(e){notice.textContent=e.message}
    });
  }
  function effect(text,t){
    // 只说明字面量的含义。动态取值和复杂命令沿用示例说明，不访问剪贴板、网络或系统。
    const m=/^\$CC1?\(\s*"((?:\\.|[^"$\\{])*)"\s*,\s*(type|clip\.copy|open)\(\s*"((?:\\.|[^"$\\{])*)"\s*\)\s*\)$/.exec(text);
    const prefix='输入 '+(t.code||'abc')+'  →  ';
    if(m&&!M.slots(text).length){
      const verb={type:'输入','clip.copy':'复制',open:'打开'}[m[2]];
      return prefix+'候选显示「'+M.unescape(m[1])+'」  →  选中后'+verb+'「'+M.unescape(m[3])+'」';
    }
    return t.effect&&text===M.example(t)?prefix+t.effect:'';
  }
  function inspect(t){
    const ref=!!t.key,own=!t.group;
    chosen[+reference]=t.id;
    compact.value=t.id;
    for(const b of list.querySelectorAll('[data-template]'))b.setAttribute('aria-pressed',String(b.dataset.template===t.id));
    detail.replaceChildren();
    const initial=ref?t.example:M.example(t);
    const body=textBox('templateExample','可编辑的短语原文',trials.get(t.id)??initial,true);
    body.maxLength=10000;body.rows=2;
    const canAdd=books.some(b=>b.isPhrase&&b.editable);
    function apply(withText){
      const opts={template:ref?'':t.id};
      if(withText)opts.text=body.value;
      if(ref&&t.kind==='slot'){edit({name:'自定义短语',body:body.value},true);return}
      if(phraseMode())switchPage('browse');else choose('phraseUsers');
      openEditor('add',[],null,opts);
      if(withText&&editing)trials.delete(t.id);
    }
    const head=node('div',null,'tplHeading'),controls=node('div',null,'tplActions');
    const use=action('templateUse','',()=>apply(ref||trials.has(t.id)),'wt-btn primary');
    const copy=action('templateCopy',own?'复制':'复制后修改',()=>edit(t,true),'wt-btn quiet link');
    if(own)controls.append(action('templateEdit','编辑',()=>edit(t)),copy,action('templateDelete','删除',()=>remove(t),'wt-btn quiet dangerLink'));
    else if(!ref)controls.append(copy);
    controls.append(use);head.append(node('h2',t.name),controls);
    detail.append(head);
    if(ref)detail.append(node('code',t.signature,'tplSignature'));
    if(t.description)detail.append(node('p',t.description,'tplIntro'));
    const bar=node('div',null,'tplLine');
    const restore=button('还原',()=>{body.value=initial;source.reset();paint();body.focus()});
    const asIs=action('templateAsIs','用示例添加',()=>apply(true),'wt-btn quiet link');
    asIs.disabled=!canAdd;
    bar.append(caption(body,own?'模板原文':'短语示例'),restore,asIs);
    const result=node('p',null,'tplResult'),guide=node('div',null,'tplReading');
    const note=node('p',null,'tplTip'),links=node('div',null,'tplLinks');
    const meaning=node('p',null,'tplMeaning');
    detail.append(bar,body,meaning,result,guide,note);
    if(ref){
      for(const s of t.notes.split('\n').filter(Boolean))detail.append(node('p',s));
    }else if(t.help&&t.id!=='type')detail.append(node('p',t.help,'tplTip'));
    if(!ref&&!own){
      const related=M.builtins.filter(x=>x.id!==t.id&&x.group===t.group&&list.querySelector('[data-template="'+x.id+'"]')).slice(0,3);
      if(related.length){
        const more=node('div',null,'tplLinks');
        more.append(node('span','相关示例'));
        for(const x of related)more.append(button(x.name,()=>{inspect(x);list.querySelector('[aria-pressed=true]').scrollIntoView({block:'nearest'})}));
        detail.append(more);
      }
    }
    links.append(docs('清风命令短语','phrases'),docs('命令直通车','commands'));
    detail.append(links);
    function mark(x){
      for(const row of guide.querySelectorAll('button'))row.setAttribute('aria-pressed',String(row.dataset.key===(x?.slot||x?.ref?.key)));
      meaning.textContent=x?.param?PhraseSource.explain(x,t):'';
    }
    const source=PhraseSource.attach(body,mark);
    function paint(){
      const changed=body.value!==initial;
      if(changed)trials.set(t.id,body.value);else trials.delete(t.id);
      restore.hidden=!changed;
      asIs.hidden=ref||own||changed||!t.fields.length;
      use.disabled=!canAdd||!body.value.trim();
      use.textContent=ref&&t.kind==='slot'?'新建模板':changed?'用原文添加':ref?'用示例添加':'使用模板';
      result.textContent=effect(body.value,t);
      guide.replaceChildren();
      const seen=new Set();
      for(const x of source.tokens){
        const key=x.slot||x.ref.key;
        if(seen.has(key)||ref&&key===t.key||seen.size===8)continue;
        seen.add(key);
        const b=button('',()=>source.select(x),'tplExplain');
        b.dataset.key=key;
        const name=x.slot?M.tag(x.slot):key;
        const explanation=x.slot?PhraseSource.explain(x,t).slice(name.length).trim():x.ref.description;
        b.append(node('code',name),node('span',explanation));guide.append(b);
      }
      if(seen.size)guide.prepend(node('h3','读懂原文'));
      note.textContent=changed?'这里的改动仅供试写。点「'+use.textContent+'」继续，原模板保持不变。':
        own?'直接替换编号，Tab 切换。点「编辑」可修改模板本身。':
        ref?'可在上方试改原文。WDM 不会执行示例。':
        t.fields.length?'点原文里的函数或参数看说明。点「使用模板」后按 Tab 替换编号。':'示例可以直接修改，WDM 不会执行命令。';
    }
    source.reset();paint();
    body.addEventListener('input',e=>{if(!e.isComposing)paint()});
    body.addEventListener('compositionend',paint);
    body.addEventListener('keydown',e=>{
      if(e.key==='Tab'&&!e.ctrlKey&&!e.altKey&&!e.isComposing&&source.jump(e.shiftKey))e.preventDefault();
    });
    detail.scrollTop=0;
  }
  function ask(title,message,label,ok){
    const d=T.dialog(title),controls=node('div',null,'tplActions');
    controls.append(button('取消',()=>d.close(),'wt-btn control'),action('templateConfirm',label,()=>{d.close();ok()},'wt-btn danger'));
    d.append(node('p',message),controls);controls.firstChild.focus();
  }
  function remove(t){
    const count=Object.values(T.data.defaults).filter(id=>id===t.id).length;
    ask('删除「'+t.name+'」？','已生成的短语会保留。'+(count?count+' 个分库将恢复为普通短语。':''),'删除模板',async()=>{
      try{
        await T.update(d=>{
          d.templates=d.templates.filter(x=>x.id!==t.id);
          d.recent=d.recent.filter(id=>id!==t.id);
          for(const [k,id] of Object.entries(d.defaults))if(id===t.id)delete d.defaults[k];
        });
        trials.delete(t.id);show();
      }catch(e){notice.textContent=e.message}
    });
  }
  function textBox(id,label,value,multi=false){
    const el=node(multi?'textarea':'input',null,'wt-input');
    el.id=id;el.value=value;el.spellcheck=false;el.autocomplete='off';el.setAttribute('aria-label',label);
    return el;
  }
  function caption(el,title){
    const label=node('label',title);label.htmlFor=el.id;return label;
  }
  function edit(t,copy=false){
    if(draft)return;
    const id=t&&!copy?t.id:'user-'+Array.from(crypto.getRandomValues(new Uint32Array(4))).join('-');
    draft={id,name:t?(copy?t.name+' · 副本':t.name):'',description:copy?'':t?.description||'',
      body:t?.body||'',fields:t?.group?[]:structuredClone(t?.fields||[])};
    original=JSON.stringify(snapshot());notice.textContent=T.error;
    detail.hidden=true;studio.hidden=false;
    $('sidebar').inert=nav.inert=query.disabled=$('templateNew').disabled=true;
    const head=node('div',null,'tplHeading'),controls=node('div',null,'tplActions');
    controls.append(action('templateCancel','取消',cancelEdit,'wt-btn quiet link'),action('templateSave','保存模板',save,'wt-btn primary'));
    head.append(node('h2',t&&!copy?'编辑模板':'新建模板'),controls);
    const name=textBox('templateName','模板名称',draft.name),body=textBox('templateBody','模板内容',draft.body,true);
    name.placeholder='例如 工作回复';name.maxLength=64;
    body.placeholder='例如 $CC("__1__", type("__2__"))';body.maxLength=10000;
    const line=node('div',null,'tplLine');
    const create=action('makeField','',()=>{
      const used=M.slots(body.value);
      let n=1;
      while(used.includes(String(n)))n++;
      T.insert(body,M.tag(n));
    },'wt-btn quiet link');
    line.append(caption(body,'短语原文'),create,button('语法参考',()=>T.insertMenu(body)));
    const note=node('p',null,'tplTip');
    const example=button('试用简称回复示例',()=>T.insert(body,M.builtins[0].body,0,body.value.length));
    studio.replaceChildren(head,caption(name,'模板名称'),name,line,body,note,example);
    const source=PhraseSource.attach(body);
    source.reset(false);
    name.oninput=()=>draft.name=name.value;
    function paint(){
      draft.body=body.value;
      const ids=M.slots(body.value);
      let n=1;
      while(ids.includes(String(n)))n++;
      create.textContent='插入 '+M.tag(n);
      example.hidden=!!body.value;
      notice.textContent=ids.length>60?'一个模板最多支持 60 个占位符。':T.error;
      note.textContent='选中要变化的文字，点「插入 '+M.tag(n)+'」。也可以直接写 __1__、__2__。使用时按 Tab 依次替换，相同编号只填一次。';
    }
    body.oninput=paint;
    paint();studio.scrollTop=0;name.focus();name.select();
  }
  function leave(){
    draft=null;studio.hidden=true;studio.replaceChildren();detail.hidden=false;
    $('sidebar').inert=nav.inert=query.disabled=$('templateNew').disabled=false;
    notice.textContent=T.error;
    schedulePhraseRefresh();
  }
  function snapshot(){
    const fields=M.slots(draft.body).map(slot=>{
      const f=draft.fields.find(f=>f.slot===slot);
      if(f)return f;
      let name='内容 '+slot;
      while(draft.fields.some(x=>x.name===name))name+='·';
      return {...M.field(name),slot};
    });
    return {...draft,fields};
  }
  const dirty=()=>draft&&JSON.stringify(snapshot())!==original;
  function cancelEdit(){
    if(studio.inert)return;
    function done(){leave();show();query.focus()}
    if(dirty())ask('模板尚未保存','放弃后将丢失本次填写的内容。','放弃修改',done);
    else done();
  }
  function guardClose(){
    if(!dirty()&&!trials.size)return false;
    ask(dirty()?'模板尚未保存':'还有试写的短语','关闭窗口将丢失未保存的内容。','放弃并关闭',()=>{
      trials.clear();if(draft)leave();saveWorkspace();post('closeEditor');
    });
    return true;
  }
  async function save(){
    if(studio.inert)return;
    const t=snapshot();t.name=t.name.trim();
    const problem=M.check(t);
    if(problem){notice.textContent=problem;return}
    if(T.all().some(x=>x.name===t.name&&x.id!==t.id)){notice.textContent='已有同名模板，请换一个名称。';return}
    studio.inert=true;
    try{
      await T.update(d=>{d.templates=[t,...d.templates.filter(x=>x.id!==t.id)]});
      trials.delete(t.id);leave();chosen[0]=t.id;reference=false;query.value='';show();
      $('templateUse').focus();
    }catch(e){notice.textContent=e.message}
    finally{studio.inert=false}
  }
  $('templateOpen').onclick=open;
  $('templateBack').onclick=back;
  $('templateNew').onclick=()=>edit();
  query.oninput=show;
  $('templates').addEventListener('keydown',e=>{
    if(e.isComposing||e.keyCode===229)return;
    if(!studio.hidden){
      if(e.key==='Escape'){e.preventDefault();cancelEdit()}
      if(bindings.save&&keyCombo(e)===bindings.save){e.preventDefault();save()}
    }else if(bindings.search&&keyCombo(e)===bindings.search){e.preventDefault();query.focus();query.select()}
    else if(e.key==='Escape'&&query.value){e.preventDefault();query.value='';show()}
  });
  return {open,back,guardClose};
})();
