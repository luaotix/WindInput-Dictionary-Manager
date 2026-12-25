// 字体与路径沿用 WDM 宿主。设置草稿只存可编辑字段，不记录字体枚举和窗口状态。
let settingsData={},defaults={},roots={},changingPaths=false,loadingFonts=false;
let captionDpi=0,captionKey,captionType,caption='',fontList={},aliases={},renderNames={};
const defaultFonts=()=>({ui:'',size:14,axes:{},candidate:'',points:28,weight:0});
const defaultWeight=()=>String(settingsData.defaultWeight??1000);
const inRange=(v,min,max)=>Number.isInteger(v)&&v>=min&&v<=max;
function readFont(value,initialSize){
  const f={...defaultFonts(),...value};
  for(const k of ['ui','candidate'])if(typeof f[k]!=='string')f[k]='';
  if(!inRange(value?.size,12,20))f.size=inRange(prefs.size,12,20)?prefs.size:initialSize;
  if(!inRange(f.points,10,72))f.points=28;
  if(!inRange(f.weight,0,1000))f.weight=0;
  f.axes=Object.fromEntries(Object.entries(f.axes||{}).filter(([tag,v])=>/^[a-zA-Z0-9 ]{4}$/.test(tag)&&Number.isFinite(v)));
  return f;
}
function preferenceMessage(m){
  if(m.caption!==undefined)caption=m.caption;
  if(m.captionDpi!==undefined){
    captionDpi=m.captionDpi;
    $('settings').hidden=captionDpi>0;
    if(captionType)syncCaption(captionType);
  }
  if(m.settings){
    if(m.sidebarWidth!==undefined)initSidebar(m.sidebarWidth);
    defaults={install:m.defaultInstall,user:m.defaultUser};
    if(m.install!==undefined&&m.user!==undefined)roots={install:m.install,user:m.user};
    const theme=m.uiTheme??m.settings.uiTheme;
    const uiTheme=WtmUI.config.themes.some(t=>t.id===theme)?theme:document.documentElement.dataset.uiTheme;
    WtmUI.theme(document.documentElement,uiTheme);
    settingsData={...m.settings,uiTheme,limits:m.limits??m.settings.limits??settingsData.limits,
      startup:startupDefaults(m.settings.startup),
      font:readFont(m.settings.font,m.initialSize===16?16:14)};
    if(!inRange(settingsData.defaultWeight,-2147483648,2147483647))settingsData.defaultWeight=1000;
    settingsData.lowercaseEnglishCode=m.settings.lowercaseEnglishCode!==false;
    initShortcuts();
    applyFonts();
    if(settingsData.font.ui||settingsData.font.candidate)requestFonts();
  }
  if(m.folder){$(m.folder).value=m.path;pathEdited()}
  if(m.pathError||m.books){
    changingPaths=false;
    $('preferences').inert=document.querySelector('aside').inert=false;
    if(m.books){
      roots={install:m.install,user:m.user};
      fillPaths(roots);
      if(m.moved){
        settingsData.limits=m.limits;
        previousPage='browse'; scope='all'; $('query').value='';
        $('subject').replaceChildren(); $('pool').replaceChildren();
        resetLookup(); readings.clear(); editLookup=++requestId;
      }
    }else{ $('pathNote').textContent=m.pathError;$('pathNote').dataset.state='error' }
  }
}
async function requestFonts(){
  if(loadingFonts||!$('fontsReady').hidden)return;
  loadingFonts=true;
  $('fontLoading').textContent='正在读取已安装字体……';
  try{
    const inventory=await send('fonts',{includeSaved:true});
    ({families:fontList,saved:aliases,renderNames}=inventory);
    applyFonts();
    $('fontLoading').hidden=true;
    $('fontsReady').hidden=false;
    if(settingsDraft)setupFonts(settingsDraft.value.font);
  }catch{
    $('fontLoading').textContent='读取字体失败，重新打开外观页可重试。';
  }finally{loadingFonts=false}
}
function fillPaths(paths){
  $('install').value=paths.install;
  $('user').value=paths.user;
  pathEdited();
}
function pathEdited(){
  $('applyPaths').disabled=['install','user'].every(key=>$(key).value===roots[key]);
  $('pathNote').textContent=$('applyPaths').disabled?'':'尚未应用';
  $('pathNote').dataset.state='';
  if(settingsDraft)updateSettingsStatus();
}
for(const [key,id] of [['user','pickUser'],['install','pickInstall']]){
  $(id).onclick=()=>post('browsePath',{scope:key,query:$(key).value});
  $(key).oninput=pathEdited;
}
$('resetPaths').onclick=()=>fillPaths(defaults);
$('applyPaths').onclick=()=>{
  if(changingPaths||editing||loading||guardSettings(()=>$('applyPaths').click(),'path'))return;
  changingPaths=true;
  $('preferences').inert=document.querySelector('aside').inert=true;
  $('pathNote').dataset.state='';
  $('pathNote').textContent='正在读取词库……';
  saveWorkspace();
  post('paths',{install:$('install').value,user:$('user').value});
};

const faceAxes=name=>Object.hasOwn(fontList,name)?fontList[name]:Object.hasOwn(aliases,name)?aliases[name]:null;
const faceName=name=>Object.hasOwn(renderNames,name)?renderNames[name]:null;
function previewWord(el,f){
  const name=f.candidate||f.ui,axes=faceAxes(name);
  const config={ui:name,size:f.points,axes:f.candidate?{}:{...f.axes}};
  if(f.weight)config.axes.wght=f.weight;
  const type=UiType.resolve(config,axes,faceName(name));
  if(f.weight)type.weights.body=f.weight;
  return UiType.apply(el,type);
}
function applyFonts(){
  const f=settingsData.font;
  const axes=faceAxes(f.ui);
  const type=UiType.resolve(f,axes,faceName(f.ui));
  syncCaption(UiType.apply(document.documentElement,type));
  applySidebarFont(f,type,axes||[]);
  const wordType=previewWord($('word'),f);
  fitDetailWord();
  wordType.ready?.then(fitDetailWord);
}
function applySidebarFont(f,type,axes){
  const style=$('sidebar').style;
  const width=axes.find(a=>a.tag==='wdth'),weight=axes.find(a=>a.tag==='wght');
  // 仅覆盖侧栏的局部轴值。字号变小时略收字宽、增加笔画对比，保留其他轴及光学尺寸设置。
  if(width){
    const base=Math.min(width.max,Math.max(width.min,f.axes?.wdth??width.default));
    const delta=Math.min(base-width.min,(width.max-width.min)*.16,9);
    const other=type.axes==='normal'?[]:type.axes.split(',').filter(v=>!v.startsWith('"wdth"'));
    style.setProperty('--axes',[...other,'"wdth" calc('+base+' - '+delta+' * var(--sidebar-tight))'].join(','));
  }else style.removeProperty('--axes');
  for(const role of ['body','control','selected']){
    const key='--weight-'+role,base=type.weights[role];
    if(!weight){style.removeProperty(key);continue}
    const delta=Math.max(0,Math.min(26,weight.max-base));
    style.setProperty(key,'calc('+base+' + '+delta+' * var(--sidebar-tight))');
  }
}
function esc(s){
  return s.replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;');
}
async function syncCaption(type){
  captionType=type;
  // WebView zoom and the native window DPI can differ even on one display.
  const dpi=captionDpi,key=JSON.stringify([dpi,devicePixelRatio,caption,type]);
  if(key===captionKey)return;
  captionKey=key;
  const width=Math.round(448*dpi/96),height=Math.round(34*dpi/96);
  if(width>2688||height<1)return;
  const fail=()=>{if(key===captionKey)post('captionMask');};
  try{
    await type.ready;
    if(key!==captionKey)return;
    const canvas=document.createElement('canvas');
    canvas.width=width;canvas.height=height;
    const ctx=canvas.getContext('2d'),text=caption;
    const size=Math.min(height*.62,Math.max(12,type.size-1)*devicePixelRatio);
    const setFont=px=>{ctx.font=type.weights.body+' '+px+'px '+type.face;};
    setFont(size);
    const m=ctx.measureText(text);
    const fit=Math.min(1,(width-10)/m.width,(height-6)/(m.actualBoundingBoxAscent+m.actualBoundingBoxDescent));
    if(fit<1)setFont(size*fit);
    const {actualBoundingBoxAscent:up,actualBoundingBoxDescent:down}=ctx.measureText(text);
    ctx.fillText(text,Math.round(2*dpi/96),Math.round((height+up-down)/2));
    const pixels=ctx.getImageData(0,0,width,height).data;
    const alpha=new Uint8Array(width*height);
    for(let i=0;i<alpha.length;i++)alpha[i]=pixels[i*4+3];
    if(!alpha.some(Boolean))return fail();
    let bytes='';
    for(let i=0;i<alpha.length;i+=8192)bytes+=String.fromCharCode(...alpha.subarray(i,i+8192));
    post('captionMask',{dpi,mask:btoa(bytes)});
  }catch{fail();}
}
window.addEventListener('resize',()=>{if(captionType)syncCaption(captionType);});
function setupFonts(f){
  const names=Object.keys(fontList).sort((a,b)=>a.localeCompare(b,'zh-CN'));
  const options=[true,false].map(variable=>'<optgroup label="'+(variable?'可变字体':'常规字体')+'">'+
    names.filter(n=>!!fontList[n].length===variable).map(n=>'<option value="'+esc(n)+'">'+esc(n)+'</option>').join('')+'</optgroup>').join('');
  const ui=$('uiFamily'), cand=$('candidateFont');
  function choices(select,name,empty){
    select.innerHTML='<option value="">'+empty+'</option>'+options;
    if(name&&!Object.hasOwn(fontList,name)){
      const caption=faceAxes(name)?name:name+'（未安装）';
      // A numeric option index would put the alias inside the first optgroup.
      select.firstElementChild.after(new Option(caption,name));
    }
    select.value=name;
  }
  const axesFor=name=>faceAxes(name)??[];
  choices(ui,f.ui,'系统默认');
  choices(cand,f.candidate,'跟随界面');
  const sample=()=>{
    const type=UiType.resolve(f,faceAxes(f.ui),faceName(f.ui));
    UiType.apply($('sampleText'),type);
    UiType.apply($('roles'),type);
    $('roles').replaceChildren(...Object.entries({body:'正文',control:'控件',selected:'选中',name:'名称',heading:'标题'}).map(([key,label])=>{
      const el=node('span',label+' '+Math.round(type.weights[key]));
      el.style.fontWeight='var(--weight-'+key+')';
      return el;
    }));
    previewWord($('sampleWord'),f);
    if(settingsDraft)settingsDraft.patch({font:f});
  };
  function axes(){
    $('axisList').replaceChildren();
    for(const a of axesFor(f.ui)){
      const label=document.createElement('div');
      label.className='axisRow';
      const name=({wght:'正文字重',wdth:'字宽',opsz:'光学尺寸',slnt:'倾斜',ital:'斜体'})[a.tag]||a.name;
      const value=Math.max(a.min,Math.min(a.max,f.axes[a.tag]??(a.tag==='wght'?400:a.default)));
      const {range,field}=UiType.slider(label,{...a,name,value},n=>{f.axes[a.tag]=n;sample();});
      $('axisList').appendChild(label);
      if(a.tag==='opsz'){
        const auto=document.createElement('label'), toggle=document.createElement('input');
        auto.className='opticalAuto';toggle.type='checkbox';
        toggle.checked=!Object.hasOwn(f.axes,'opsz');
        label.classList.add('opticalRow');
        auto.title='光学尺寸跟随字号';toggle.setAttribute('aria-label',auto.title);
        auto.append(toggle,'自动');label.firstChild.after(auto);
        field.placeholder='—';
        function refresh(){
          range.disabled=field.disabled=toggle.checked;
          field.value=toggle.checked?'':f.axes.opsz;
        }
        toggle.onchange=()=>{
          if(toggle.checked)delete f.axes.opsz;
          else f.axes.opsz=+range.value;
          refresh();sample();
        };
        refresh();
      }
    }
    sample();
  }
  function weightRange(changed=false){
    const name=f.candidate||f.ui,available=faceAxes(name);
    const axis=available?.find(a=>a.tag==='wght');
    // 未安装的可变字体可能保存过超出常规字重范围的合法值，不能因此阻止保存其他设置。
    const missing=!!name&&!available;
    const min=axis?Math.max(1,Math.ceil(axis.min)):missing?1:100;
    const max=axis?Math.min(950,Math.floor(axis.max)):missing?1000:900;
    if(changed&&f.weight)f.weight=Math.min(max,Math.max(min,f.weight));
    const {range,field}=UiType.slider($('candidateWeight'),{name:'字重',tag:'wght',min,max,
      value:f.weight||null,optional:true},n=>{f.weight=n??0;sample();});
    range.id='previewWeight';field.id='previewWeightValue';
  }
  ui.onchange=()=>{f.ui=ui.value;f.axes={};if(!f.candidate)weightRange(true);axes();};
  cand.onchange=()=>{f.candidate=cand.value;f.weight=0;weightRange();sample();};
  $('uiSize').value=f.size;$('points').value=f.points;
  $('uiSize').oninput=e=>{if(e.target.validity.valid&&e.target.value){f.size=+e.target.value;sample();}};
  $('points').oninput=e=>{if(e.target.validity.valid){f.points=+e.target.value;sample();}};
  $('fontReset').onclick=()=>{Object.assign(f,defaultFonts());setupFonts(f);};
  axes();weightRange();
}
