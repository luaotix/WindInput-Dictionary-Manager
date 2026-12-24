// WTM · LGPL-3.0-only. Load design.css, themes.css and components.css first.
const WtmUI=(()=>{
  const config={
    "release":  "0.9.0",
    "themes":  [
                   {
                       "id":  "nord",
                       "name":  "Nord 浅色"
                   },
                   {
                       "id":  "nord-dark",
                       "name":  "Nord 深色"
                   },
                   {
                       "id":  "green",
                       "name":  "青绿"
                   }
               ],
    "keys":  {
                 "search":  "Ctrl+F",
                 "refresh":  "F5",
                 "rename":  "F2",
                 "room":  "Ctrl+T",
                 "settings":  "Ctrl+,",
                 "useTheme":  "Ctrl+R",
                 "favorite":  "Ctrl+D",
                 "group":  "Ctrl+G",
                 "preview":  "Ctrl+P",
                 "random":  "Ctrl+J",
                 "togglePane":  "Ctrl+B",
                 "toggleTags":  "Ctrl+L",
                 "allPhotos":  "Ctrl+I"
             },
    "reserved":  [
                     "Ctrl+A",
                     "Ctrl+C",
                     "Ctrl+V",
                     "Ctrl+X",
                     "Ctrl+Y",
                     "Ctrl+Z",
                     "Ctrl+Shift+Z",
                     "Ctrl+Shift+V",
                     "Alt+F4",
                     "Ctrl+W"
                 ]
};
  function themeChoice(id,name){
  return `<label>
    <svg aria-hidden="true" viewBox="0 0 320 154" data-ui-theme="${id}">
      <path fill="var(--rail)" d="M0 0h78v154H0z"/>
      <path stroke="var(--line)" d="M78 0v154"/>
      <circle cx="19" cy="21" r="7" fill="var(--focus)"/>
      <rect x="8" y="39" width="62" height="18" rx="2" fill="var(--pale)"/>
      <g stroke-width="5" stroke-linecap="round" fill="none">
        <path stroke="var(--ink)" d="M34 21h24 M94 48h41"/>
        <path stroke="var(--accent)" d="M18 48h31"/>
        <path stroke="var(--muted)" opacity=".55" d="M18 69h39 M18 87h26 M18 105h34"/>
      </g>
      <rect x="91" y="13" width="148" height="17" rx="2" fill="var(--control)" stroke="var(--line)"/>
      <rect x="249" y="13" width="57" height="17" rx="2" fill="var(--accent)"/>
      <rect x="91" y="65" width="102" height="75" rx="3" fill="var(--card)" stroke="var(--focus)" stroke-width="2"/>
      <rect x="204" y="65" width="102" height="75" rx="3" fill="var(--card)" stroke="var(--line)"/>
      <rect x="97" y="71" width="90" height="43" rx="2" fill="var(--pale)"/>
      <rect x="210" y="71" width="90" height="43" rx="2" fill="var(--inset)"/>
      <path stroke="var(--edge-accent)" stroke-linecap="round" stroke-width="12" d="M120 93h44 M233 93h44"/>
      <path stroke="var(--text)" stroke-linecap="round" stroke-width="5" d="M103 126h43 M216 126h35"/>
    </svg>
    <span><input type="radio" name="uiTheme" value="${id}">${name}</span>
  </label>`;
}
  function shortcutCombo(e){
  if(e.metaKey||e.getModifierState?.('AltGraph'))return '';
  let key=e.key.toUpperCase();
  if(/^Digit[0-9]$/.test(e.code))key=e.code.slice(-1);
  if(e.code==='Comma')key=',';
  if(e.code==='Period')key='.';
  if(!/^(?:[A-Z0-9,.]|F(?:[1-9]|1[0-2]))$/.test(key))return '';
  return (e.ctrlKey?'Ctrl+':'')+(e.altKey?'Alt+':'')+(e.shiftKey?'Shift+':'')+key;
}
  function theme(root,id){
    if(!config.themes.some(t=>t.id===id))throw Error('未知配色');
    root.dataset.uiTheme=id;
  }
  function chooser(box,value,change){
    box.innerHTML=config.themes.map(t=>themeChoice(t.id,t.name)).join('');
    for(const input of box.querySelectorAll('input')){
      input.checked=input.value===value;
      input.onchange=()=>{if(input.checked)change(input.value)};
    }
  }
  // Bind preview to the caller's page and caption. A failed commit never advances the baseline.
  function draft(initial,preview,resolve=value=>value){
    let saved=structuredClone(initial),edit=structuredClone(initial),busy=false;
    // 外部选项变化时，用同一套规则解释已存值和草稿。展示回退值不算一次编辑。
    const value=()=>structuredClone(resolve(edit));
    return {
      get value(){return value()},
      get dirty(){return JSON.stringify(resolve(edit))!==JSON.stringify(resolve(saved))},
      patch(part){
        if(busy)return;
        if(typeof part==='function')part=part(structuredClone(edit));
        Object.assign(edit,structuredClone(part));
        preview(value());
      },
      cancel(){if(!busy){edit=structuredClone(saved);preview(value())}},
      async save(commit){
        if(busy)throw Error('正在保存');
        busy=true;
        try{
          const next=value();
          if(await commit(structuredClone(next))!==true)throw Error('未确认保存');
          saved=next;
          edit=structuredClone(next);
        }finally{busy=false}
      }
    };
  }
  function keyError(map,action,combo){
    if(!combo)return '';
    if(config.reserved.includes(combo))return combo+' 已用于常用操作，请换一个按键。';
    if(Object.keys(map).some(k=>k!==action&&map[k]===combo))return combo+' 已分配给其他操作，请先修改或清除。';
    return '';
  }
  return {config,theme,chooser,draft,shortcutCombo,keyError};
})();
