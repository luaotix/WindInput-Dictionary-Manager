// 一页浏览和管理模板。列表中的用法示例只作说明，不会执行命令。
const TemplateStudio=(()=>{
  const T=Templates,M=PhraseModel,{button}=T;
  const studio=$('templateStudio'),notice=$('templateNotice'),query=$('templateQuery');
  const list=$('templateList'),detail=$('templateDetail');
  let selected='',draft=null,original='';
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
  function show(){
    const q=query.value.toLowerCase().trim();
    const items=T.all().filter(t=>!q||[t.name,t.body,t.group,t.description,t.effect,t.help,...t.fields.map(f=>f.name)]
      .join(' ').toLowerCase().includes(q));
    list.replaceChildren();detail.replaceChildren();
    let group='';
    if(!q&&!T.data.templates.length){
      list.append(node('h3','我的模板'),node('p','还没有自建模板'));
    }
    for(const t of items){
      const title=t.group?'预制模板 · '+t.group:'我的模板';
      if(group!==title){group=title;list.append(node('h3',title))}
      const b=button(t.name,()=>inspect(t),'tplEntry');
      b.dataset.template=t.id;b.title=t.name;
      list.append(b);
    }
    if(!items.length){
      list.append(node('p','未找到模板'));
      detail.append(node('p','试试「日期」「剪贴板」或「符号」。'));return;
    }
    inspect(items.find(t=>t.id===selected)||items[0]);
    list.scrollTop=0;
    list.querySelector('[aria-pressed=true]')?.scrollIntoView({block:'nearest'});
  }
  function highlight(body){
    const code=node('pre',null,'tplSource');
    for(const s of body.split(/(__\d+__)/g))
      code.append(/^__\d+__$/.test(s)?node('span',s,'tplChip'):document.createTextNode(s));
    return code;
  }
  function docs(label,scope){
    return button(label+' ↗',async()=>{
      try{await send('templateDocs',{scope})}catch(e){notice.textContent=e.message}
    });
  }
  function guide(){
    const more=node('details',null,'tplGuide');
    const links=node('div',null,'tplLine');
    links.append(docs('清风短语文档','phrases'),docs('命令直通车','commands'));
    more.append(node('summary','短语入门与官方文档'),
      node('p','编码是你给短语起的英文缩写。比如把地址存成 dz，切到中文输入，键入 dz，再从候选里选出地址。'),
      node('p','普通短语可以直接写文字。想让日期每天更新，在正文里用「插入功能」加上日期，清风会在你打字时计算。'),
      node('p','想用简称输入长句或打开网页，用 $CC。想一次列出几个符号，用 $AA。想从多句话或多个命令中选一个，用 $SS。'),
      node('p','__1__ 这类编号只在 WDM 里填一次。保存后，清风收到的是填好的短语。若找不到候选，请检查当前方案是否加载命令短语，以及分库是否启用。'),links);
    return more;
  }
  function inspect(t){
    selected=t.id;
    for(const b of list.querySelectorAll('[data-template]'))b.setAttribute('aria-pressed',String(b.dataset.template===selected));
    detail.replaceChildren();
    const controls=node('div',null,'tplActions');
    const use=action('templateUse','使用模板',()=>{
      if(phraseMode())switchPage('browse');else choose('phraseUsers');
      openEditor('add',[],null,{template:t.id});
    },'wt-btn primary');
    use.disabled=!books.some(b=>b.isPhrase&&b.editable);
    controls.append(use);
    if(!t.group)controls.append(action('templateEdit','编辑',()=>edit(t)));
    controls.append(action('templateCopy',t.group?'复制后修改':'复制',()=>edit(t,true),'wt-btn quiet link'));
    if(!t.group)controls.append(action('templateDelete','删除',()=>remove(t),'danger'));
    const head=node('div',null,'tplHeading');
    head.append(node('h2',t.name),controls);
    detail.append(head);
    if(t.description)detail.append(node('p',t.description,'tplIntro'));
    detail.append(highlight(t.body));
    if(t.fields.length){
      const rows=node('div',null,'tplExamples');
      for(const [i,f] of t.fields.entries()){
        const row=node('div',null,'tplExample');
        const value=t.sample?.[i]??f.initial;
        row.append(node('span',M.tag(f.slot),'tplChip'),node('strong',f.name),
          node('span',value?((t.sample?.[i]?'例如 ':'默认 ')+value):M.types[f.type]));
        rows.append(row);
      }
      detail.append(rows);
    }
    const example=node('div',null,'tplEffect');
    example.append(node('h3','试一试'));
    const what=t.fields.length?'，按编号填写内容':'';
    example.append(node('p','点「使用模板」，把编码设为 '+(t.code||'abc')+what+'。保存后，用清风在中文状态下输入这组字母。'));
    if(t.effect)example.append(node('p',t.effect));
    if(t.help)example.append(node('p',t.help,'tplTip'));
    detail.append(example,guide());detail.scrollTop=0;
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
        show();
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
    draft={id,name:t?(copy?t.name+' · 副本':t.name):'',description:t?.description||'',
      body:t?.body||'',fields:structuredClone(t?.fields||[])};
    original=JSON.stringify(snapshot());notice.textContent=T.error;
    detail.hidden=true;studio.hidden=false;
    $('sidebar').inert=list.inert=query.disabled=$('templateNew').disabled=true;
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
    line.append(caption(body,'模板内容'),create,button('插入功能',()=>T.insertMenu(body)));
    const note=node('p',null,'tplTip');
    const example=button('试用简称回复示例',()=>T.insert(body,M.builtins[0].body,0,body.value.length));
    const fields=node('div');fields.id='templateFields';
    const options=node('details',null,'tplGuide');
    const desc=textBox('templateDescription','用途说明',draft.description);
    desc.placeholder='选填，例如 用一句简短的提示输入整段回复';desc.maxLength=180;
    options.append(node('summary','用途说明（选填）'),desc);
    studio.replaceChildren(head,caption(name,'模板名称'),name,line,body,note,example,fields,options);
    name.oninput=()=>draft.name=name.value;
    desc.oninput=()=>draft.description=desc.value;
    function paint(){
      const ids=M.slots(body.value);
      let n=1;
      while(ids.includes(String(n)))n++;
      create.textContent='插入 '+M.tag(n);
      example.hidden=!!body.value;fields.replaceChildren();notice.textContent=T.error;
      if(ids.length>60){notice.textContent='一个模板最多支持 60 个占位符。';return}
      note.textContent='选中文字，点「插入 '+M.tag(n)+'」换成占位符。也可以直接写 __1__、__2__，相同编号只填一次。';
      if(!ids.length)return;
      fields.append(node('h3','占位符名称（选填）'));
      const preset=M.builtins.find(x=>x.body===body.value);
      for(const slot of ids){
        let f=draft.fields.find(x=>x.slot===slot);
        if(!f){
          const sample=preset?.fields.find(x=>x.slot===slot);
          f=sample?structuredClone(sample):{...M.field(''),slot};
          draft.fields.push(f);
        }
        fields.append(slotRow(f));
      }
    }
    // 只在编号变化时重建对应控件，中文输入过程中不打断组合文字。
    body.oninput=e=>{
      const previous=M.slots(draft.body).join(',');
      draft.body=body.value;example.hidden=!!body.value;
      if(!e.isComposing&&previous!==M.slots(draft.body).join(','))paint();
    };
    body.addEventListener('compositionend',()=>{draft.body=body.value;paint()});
    paint();studio.scrollTop=0;name.focus();name.select();
  }
  function slotRow(f){
    const item=node('div',null,'tplSlot'),row=node('div',null,'tplFieldRow');
    const name=textBox('slotName'+f.slot,M.tag(f.slot)+' 的名称',f.name);
    name.maxLength=40;name.placeholder='内容 '+f.slot;
    const chip=caption(name,M.tag(f.slot));chip.className='tplChip';
    const type=node('select',null,'wt-input');type.id='slotType'+f.slot;
    type.setAttribute('aria-label',M.tag(f.slot)+' 的类型');
    for(const [v,label] of Object.entries(M.types))type.add(new Option(label,v));
    type.value=f.type;
    const choices=textBox('slotChoices'+f.slot,'选项',f.options.join('\n'),true);
    choices.placeholder='每行一个选项，默认使用第一项';choices.rows=3;
    const initial=textBox('slotDefault'+f.slot,'默认值',f.initial,true);
    initial.placeholder='默认值（选填）';initial.rows=1;
    const more=node('div',null,'tplExtra');
    const toggle=button('',()=>{more.hidden=!more.hidden;sync()});
    function sync(){
      toggle.textContent=more.hidden?M.types[f.type]+' ›':'收起';
      toggle.setAttribute('aria-expanded',String(!more.hidden));
      choices.hidden=f.type!=='choice';
      initial.rows=['list','multi'].includes(f.type)?2:1;
    }
    name.oninput=()=>f.name=name.value;
    type.onchange=()=>{f.type=type.value;sync()};
    initial.oninput=()=>f.initial=initial.value;
    choices.oninput=()=>f.options=choices.value.split('\n');
    more.append(type,choices,initial);more.hidden=true;sync();
    row.append(chip,name,toggle);item.append(row,more);
    return item;
  }
  function leave(){
    draft=null;studio.hidden=true;studio.replaceChildren();detail.hidden=false;
    $('sidebar').inert=list.inert=query.disabled=$('templateNew').disabled=false;
    notice.textContent=T.error;
    schedulePhraseRefresh();
  }
  function snapshot(){
    const fields=M.slots(draft.body).map(slot=>{
      const f=draft.fields.find(f=>f.slot===slot)||{...M.field(''),slot};
      const options=f.type==='choice'?[...new Set(f.options.map(s=>s.trim()).filter(Boolean))]:[];
      return {...f,name:f.name.trim()||'内容 '+slot,options,initial:f.initial||options[0]||''};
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
    if(!dirty())return false;
    ask('模板尚未保存','关闭窗口将丢失本次填写的内容。','放弃并关闭',()=>{leave();saveWorkspace();post('closeEditor')});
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
      leave();selected=t.id;query.value='';show();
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
