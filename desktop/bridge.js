// WebView2 消息封装沿用 WTM。窗口事件与词库推送无需回执，主动请求按 id 接收结果。
const bridge=window.chrome.webview,requests=new Map();
let serial=crypto.getRandomValues(new Uint32Array(1))[0]%1700000000;
const post=(op,args={})=>bridge.postMessage({op,args});
function send(op,args={}){
  return new Promise((resolve,reject)=>{
    const id=++serial;
    requests.set(id,{resolve,reject});
    try{bridge.postMessage({id,op,args})}
    catch(error){requests.delete(id);reject(error)}
  });
}
bridge.addEventListener('message',({data})=>{
  const req=requests.get(data.id);
  if(!req)return;
  requests.delete(data.id);
  if(data.error)req.reject(new Error(data.error));else req.resolve(data.data);
});
function applyUiTheme(uiTheme){
  WtmUI.theme(document.documentElement,uiTheme);
  post('windowTheme',{theme:uiTheme});
}
function syncCaptionSettings(){
  const button=$('settings'),open=!$('preferences').hidden;
  const disabled=loading||!!document.querySelector('dialog[open]')||$('sidebar').inert||document.body.inert;
  button.disabled=disabled;
  button.setAttribute('aria-expanded',open);
  setKeyHint(button,'settings',open?'返回':'设置');
  post('captionSettings',{open,enabled:!disabled,tip:button.title});
}
