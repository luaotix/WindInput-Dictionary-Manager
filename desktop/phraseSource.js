// 原生 textarea 负责输入、选区和输入法组合。底层只画标记，不参与取值或保存。
const PhraseSource=(()=>{
  const S=PhraseSyntax,M=PhraseModel;
  function scan(text){
    const tokens=[],params=[],stack=[];
    const syntax=/__\d+__|\\[\s\S]|\$\$|\$\{[\w:]+\}|\$[A-Za-z]+1?|[a-z][a-z0-9_.]*(?=\s*\()|(?:on_error|prefix)(?=\s*:)|[",(){}]/g;
    let pending=null,quoted=false;
    for(const m of text.matchAll(syntax)){
      const s=m[0],start=m.index,end=start+s.length;
      if(s==='{'||s==='('&&!quoted){
        stack.push({key:s==='('?pending:null,index:0,quoted});
        quoted=false;pending=null;continue;
      }
      if(!quoted&&(s==='}'||s===')')){
        quoted=stack.pop()?.quoted||false;continue;
      }
      const parent=stack.at(-1);
      if(s==='"'){
        if(parent?.key){
          if(!quoted)parent.begin=start;
          else params.push({start:parent.begin,end,ref:S.lookup.get(parent.key),param:true,index:parent.index});
        }
        quoted=!quoted;continue;
      }
      if(s===','&&!quoted){if(parent)parent.index++;continue}
      const slot=/^__(\d+)__$/.exec(s)?.[1];
      const ref=S.lookup.get(s)||(/^[$]\{[A-Za-z]+\}$/.test(s)&&S.lookup.get('$'+s.slice(2,-1)));
      if(slot||ref&&(!quoted||ref.kind==='variable')){
        tokens.push({start,end,slot,ref,parent:parent?.key,index:parent?.index});
        if(ref&&!quoted)pending=ref.key;
      }
    }
    return {tokens,params,quoted,call:stack.some(x=>x.key)};
  }
  const meanings={
    $CC:['候选里显示的名称'], $CC1:['候选里显示的名称'],
    $SS:['候选组的名称','可以整段选中的文字'], $AA:['字符组的名称','每个字符各占一个候选'],
    type:['选中后输入的文字'], 'clip.copy':['选中后复制到剪贴板的文字'],open:['选中后要打开的网址或路径'],
    'ime.pair':['光标左侧的文字','光标右侧的文字'], date:['日期格式，例如 YYYY-MM-DD','日期偏移量，例如 +1d 表示明天']
  };
  function explain(token,t){
    if(token.slot){
      const field=t?.fields?.find(f=>f.slot===token.slot);
      const sample=t?.sample?.[t.fields.indexOf(field)]??field?.initial;
      const role=meanings[token.parent]?.[token.index];
      return M.tag(token.slot)+'  '+(role||field?.name||'占位符')+(sample?'，例如「'+sample+'」':'');
    }
    if(token.param){
      const key=token.ref.key,n=token.index;
      const role=meanings[key]?.[key==='$SS'&&n>0?1:n];
      const param=token.ref.signature.split('(')[1]?.split(')')[0].split(', ')[n];
      return key+' 的第 '+(n+1)+' 个参数  ·  '+(role||param||token.ref.description);
    }
    return token.ref.key+'  '+token.ref.description;
  }
  function attach(input,onFocus){
    const wrap=node('div',null,'phraseSource'),ink=node('pre',null,'phraseInk');
    ink.setAttribute('aria-hidden','true');
    input.before(wrap);wrap.append(ink,input);
    let tokens=[],params=[],ranges=[],before='',active=null,enabled=false,composing=false;
    const containsCaret=x=>input.selectionStart>=x.start&&input.selectionStart<x.end;
    const tokenAt=()=>tokens.find(containsCaret)||params.find(containsCaret);
    function sync(){
      ink.style.width=input.clientWidth+'px';
      ink.scrollTop=input.scrollTop;ink.scrollLeft=input.scrollLeft;
    }
    function paint(){
      ({tokens,params}=scan(input.value));
      let at=0;
      const body=document.createDocumentFragment();
      for(const x of tokens){
        body.append(input.value.slice(at,x.start),node('span',input.value.slice(x.start,x.end),x.slot?'slot':'fn'));
        at=x.end;
      }
      body.append(input.value.slice(at)+'\n');ink.replaceChildren(body);sync();
    }
    new ResizeObserver(sync).observe(input);
    input.addEventListener('scroll',sync);
    function reset(allow=true,saved){
      before=input.value;active=null;enabled=allow;
      paint();
      ranges=!allow?[]:saved||tokens.filter(x=>x.slot);
    }
    function select(x){
      if(!x)return false;
      active=x.slot?ranges.find(r=>r.start===x.start&&r.slot===x.slot):null;
      input.focus();
      input.setSelectionRange(x.start,x.end);
      // 在长短语中也让当前选区可见。
      const r=document.createRange(),walker=document.createTreeWalker(ink,NodeFilter.SHOW_TEXT);
      let n,i=x.start;
      while((n=walker.nextNode())){
        if(i<n.length){
          r.setStart(n,i);r.collapse(true);
          const y=r.getBoundingClientRect().top-ink.getBoundingClientRect().top;
          if(y<0||y>input.clientHeight-26)input.scrollTop+=y-input.clientHeight/2;
          break;
        }
        i-=n.length;
      }
      onFocus?.(x);
      return true;
    }
    function jump(back=false,first=false){
      const unique=new Map();
      for(const x of ranges)if(!unique.has(x.slot)||x===active)unique.set(x.slot,x);
      const items=[...unique.values()].sort((a,b)=>Number(a.slot)-Number(b.slot));
      if(first)return select(items[0]);
      if(active&&input.selectionStart>=active.start&&input.selectionEnd<=active.end)
        return select(items[items.indexOf(active)+(back?-1:1)]);
      return select(back?items.reverse().find(x=>x.start<input.selectionStart):items.find(x=>x.start>=input.selectionEnd));
    }
    // 仅在所选编号内部编辑时联动。改动固定部分或整段粘贴后，按新原文重新识别。
    function changed(e){
      if(composing||e.isComposing)return;
      const text=input.value;
      if(text===before)return;
      if(active){
        const {start,end,slot}=active,delta=text.length-before.length;
        if(start<=end+delta&&text.startsWith(before.slice(0,start))&&text.endsWith(before.slice(end))){
          const v=text.slice(start,end+delta),peers=ranges.filter(r=>r.slot===slot);
          if(text.length+(peers.length-1)*delta<=10000){
            let raw='',from=0;
            const a=input.selectionStart-start,b=input.selectionEnd-start;
            for(const r of ranges){
              raw+=before.slice(from,r.start);
              const part=r.slot===slot?v:before.slice(r.start,r.end);
              from=r.end;r.start=raw.length;
              raw+=part;r.end=raw.length;
            }
            raw+=before.slice(from);
            if(raw!==text){
              const scroll=input.scrollTop;
              input.value=raw;input.setSelectionRange(active.start+a,active.start+b);
              input.scrollTop=scroll;
            }
            before=input.value;paint();onFocus?.(v===M.tag(slot)?active:null);return;
          }
        }
      }
      reset(enabled);onFocus?.(tokenAt());
    }
    input.addEventListener('compositionstart',()=>composing=true);
    input.addEventListener('compositionend',()=>{
      composing=false;
      const text=input.value;
      changed({});
      // 同号替换发生在最后一次组合输入之后时，通知查重和保存按钮读取最终原文。
      if(text!==input.value)input.dispatchEvent(new Event('input',{bubbles:true}));
    });
    input.addEventListener('input',changed);
    input.addEventListener('click',()=>{
      const x=tokenAt();
      active=null;
      if(enabled&&x?.slot&&input.selectionStart===input.selectionEnd&&select(ranges.find(r=>r.start===x.start)))return;
      onFocus?.(x);
    });
    input.addEventListener('keyup',e=>{
      if(e.key.startsWith('Arrow')&&!composing)onFocus?.(tokenAt());
    });
    return {reset,jump,select,range:slot=>ranges.find(x=>x.slot===slot),
      snapshot:()=>structuredClone(ranges),get tokens(){return tokens}};
  }
  return {scan,attach,explain};
})();
