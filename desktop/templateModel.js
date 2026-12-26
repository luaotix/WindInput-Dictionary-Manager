// 模板只生成清风原文。样例用于说明，永远不作为实际填写值保存。
const PhraseModel=(()=>{
  const types={text:'单行文本',multi:'多行文本',file:'文件',folder:'目录',number:'数字',choice:'选项',list:'候选列表'};
  const builtins=[],inserts=[];
  const field=(name,type='text',initial='',options=[])=>({name,type,initial,options});
  const choice=(name,...choices)=>field(name,'choice',choices[0],choices);
  let group;
  function add(id,name,description,body,fields=[],sample=[],docs='commands'){
    fields=fields.map((f,i)=>({...(typeof f==='string'?field(f):f),slot:String(i+1)}));
    builtins.push({id,name,description,body,fields,group,sample,docs});
  }
  group='文本与上屏';
  add('type','显示简称，上屏全文','候选只显示简短的名称，选中后输入完整内容。','$CC("__1__", type("__2__"))',
    ['候选显示',field('上屏内容','multi')],['收到','好的，已经收到，谢谢！']);
  add('pair','配对符号','一次输入左右两段，光标停在中间。需开启清风的标点配对。','$CC("__1____2__", ime.pair("__1__", "__2__"))',
    ['左符号','右符号'],['「','」']);
  add('copy','复制一段文字','选中后把文字放进剪贴板。','$CC("__1__", clip.copy("__2__"))',
    ['候选显示',field('复制内容','multi')],['邮箱','hello@example.org']);
  add('again','重复上次输入','显示并再次输入上一次上屏的文字。','$CC(last(), type(last()))');
  group='日期与时间';
  add('date','指定日期格式','用 YYYY、MM、DD 表示年、月、日，可混排中文、星期或农历。','{date("__1__")}',[field('日期格式','text','YYYY年M月D日')]);
  add('relative','相对日期','在今天的基础上向前或向后推算，例如 +1d 为明天，-1w 为一周前。','{date("__1__", "__2__")}',
    [field('日期格式','text','YYYY-MM-DD'),field('偏移量','text','+1d')]);
  add('time','当前时间','可选择是否显示秒。','{time("__1__")}',[choice('时间格式','HH:mm:ss','HH:mm','HH时mm分')]);
  add('lunar','农历与节日','输入当天的干支年、农历月日，传统节日当天附加节日名。','$LY年$LMD$LF',[],[],'phrases');
  add('stamp','日期和时间','按年、月、日、时、分、秒输入当前时间。','{now()}');
  group='字符与候选组';
  add('symbols','字符组','一个编码展开多个单字符，按填写的顺序排列。','$AA("__1__", "__2__")',['组名','字符'],['常用标记','✓✗★☆']);
  add('list','多条候选','一个编码提供多段文字，每行一项。选择其中一项上屏。','$SS("__1__", __2__)',
    ['组名',field('候选列表','list')],['常用回复','收到。\n稍等，我看一下。\n谢谢！']);
  add('sites','网站菜单','一个编码下提供两个网站入口，可复制后扩充。','$SS("__1__", $CC("__2__", open("__3__")), $CC("__4__", open("__5__")))',
    ['组名','名称一','网址一','名称二','网址二'],['常用网站','清风','https://windinput.com','文档','https://windinput.com/docs']);
  group='打开与启动';
  for(const [id,name,type,example] of [['web','网址','text','https://windinput.com'],['file','文件','file','D:\\资料\\手册.pdf'],['folder','目录','folder','D:\\笔记']])
    add(id,'打开'+name,'用系统默认应用打开指定'+name+'。','$CC("__1__", open("__2__"))',['候选显示',field(name,type)],['打开'+name,example]);
  add('run','启动程序','选择可执行文件，选中候选时由清风启动。','$CC("__1__", proc.run("__2__"))',
    ['候选显示',field('程序','file')],['记事本','notepad.exe']);
  add('search','用网站搜索剪贴板','将剪贴板文字编码后附加到搜索地址。','$CC("__1__搜索", open("__2__{url(clip())}"))',
    ['网站名称','搜索地址'],['必应','https://www.bing.com/search?q=']);
  group='剪贴板与处理';
  add('paste','上屏剪贴板文字','显示固定名称，选中时输入剪贴板里的文字。','$CC("__1__", type(clip()))',['候选显示'],['粘贴文字']);
  add('last','上屏历史内容','从 1 开始，选择最近第几次上屏的文字。','{last(__1__)}',[field('序号','number','1')]);
  add('replace','替换文字','替换剪贴板中所有指定片段，输入处理后的文字。','$CC("__1__", type(replace(clip(), "__2__", "__3__")))',
    ['候选显示','查找','替换为'],['改为中文逗号',',','，']);
  add('upper','转成大写','将剪贴板中的英文字母转成大写后上屏。','{upper(clip())}');
  add('lower','转成小写','将剪贴板中的英文字母转成小写后上屏。','{lower(clip())}');
  add('trim','去掉首尾空白','保留剪贴板文字中间的空白，去掉两端空白后上屏。','{trim(clip())}');
  add('calc','计算剪贴板算式','选中时计算剪贴板中的算式并输入结果。','$CC("计算结果", type(calc(clip())))');
  add('reverse','反查编码','查询剪贴板内容的编码与读音。','$CC("反查编码", type(dict.rev(clip())))');
  group='按键与输入法';
  add('key','模拟快捷键','选中后向当前程序发送一个组合键。','$CC("__1__", key.tap("__2__"))',['候选显示','组合键'],['全选','Ctrl+A']);
  add('keys','连续按键','依次发送两个按键，中间可等待 0 至 5000 毫秒。','$CC("__1__", key.tap("__2__"), key.sleep(__3__), key.tap("__4__"))',
    ['候选显示','按键一',field('等待毫秒','number','100'),'按键二'],['选择当前行','Home','100','Shift+End']);
  add('toggle','切换输入状态','切换中英文、全半角、简繁、候选注释等状态。','$CC("__1__", ime.toggle("__2__"))',
    ['候选显示',choice('开关','cn-en','fullshape','s2t','t2s','comment','emoji','toolbar','layout','candwin')],['切换中英文','cn-en']);
  add('theme','切换主题','按清风主题名称切换。','$CC("__1__", ime.theme("__2__"))',['候选显示','主题名'],['换主题','示例主题']);
  add('schema','切换方案','按方案 ID 切换清风输入方案。','$CC("__1__", ime.schema("__2__"))',['候选显示','方案 ID'],['切换拼音','pinyin']);
  add('settings','打开清风设置','直接进入词库设置页。','$CC("词库设置", setting.open("dict"))');
  add('uuid','随机 UUID','每次输入时生成一个新标识。','{uuid()}');

  // 按具体操作解释预制模板。示例编码由用户自行指定，仅用于演示。
  const examples={
    type:['shd','候选里看到「收到」，选中后输入「好的，已经收到，谢谢！」。','把简短的提示写在第一格，长句写在第二格。type 会直接输入文字，剪贴板内容保持不变。'],
    pair:['kh','选中「」后，光标落在两个引号中间，可以直接写字。','每个编号出现两次，只需填一次。开启标点配对后，可以用清风设置的跳出键越过右侧符号。'],
    copy:['yx','选中「邮箱」，剪贴板变成 hello@example.org，随后可以粘贴。','clip.copy 会替换剪贴板中的内容。想直接把邮箱填到光标处，可用「显示简称，上屏全文」。'],
    again:['zfs','上一次输入了「明天见」，这次选中候选又会输入「明天见」。','last() 读取最近一次通过清风输入的文字，打开网址等操作不算一次文字输入。'],
    date:['jtrq','假设今天是 2026 年 6 月 8 日，选中后输入「2026年6月8日」。','YYYY 是四位年，M、D 是月和日。改成 YYYY-MM-DD 得到 2026-06-08，加上 星期WC 还能显示星期。'],
    relative:['mtrq','假设今天是 2026 年 6 月 8 日，选中后输入「2026-06-09」。','偏移量要带正负号。-1d 是昨天，+1w 是下周的今天，+1M 是下个月，+1y 是明年。'],
    time:['sj','上午九点零五分七秒，选中后输入「09:05:07」。','HH 表示 24 小时制的小时，mm 表示分钟，ss 表示秒。注意大写 MM 表示月份。'],
    lunar:['nlj','端午节当天可以得到「丙午年五月初五端午节」这样的日期。','LY 是干支年，LMD 是农历月日，LF 只在传统节日有内容。想显示生肖可以加 $LZ。'],
    stamp:['rqsj','例如在 2026 年 6 月 8 日上午九点整，输入「2026-06-08 09:00:00」。','now() 使用固定的日期和时间格式。想用作文件名，可选「指定日期格式」填 YYYYMMDD-HHmmss。'],
    symbols:['bj','可以从 ✓、✗、★、☆ 中选一个符号输入。','字符之间无需分隔。$AA 按单个字符拆开，想让一整句话成为一个候选，请用「多条候选」。'],
    list:['hf','可以从三条回复中选一句，例如「稍等，我看一下。」。','每行填一条，空行会跳过。$SS 保留每一条的完整内容，遇到重码时先选组名再选句子。'],
    sites:['wz','选「清风」访问网站首页，选「文档」打开清风文档。','$SS 可以把几条 $CC 命令放在同一个菜单里。每个站点用一个名称和一个完整网址。'],
    web:['qfw','选「打开网址」，默认浏览器打开清风官网。','填写带 https:// 的完整网址。open 会打开网页，若只想输入链接文字，请选「显示简称，上屏全文」。'],
    file:['sc','选「打开文件」，系统会用默认应用打开 D 盘资料目录里的手册。','可以点「浏览」选择文件。路径框里照常填写，WDM 会把反斜杠转换为清风命令里的写法。'],
    folder:['bjml','选「打开目录」，文件资源管理器打开 D 盘的笔记目录。','点「浏览」选一个已有目录。路径框里用单个反斜杠，直接编写命令原文时每个反斜杠要写两次。'],
    run:['jsb','选「记事本」后启动 Windows 记事本。','proc.run 启动指定程序。请通过「浏览」选择你信任的程序，程序路径框只填可执行文件的路径。'],
    search:['ss','复制「清风输入法」后选「必应搜索」，浏览器打开相应的搜索结果。','搜索地址填到查询参数的等号为止。选中时会把剪贴板文字发送给这个网站，请先确认复制的内容。'],
    paste:['jtb','先复制「会议纪要」，再选「粘贴文字」，光标处会输入「会议纪要」。','clip() 读取当前剪贴板里的纯文本。若只复制了图片或剪贴板为空，就没有文字可输入。'],
    last:['ls','序号填 1 会取出上一次输入的文字，改成 2 会取出上上次的文字。','从 1 开始倒数。历史记录不够时取到空文本，可能看不到这条候选。'],
    replace:['th','复制「甲,乙,丙」，选中后输入「甲，乙，丙」。','replace 会替换所有相同的片段。这里改变的是输入结果，剪贴板里的原文保持不变。'],
    upper:['dx','复制「Hello」，选中后输入「HELLO」。','只转换有大小写之分的字母。数字、标点和中文保持原样。'],
    lower:['xx','复制「Hello」，选中后输入「hello」。','适合统一英文大小写，原剪贴板内容可以继续使用。'],
    trim:['qkg','复制一段前后带空格的文字，选中后输入清理过的内容。','trim 只去掉开头和结尾的空白，单词之间的空格会保留。'],
    calc:['js','先复制「12*3+4」，选「计算结果」后输入「40」。','clip() 读取复制的算式，calc 计算结果。乘除用 * 和 /，可用英文括号指定顺序。'],
    reverse:['fc','复制「清风」后选「反查编码」，得到第一个字「清」的编码和读音。','dict.rev 默认只查第一个字。手写 dict.rev(clip(), 2) 可以改查第二个字。'],
    key:['qx','在文本框里选「全选」，当前应用会收到 Ctrl+A。','组合键用加号连接，如 Ctrl+Shift+S。只有在清风候选中选中该项才发送按键，效果取决于当前应用。'],
    keys:['zxh','在常用文本编辑器中，先移到行首，等 100 毫秒，再选到行尾。','用 key.sleep 给应用留出响应时间，单位是毫秒，范围 0 到 5000。按键会发送到当前应用。'],
    toggle:['zh','选「切换中英文」，清风会在中文与英文输入之间切换。','cn-en 切换中英文，fullshape 切换全半角，s2t 和 t2s 控制简繁转换，comment 切换候选注释。'],
    theme:['zt','选「换主题」后，清风切换到填写的主题。','先在清风确认已安装的主题名，按原名填写。示例主题名仅作演示。'],
    schema:['fa','选「切换拼音」后，清风切到拼音方案并记住选择。','填写方案 ID，例如 pinyin 或 wubi86。请先确认该方案已经安装。'],
    settings:['cksz','选「词库设置」，直接打开清风设置的词库页。','setting.open 通过页面 ID 定位。把 dict 改成 input 可以打开输入设置，改成 ui 可以打开外观设置。'],
    uuid:['sjid','得到一串带连字符的随机标识，可用于给不同条目编号。','每次生成的值都会变化。写成 {uuid("n")} 可以去掉连字符。']
  };
  for(const t of builtins)[t.code,t.effect,t.help]=examples[t.id];

  for(const [category,items] of [
    ['日期与时间',[['今天 · 年月日','{date("YYYY年M月D日")}'],['今天 · 短日期','{date("YYYY-MM-DD")}'],['明天','{date("YYYY年M月D日", "+1d")}'],['昨天','{date("YYYY年M月D日", "-1d")}'],['星期','星期$WC'],['农历','$LY年$LMD$LF'],['当前时间','{time()}'],['日期和时间','{now()}'],['秒级时间戳','$ts'],['毫秒时间戳','$tsms']]],
    ['文字与取值',[['剪贴板','{clip()}'],['上次上屏','{last()}'],['当前编码','{code()}'],['随机 UUID','{uuid()}'],['剪贴板转大写','{upper(clip())}'],['剪贴板转小写','{lower(clip())}'],['去掉首尾空白','{trim(clip())}'],['反查剪贴板','{dict.rev(clip())}'],['网址编码','{url(clip())}'],['剪贴板计算','{calc(clip())}']]],
    ['清风目录',[['安装目录','$'+'{APP_DIR}'],['用户数据目录','$'+'{USER_DATA}'],['本机数据目录','$'+'{LOCAL_DATA}']]]
  ])for(const [name,value] of items)inserts.push({category,name,value});

  const tag=slot=>'__'+slot+'__',pattern=/__(\d+)__/g;
  const slots=body=>[...new Set([...body.matchAll(pattern)].map(m=>m[1]))].sort((a,b)=>Number(a)-Number(b));
  // 0.2.2 的占位符用名称关联。打开时仅转换内存副本，保留名称、默认值、类型和分库引用。
  function upgrade(t){
    if(t.fields.every(f=>f.slot!==undefined))return;
    if(t.fields.some(f=>f.slot!==undefined))throw Error('占位符格式不一致。');
    t.fields.forEach((f,i)=>f.slot=String(i+1));
    t.body=t.body.replace(/〔([^〔〕\r\n]+)〕/gu,(_,name)=>{
      const f=t.fields.find(x=>x.name===name);
      if(!f)throw Error('找不到原有占位符。');
      return tag(f.slot);
    });
  }
  const escape=s=>s.replace(/[\\"{}$\n\r\t]/g,c=>'\\'+({'\n':'n','\r':'r','\t':'t'}[c]||c));
  const unescape=s=>s.replace(/\\([\\"{}$nrt])/g,(_,c)=>({n:'\n',r:'\r',t:'\t'}[c]||c));
  // 片段保留原有表达式。只有放在双引号内的填写项按命令字符串转义。
  function parse(t){
    const parts=[];
    const command=/^\s*\$(CC1?|SS|AA)\s*\(/.test(t.body);
    let last=0,quoted=false,depth=0;
    for(const m of t.body.matchAll(pattern)){
      const fixed=t.body.slice(last,m.index);
      for(let i=0;i<fixed.length;i++){
        if(fixed[i]==='\\')i++;
        else if(fixed[i]==='"'&&(command||depth))quoted=!quoted;
        else if(!quoted&&fixed[i]==='{')depth++;
        else if(!quoted&&fixed[i]==='}'&&depth)depth--;
      }
      parts.push({fixed,quoted,expression:command||depth>0,field:t.fields.find(f=>f.slot===m[1])});
      last=m.index+m[0].length;
    }
    return {parts,end:t.body.slice(last),command};
  }
  function check(t){
    if(!t.name.trim()||t.name.length>64)return '请填写模板名称，最多 64 个字。';
    if(!t.body.trim()||t.body.length>10000)return '请填写模板内容，最多 10000 个字符。';
    if(t.fields.length>60)return '一个模板最多支持 60 个占位符。';
    if(slots(t.body).some(s=>!(/^[1-9]\d{0,3}$/.test(s))))return '占位符从 __1__ 开始编号，数字前不加 0，最多四位。';
    if(new Set(t.fields.map(f=>f.name)).size!==t.fields.length)return '两个占位符用了相同的名称，请修改其中一个。';
    const {parts}=parse(t);
    for(const {field:f,quoted,expression} of parts){
      if(!f||!Object.hasOwn(types,f.type)||!f.name.trim()||f.name.length>40)return '请检查占位符的名称和类型。';
      if(f.type==='list'&&quoted)return '候选列表需要放在引号外，例如 $SS("回复", __2__)。';
      if(expression&&!quoted&&!['number','list'].includes(f.type))return '请把「'+f.name+'」放在英文双引号内。';
      if(f.type==='choice'&&(!f.options.length||!f.options.includes(f.initial)))return '请为「'+f.name+'」填写选项并选择默认值。';
      if(!['multi','list'].includes(f.type)&&/[\r\n]/.test(f.initial))return '「'+f.name+'」的默认值只能有一行。';
      if(f.type==='number'&&f.initial&&!/^-?\d+$/.test(f.initial))return '「'+f.name+'」的默认值须为整数。';
    }
    if(t.fields.some(f=>!parts.some(p=>p.field===f)))return '请检查未使用的占位符。';
    return '';
  }
  function render(t,values,preview=false){
    const {parts,end}=parse(t);
    let result='';
    for(const {fixed,quoted,field:f} of parts){
      const raw=values.get(f.name)??f.initial;
      let v=raw;
      if(!v&&(preview===true||preview&&preview.has(f.slot)))v=tag(f.slot);
      else if(f.type==='list')v=v.split(/\r?\n/).filter(s=>s.trim()).map(s=>'"'+escape(s)+'"').join(', ');
      else if(quoted)v=escape(v);
      else if(f.type!=='number')v=v.replaceAll('$','$$$$').replace(/[{}]/g,c=>'\\'+c);
      result+=fixed+v;
      if(result.length>10000)return result;
    }
    return result+end;
  }
  function endQuote(word,start){
    while(start<word.length&&word[start]!=='"')start+=word[start]==='\\'?2:1;
    return start;
  }
  // 仅识别可无损还原的完整字符串，不用用户模板构造正则。
  function match(t,word,editing=false){
    const {parts,end}=parse(t),values=new Map();
    if(!parts.length)return editing&&word===t.body?values:null;
    if(!editing&&!parts[0].fixed)return null;
    function finish(){
      if(render(t,values)!==word)return null;
      if(editing)for(const f of t.fields)if(values.get(f.name)===tag(f.slot))values.set(f.name,'');
      return values;
    }
    if(t.body===builtins.find(x=>x.id==='pair').body){
      const m=/^\$CC\("(?:\\.|[^"\\])*", ime\.pair\("((?:\\.|[^"\\])*)", "((?:\\.|[^"\\])*)"\)\)$/.exec(word);
      if(!m)return null;
      t.fields.forEach((f,i)=>values.set(f.name,unescape(m[i+1])));
      if([...values.values()].some(s=>/[\r\n]/.test(s)))return null;
      return finish();
    }
    const pending=new Set();
    let offset=0;
    for(const [i,{fixed,quoted,field:f}] of parts.entries()){
      if(!word.startsWith(fixed,offset))return null;
      offset+=fixed.length;
      const next=parts[i+1]?.fixed??end;
      let stop=offset,value;
      if(editing&&word.startsWith(tag(f.slot),offset)&&word.startsWith(next,offset+tag(f.slot).length)){
        stop=offset+tag(f.slot).length;
        pending.add(f.slot);
        value='';
      }else if(f.type==='list'){
        const rows=[];
        while(word[stop]==='"'){
          const begin=stop+1;
          stop=endQuote(word,begin);
          if(stop>=word.length)return null;
          rows.push(unescape(word.slice(begin,stop++)));
          if(!word.startsWith(', "',stop))break;
          stop+=2;
        }
        value=rows.join('\n');
      }else if(quoted){
        const suffix=next.indexOf('"');
        if(suffix<0)return null;
        stop=endQuote(word,offset)-suffix;
      }else if(next)stop=word.indexOf(next,offset);
      else if(i===parts.length-1)stop=word.length;
      if(stop<offset||(!editing&&stop===offset))return null;
      value??=unescape(word.slice(offset,stop));
      // textarea 会把 CR 和 CRLF 规范成 LF，这类原文不能交给表单回填。
      if((values.has(f.name)&&values.get(f.name)!==value)||value.includes('\r')||(!['multi','list'].includes(f.type)&&value.includes('\n'))||
        (f.type==='choice'&&!f.options.includes(value))||(f.type==='number'&&(!editing||value)&&!/^-?\d+$/.test(value)))return null;
      values.set(f.name,value);
      offset=stop;
    }
    if(word.slice(offset)!==end)return null;
    if(editing&&render(t,values,pending)===word)return values;
    return finish();
  }
  return {types,builtins,inserts,field,slots,upgrade,tag,render,check,match,unescape};
})();
