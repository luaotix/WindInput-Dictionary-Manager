function tempMode(id=scope){
  return id==='temp'||books[+id]?.group==='temp';
}
function tempCriteria(){
  const value=id=>$(id).value===''?null:$(id).valueAsNumber;
  return {maxUses:value('maxUses'),minIdle:value('minIdle')};
}
function setTempCriteria(values={}){
  for(const id of ['maxUses','minIdle'])$(id).value=values[id]??'';
  $('resetTemp').disabled=!$('maxUses').value&&!$('minIdle').value;
}
for(const id of ['maxUses','minIdle']){
  $(id).oninput=()=>{
    const input=$(id);
    if(!input.validity.valid){
      input.value=Number.isFinite(input.valueAsNumber)?Math.max(0,Math.min(2147483647,Math.floor(input.valueAsNumber))):'';
    }
    $('resetTemp').disabled=!$('maxUses').value&&!$('minIdle').value;
    search(0,130);
  };
}
$('resetTemp').onclick=()=>{setTempCriteria();search()};
function usageTime(seconds,full=false){
  if(!seconds)return '—';
  const d=new Date(seconds*1000),pad=n=>String(n).padStart(2,'0');
  return d.getFullYear()+'-'+pad(d.getMonth()+1)+'-'+pad(d.getDate())+' '+pad(d.getHours())+':'+pad(d.getMinutes())+(full?':'+pad(d.getSeconds()):'');
}
function usageCell(key,usage){
  if(!usage)return node('span','—');
  if(key==='lastUsed'){
    const time=node('span',usageTime(usage.lastUsed));
    time.title=usageTime(usage.lastUsed,true)+(usage.created===usage.lastUsed?'（按创建时间）':'');
    return time;
  }
  return node('span',number(usage[key]));
}
function usageDetail(temporary,usage){
  $('weightFact').hidden=temporary;
  $('tempCount').hidden=$('tempInfo').hidden=!temporary;
  if(!temporary)return;
  $('useCount').textContent=usage?number(usage.uses):'—';
  const info=$('tempInfo');
  info.replaceChildren();
  if(!usage){info.textContent='无法读取这条记录的使用信息。';return}
  for(const [label,value] of [['最近使用',usageTime(usage.lastUsed,true)],['闲置时间',number(usage.idle)+' 天'],['创建时间',usageTime(usage.created,true)]]){
    const line=node('div');
    line.append(node('span',label),node('time',value));
    info.append(line);
  }
  if(usage.created===usage.lastUsed)info.append(node('small','未找到更晚的使用记录，按创建时间计算闲置天数。'));
}
function rowMetric(row){
  return books[row.book].group==='temp'?(row.temp?number(row.temp.uses)+' 次':'—'):row.weight||'—';
}
