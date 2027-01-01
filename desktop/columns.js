// 列顺序只控制位置，列宽按字段保存。短语多显示一个字段，普通词库保留它的位置。
const defaultWidths={word:26,code:32,weight:15,book:27,status:14};
const tempWidths={word:23,code:25,uses:11,lastUsed:25,idle:16};
const shadowWidths={word:32,code:32,action:20,position:16};
const specialColumns=()=>recordMode()?scope:tempMode()?'temp':'';
const orderKey=()=>(specialColumns()||'column')+'Order';
const widthsKey=()=>specialColumns()?specialColumns()+'Widths':'widths';
const layoutWidths=()=>scope==='shadow'?shadowWidths:specialColumns()?tempWidths:defaultWidths;
const defaultColumns=Object.keys(defaultWidths);
const columnHeader=$('columnHeader'),labels=columnHeader.querySelector('.labels');
const headers=Object.fromEntries([...labels.querySelectorAll('[data-col]')].map(el=>[el.dataset.col,el]));
let resultColumns=[],columnDrag=null;

const wrapKey=()=>phraseMode()?'wrapPhrases':'wrapWords';
function showWrapping(){
  const enabled=settingsData[wrapKey()]===true;
  $('wrapText').checked=enabled;
  $('wrapText').disabled=!revision;
  $('results').classList.toggle('wrapText',enabled);
}
$('wrapText').onchange=async()=>{
  const key=wrapKey(),enabled=$('wrapText').checked;
  const point=resultAnchor();
  settingsData[key]=enabled;
  showWrapping();
  alignResult(point);
  savePosition();
  try{await send('settings',{revision,[key]:enabled})}
  catch(error){
    if(settingsData[key]!==enabled)return;
    settingsData[key]=!enabled;
    const current=resultAnchor();
    showWrapping();
    alignResult(current);
    warn('自动换行未保存。'+error.message,'error');
  }
};

function columnOrder(saved){
  if(specialColumns()){
    const keys=Object.keys(layoutWidths());
    return Array.isArray(saved)&&keys.length===saved.length&&keys.every(k=>saved.includes(k))?saved:keys;
  }
  // 旧版只存前三列，所属词库和状态在末尾。
  if(!Array.isArray(saved)||new Set(saved).size!==saved.length||
     !saved.every(key=>defaultColumns.includes(key))||
     !['word','code','weight'].every(key=>saved.includes(key)))return defaultColumns;
  return [...saved,...defaultColumns.filter(key=>!saved.includes(key))];
}
function columnWidths(saved){
  // 旧版四列百分比换算成相对默认宽度的倍数。仅拖动时才写回。
  const factors={};
  const widths=layoutWidths();
  for(const [index,key] of Object.keys(widths).entries()){
    const factor=Array.isArray(saved)?saved[index]/widths[key]:saved?.[key];
    factors[key]=Number.isFinite(factor)&&factor>0?factor:1;
  }
  return factors;
}
function visibleColumns(order,phrases){
  return order.filter(key=>key!=='status'||phrases);
}
function columnPlan(view,row,keys,factors){
  const width=view.clientWidth;
  if(!width)return null;
  const style=getComputedStyle(row),unit=parseFloat(getComputedStyle(document.documentElement).fontSize);
  const gap=parseFloat(style.columnGap);
  const inset=parseFloat(style.paddingLeft)+parseFloat(style.paddingRight)+gap*(keys.length-1);
  const compact=width<=530;
  const em=compact?Math.min(unit,width*.042):unit;
  const widths=keys.includes('action')?shadowWidths:keys.includes('uses')?tempWidths:defaultWidths;
  const minimum={action:Math.max(5.2*unit,6*em),position:4*em,uses:3.7*em,lastUsed:10.4*em,idle:5.6*em,word:3.2*em,code:3.2*em,weight:(compact?3.6:4.5)*em,
    book:(keys.includes('status')?3.7:5.2)*em,status:compact?Math.max(59,4.6*em):5.35*em};
  // 先算未手动调整的基准宽度，窄窗只为达到下限的列预留空间。
  let space=width-inset,remaining=keys.slice();
  const base={};
  while(remaining.length){
    const share=space/remaining.reduce((sum,k)=>sum+widths[k],0);
    const fixed=remaining.filter(k=>share*widths[k]<minimum[k]);
    if(!fixed.length){
      for(const k of remaining)base[k]=share*widths[k];
      break;
    }
    for(const k of fixed){base[k]=minimum[k];space-=minimum[k]}
    remaining=remaining.filter(k=>!fixed.includes(k));
  }
  const sizes=keys.map(k=>Math.max(minimum[k],base[k]*factors[k]));
  return {base,minimum,sizes,inset,status:keys.indexOf('status'),left:parseFloat(style.paddingLeft),gap};
}
function applyColumnPlan(style,{sizes,inset,status,left,gap}){
  const columns=sizes.map(px=>px+'px').join(' ');
  const point=style===$('tablebox').style&&variableRows()&&!$('results').inert&&
    style.getPropertyValue('--columns')!==columns?resultAnchor():null;
  style.setProperty('--columns',columns);
  style.setProperty('--table-width',(inset+sizes.reduce((a,b)=>a+b,0))+'px');
  // 开关与整行按钮平级。列拖动、缩放时跟随同一份列宽计算。
  if(status>=0)style.setProperty('--phrase-switch-x',(left+sizes.slice(0,status).reduce((x,w)=>x+w+gap,0))+'px');
  if(point)alignResult(point);
}
function sizeColumns(factors=columnWidths(prefs[widthsKey()])){
  if(!resultColumns.length)return;
  const plan=columnPlan(columnHeader,labels,resultColumns,factors);
  if(!plan)return;
  applyColumnPlan($('tablebox').style,plan);
  return plan;
}
function variableRows(){
  return $('wrapText').checked||!!$('results').querySelector('.entryNote');
}
function layoutColumns(phrases=$('tablebox').classList.contains('phraseTable')){
  columnDrag?.cancel();
  showWrapping();
  const next=visibleColumns(columnOrder(prefs[orderKey()]),phrases);
  const changedMode=resultColumns.length!==next.length||resultColumns.some(k=>!next.includes(k));
  $('tablebox').classList.toggle('phraseTable',phrases);
  for(const [key,cell] of Object.entries(headers))cell.hidden=!next.includes(key);
  if(next.join()!==resultColumns.join()){
    resultColumns=next;
    for(const key of next)labels.append(headers[key]);
    // 保留勾选、详情与滚动位置。切换列表类型时查询会替换所有行。
    if(!changedMode)for(const row of $('results').querySelectorAll('.columns')){
      const cells=Object.fromEntries([...row.children].map(el=>[el.dataset.col,el]));
      const note=row.querySelector('.entryNote');
      for(const key of next)row.insertBefore(cells[key],note);
    }
  }
  if(changedMode)$('results').scrollLeft=0;
  sizeColumns();
}
function moveColumn(key,to){
  const from=resultColumns.indexOf(key);
  if(from<0||from===to||to<0||to>=resultColumns.length)return;
  const next=resultColumns.slice();
  next.splice(from,1);
  next.splice(to,0,key);
  let index=0;
  prefs[orderKey()]=columnOrder(prefs[orderKey()]).map(k=>next.includes(k)?next[index++]:k);
  layoutColumns();
  persist();
}
new ResizeObserver(()=>sizeColumns()).observe(columnHeader);

// 只有结果区提供滚动条，表头跟随同一横向位置。键盘聚焦表头也能带动结果区。
const resultsPane=$('results');
resultsPane.addEventListener('scroll',()=>{columnHeader.scrollLeft=resultsPane.scrollLeft});
columnHeader.addEventListener('scroll',()=>{resultsPane.scrollLeft=columnHeader.scrollLeft});
columnHeader.addEventListener('wheel',e=>{
  if(!e.deltaX&&!e.shiftKey)return;
  resultsPane.scrollLeft+=e.deltaX||e.deltaY;
  e.preventDefault();
},{passive:false});

function beginColumnDrag(el,event,move,finish){
  el.setPointerCapture(event.pointerId);
  const end=commit=>{
    columnDrag=null;
    el.onpointermove=el.onpointerup=el.onpointercancel=el.onlostpointercapture=null;
    if(el.hasPointerCapture(event.pointerId))el.releasePointerCapture(event.pointerId);
    finish(commit);
  };
  columnDrag={cancel:()=>end(false)};
  el.onpointermove=e=>{if(e.pointerId===event.pointerId)move(e)};
  el.onpointerup=e=>{
    if(e.pointerId!==event.pointerId)return;
    move(e);
    end(true);
  };
  el.onpointercancel=el.onlostpointercapture=e=>{if(e.pointerId===event.pointerId)end(false)};
}
window.addEventListener('blur',()=>columnDrag?.cancel());
function resizeColumn(key,grip,event){
  if(event.button!==0||!event.isPrimary||columnDrag)return;
  event.preventDefault();
  const factors=columnWidths(prefs[widthsKey()]),plan=sizeColumns(factors);
  const index=resultColumns.indexOf(key),start=plan.sizes[index];
  let width=start;
  grip.classList.add('dragging');
  beginColumnDrag(grip,event,e=>{
    width=Math.max(plan.minimum[key],start+e.clientX-event.clientX);
    // 拖动期间只更新这一列，不反复测量已经改变的网格。
    plan.sizes[index]=width;
    applyColumnPlan($('tablebox').style,plan);
  },commit=>{
    grip.classList.remove('dragging');
    if(!commit||Math.abs(width-start)<.5){sizeColumns();return}
    factors[key]=width/plan.base[key];
    prefs[widthsKey()]=factors;
    persist();
  });
}
function reorderColumn(key,button,event){
  if(event.button!==0||!event.isPrimary||columnDrag)return;
  delete button.dataset.dragged;
  const from=resultColumns.indexOf(key),view=columnHeader.getBoundingClientRect();
  const startScroll=columnHeader.scrollLeft,start=button.getBoundingClientRect();
  let target=-1,frame=0;
  function track(e){
    cancelAnimationFrame(frame);
    // 列超出视口时，按住表头靠近边缘即可继续拖向尚未显示的列。
    const step=e.clientX<view.left+16?-8:e.clientX>view.right-16?8:0;
    if(step&&e.type==='pointermove'){
      const before=columnHeader.scrollLeft;
      columnHeader.scrollLeft+=step;
      if(columnHeader.scrollLeft!==before){
        resultsPane.scrollLeft=columnHeader.scrollLeft;
        frame=requestAnimationFrame(()=>track(e));
      }
    }
    const movement=Math.max(view.left-start.left,Math.min(view.right-start.right,e.clientX-event.clientX));
    const dx=movement+columnHeader.scrollLeft-startScroll;
    button.style.transform='translateX('+dx+'px)';
    if(target>=0)delete headers[resultColumns[target]].dataset.insert;
    target=resultColumns.findIndex(k=>{
      const r=headers[k].getBoundingClientRect();
      return e.clientX>=r.left-7&&e.clientX<=r.right+7&&e.clientY>=r.top-12&&e.clientY<=r.bottom+12;
    });
    if(target>=0&&target!==from)headers[resultColumns[target]].dataset.insert=target<from?'before':'after';
  }
  beginColumnDrag(button,event,e=>{
    if(!button.dataset.dragged&&Math.hypot(e.clientX-event.clientX,e.clientY-event.clientY)<5)return;
    button.dataset.dragged='true';
    button.classList.add('moving');
    track(e);
  },commit=>{
    cancelAnimationFrame(frame);
    button.style.transform='';
    button.classList.remove('moving');
    if(target>=0)delete headers[resultColumns[target]].dataset.insert;
    if(commit&&target>=0)moveColumn(key,target);
  });
}
for(const [key,cell] of Object.entries(headers)){
  const button=cell.querySelector('button'),grip=node('i',null,'grip');
  button.onkeydown=e=>{
    if(!e.ctrlKey||!['ArrowLeft','ArrowRight'].includes(e.key)||columnDrag)return;
    e.preventDefault();
    moveColumn(key,resultColumns.indexOf(key)+(e.key==='ArrowLeft'?-1:1));
    button.focus();
  };
  button.onpointerdown=e=>reorderColumn(key,button,e);
  grip.title='拖动改变本列宽度，双击恢复默认列宽';
  cell.append(grip);
  grip.ondblclick=()=>{delete prefs[widthsKey()];sizeColumns();persist()};
  grip.onpointerdown=e=>resizeColumn(key,grip,e);
}
