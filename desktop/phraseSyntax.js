// 根据 WindInputDocs 的「命令短语」「命令直通车」整理。所有示例均为文本，不尝试在 WDM 执行。
const PhraseSyntax=(()=>{
  const entries=[],lookup=new Map();
  let group;
  function add(key,name,signature,description,example,notes='',kind='syntax'){
    const item={id:'ref:'+key,key,name,signature,description,example,notes,group,kind};
    entries.push(item);
    lookup.set(key,item);
  }
  group='短语写法';
  add('入门','从编码到上屏','编码 → 候选 → 选中后的效果','把常用内容存成短语。编码单独填，例如 dz，正文只写要输入的文字。','周一至周五，上午九点见。',
    '在中文状态下输入完整编码，从候选中选出这段文字。权重越大越靠前，权重相同时顺序数字小的在前。\n看不到候选时，先检查分库、短语和当前方案是否启用命令短语，再查函数拼写、大小写、引号和参数。结果为空时也可能没有候选。');
  add('$CC','显示名称，执行动作','$CC(显示名, 动作, …)','候选先显示第一项。选中时，清风按顺序执行后面的动作。','$CC("我的邮箱", type("hello@example.org"))',
    '显示名可以用文字或取值函数。open、type 等动作放在显示名后面。显示和选中各计算一次，随机数或时间可能不同。\n可以连续写多个动作。最后可加 {prefix: false, on_error: "stop"} 限制前缀和失败后的行为。');
  add('$CC1','命令的另一种写法','$CC1(显示名, 动作, …)','单独使用时与 $CC 一样，默认允许按编码前缀列出。','$CC1("回信", type("已收到来信。"))','在 $SS 里只能嵌入 $CC。');
  add('$AA','展开单个字符','$AA(组名, 字符串)','每个字符各占一个候选，适合符号、序号。','$AA("方向", "←↑→↓")','完整编码没有重码时直接展开。有重码时先选组名，再选字符。');
  add('$SS','组合多条候选','$SS(组名, 成员, …)','每项可以是一段完整文字或一条 $CC 命令，选中哪项就使用哪项。','$SS("问候", "早上好！", "晚安。", $CC("日期", type(now())))',
    '成员用英文逗号隔开，不可嵌套 $SS、$AA、$CC1。组内命令不能单独设 prefix。重码时先选组名，按退格通常可收起。');
  add('prefix','按前缀显示','{prefix: false}','放在命令最后，设为 false 时需要输入完整编码。','$CC("文档", open("https://windinput.com/docs"), {prefix: false})','省略时默认参与前缀列举。还受最短前缀设置 input.phrase.min_prefix 影响，默认 2。');
  add('on_error','动作失败时停止','{on_error: "stop"}','默认 continue 会继续执行后续动作。选 stop 可在失败时中止。','$CC("复制", clip.copy("早安"), ui.toast("已复制"), {on_error: "stop"})','与 prefix 同时使用时写在同一对大括号里。');
  add('表达式','嵌入函数与传参','{函数(参数)}','在文字中用大括号插入结果。调用里再用函数时直接写函数名和括号。','今天是{date("M月D日 星期WC")}，请查收。',
    '用英文标点。字符串用双引号，数值直接写。零参数调用也可省略括号。位置参数在前，具名参数如 jump=2 在后，同名只能写一次。\n序号一般从 1 开始。取不到内容常返回空串，函数名或参数写错会使候选消失或动作失败。');
  add('转义','引号、换行与路径','\\"   \\\\   \\n   \\t   \\{   \\}   $$','在命令的字符串里，反斜杠写两次，英文双引号前加反斜杠。用 \\n 换行，\\t 插入制表符。','$CC("看笔记", open("D:\\\\笔记\\\\今天.txt"))',
    '共享路径开头写四个反斜杠。要保留大括号可写 \\{ 和 \\}。文字里的 $$ 表示一个美元符号。');
  add('占位符','制作 WDM 模板','__1__   __2__   …','在模板中用两个下划线包住编号。使用时按 Tab 跳转，直接改掉选中的文字。','$CC("__1__", type("__2__"))',
    '重复编号联动填写。__1__ 是你添加短语时替换的内容，$Y 和 {date("MM-DD")} 会原样保存，由清风在输入时计算。','slot');
  group='日期与时间';
  const value=(key,name,args,desc,sample,notes)=>add(key,name,key+'('+args+')',desc,'{'+key+'('+sample+')}',notes,'value');
  value('date','日期、星期与偏移','格式, 偏移量可省略','格式中 YYYY 或 YY 表示年，MM、DD 补零，M、D 不补零。WC 是中文星期。','"YYYY年M月D日 星期WC", "+1d"',
    '明天 +1d，昨天 -1d，后天 +2d，下周 +1w，上月 -1M，明年 +1y。必须带正负号和整数，月份用大写 M。月底超出时取目标月的最后一天。\nYC、MC、DC 为中文年月日。农历可用 LY、LZ、LYN、LM、LD、LMD、LF，支持 1900 至 2100 年。ts 和 tsms 是时间戳。也可混写时间格式，避免在格式中写英文单词和 %。');
  value('time','时分秒','格式可省略','默认 HH:mm:ss。HH 为 24 小时制，h 为 12 小时制。mm、ss 补零，m、s 不补零。','"HH:mm"','大写 MM 表示月份，小写 mm 表示分钟。也支持 date 的日期格式。');
  value('now','当前日期与时间','','按 YYYY-MM-DD HH:mm:ss 输出当前时间。','','改格式或算明天时用 date。');
  group='编码与取值';
  value('clip','读剪贴板','','读取剪贴板中的纯文字。复制的是图片或没有文字时得到空串。','','配合 type(clip()) 可输入文字，clip.copy 则把内容写入剪贴板。');
  value('code','触发编码','起点可省略','返回输入的编码。填 2 表示从第 2 个字符起取到结尾。','');
  value('tail','取后半段','文字, 起点','从指定字符取到末尾，例如把 abcde 变为 cde。','"abcde", 3');
  value('last','上屏历史','序号可省略','从最近一次上屏往前数。默认 1，2 表示上上次。','2','只有真正输入的文字才计入历史。序号无效或历史不够时得到空串。');
  for(const [key,name] of [['app','前台进程名'],['title','窗口标题'],['sel','选中文字']])
    value(key,name,'','Windows 上返回空串。清风在 macOS 上才提供'+name+'。','','title 在 macOS 上还需要辅助功能授权。');
  value('env','环境变量','名称','读取清风进程启动时的环境变量，未找到时返回空串。','"USERNAME"','访问清风自己的目录可直接用 '+ '${USER_DATA} 等目录变量。');
  value('uuid','随机标识','格式可省略','生成随机 UUID。n 去连字符，u 转大写，nu 同时应用。','"nu"','显示名和动作分别调用会得到两个值。');
  value('config.get','读取配置','键路径','读取指定配置项的当前值。','"ui.theme.name"');
  value('dict.rev','反查编码与读音','文字, 序号, format=格式, min_len=码长','默认反查第一个字。序号从 1 开始，format 调整显示，min_len 筛选最短码长。','clip(), 1, min_len=2',
    '只有文字必填。格式可写 format="${char} ${code_all} ${pinyin}"。也可用 ${code}、${chaizi}、${chaizi_code}。查不到时返回空串，用固定名称的 $CC 可以保留入口。');
  group='文字与计算';
  for(const [key,name,description,sample] of [
    ['len','统计字数','按字符计数，中文也按一个字计。','"春风"'],
    ['upper','转成大写','将有大小写的字母转为大写。','clip()'],
    ['lower','转成小写','将有大小写的字母转为小写。','clip()'],
    ['reverse','倒序文字','按字符把文字反过来排列。','"甲乙丙"'],
    ['url','网址编码','适合拼接搜索参数。空格会转成加号。','clip()'],
    ['html','HTML 转义','转换角括号、与号等 HTML 特殊字符。','"<风>"'],
    ['json','JSON 字符串','转义文字，结果包含外层双引号。','clip()'],
    ['base64','Base64 编码','把文字编码为标准 Base64，必要时在末尾补等号。','"晴"']
  ])value(key,name,'文字',description,sample);
  value('trim','去掉首尾字符','文字, 字符集可省略','默认去首尾空白，指定字符集时去掉两端属于该集合的字符。','"__标题__", "_"');
  value('sub','截取一段','文字, 开始, 结束可省略','含起止字符，省略结束时取到末尾。负数从末尾起算，-1 是最后一个。','"东南西北", 2, 3');
  value('replace','查找替换','文字, 查找, 替换为','按原样查找并替换所有匹配的内容。','clip(), "；", "。"');
  value('regex','正则替换','文字, 模式, 替换为','用正则表达式替换。模式中的反斜杠要写两次，量词的大括号要写成 \\{ 和 \\}。','clip(), "\\\\s+", " "','用 ${1}、${2} 引用捕获组。');
  value('split','拆分取一段','文字, 分隔符, 序号','从 1 开始选取，负数倒数。示例得到「蓝」。','"红/绿/蓝", "/", -1');
  value('concat','拼接多段','片段, …','按顺序连接文字或函数返回的内容。','"《", clip(), "》"');
  value('default','为空时替代','文字, 备用内容','第一个参数为空串时改用第二个参数。','clip(), "暂无内容"');
  value('calc','算术计算','算式','支持 +、-、*、/、% 取余、小数、正负号和英文括号。','"(7+5)*2"','用英文符号，不支持乘方、科学计数法或数学函数。');
  value('num','进制转换','数字文本, 输出进制','按前缀识别输入进制，结果可选 2、8、10、16 进制。','"0xff", 10','十六进制结果为小写，不带 0x。');
  value('help','查询函数','函数名','返回清风内置的简短说明，查不到时为空。','"date"');
  group='输入与按键';
  function action(key,name,args,description,sample,notes='',chain=''){
    const call=key+'('+sample+')';
    add(key,name,key+'('+args+')',description,'$CC("'+name+'", '+(chain||call)+')',notes,'action');
    lookup.get(key).call=call;
  }
  action('type','输入文字','文字','把结果直接输入到光标处，剪贴板保持原样。','"已收到，谢谢！"','里面可写带引号的文字，也可直接用 clip()、last() 等取值函数。');
  action('clip.copy','复制到剪贴板','文字','替换剪贴板中的内容，随后可用 Ctrl+V 粘贴。','"hello@example.org"');
  action('clip.paste','粘贴剪贴板','','向当前程序发送 Ctrl+V，由程序决定如何粘贴。','');
  const combo='组合键用 + 连接 Ctrl、Shift、Alt、Win 和主键。可用字母、数字、F1 至 F24、Home、Enter、Comma 等，也可写 vk:0x5D 指定 Windows 虚拟键。';
  action('key.tap','按一次快捷键','按键','向当前应用发送一次按键或组合键。','"Ctrl+A"',combo);
  action('key.seq','依次按键','按键, …','按顺序发送多次按键。示例先到行首，再选到行尾。','"Home", "Shift+End"',combo);
  for(const [key,name] of [['key.hold','按住按键'],['key.release','松开按键']])
    action(key,name,'按键','hold 按住，release 松开。两者须成对使用。','"Shift"',combo,'key.hold("Shift"), key.tap("Right"), key.release("Shift")');
  action('key.sleep','等待片刻','毫秒','在两次动作间暂停，给程序留出响应时间。单次最多 5000 毫秒。','150','','key.tap("Home"), key.sleep(150), key.tap("End")');
  action('key.type','模拟键入','文字','通过系统按键接口输入 Unicode 文字。换行和制表符会产生 Enter 和 Tab 按键。','"第一行\\n第二行"','注意目标应用可能把回车当成发送。');
  action('ime.pair','配对符号','左段, 右段, jump=格数','输入左右两段，将光标放在中间。开启标点配对后，用清风设置的跳出键越过右段。','"「", "」"','jump 可省略，默认按右侧字符数计算。多个配对连续写时，从内向外依次跳出。');
  action('ime.undo_commit','撤销上屏','','根据最近一次上屏的字数向前删除。','','移动过光标时可能删到其他文字。');
  group='网页与程序';
  action('open','打开网址或文件','目标','用浏览器打开网址，或用系统关联程序打开文件和目录。','"https://windinput.com"','网址带上 https://。命令字符串中路径写成 D:\\\\笔记。');
  action('web.search','搜索网页','引擎, 关键词','可选 baidu、bing、google、zdic。搜索内容会发送给所选网站。','"bing", "清风输入法"');
  action('proc.run','启动程序','程序, 参数…, cwd=目录, verb=操作, show=窗口','程序和各个参数分开写。可在末尾指定工作目录 cwd、操作 verb 和窗口状态 show。','"notepad.exe"',
    '可选 verb 有 open、edit、print、explore、properties、runas，最后一项会请求管理员授权。show 可用 normal、min、max、hidden。只运行可信程序。');
  action('proc.shell','运行命令行','命令行, cwd=目录','交给系统命令解释器执行。cwd 指定工作目录，可以省略。','"echo hello"','仅用已核对的固定命令，避免将剪贴板内容拼成命令。');
  group='清风与设置';
  const targets='cn-en 中英文、fullshape 全半角、s2t 简转繁、t2s 繁转简、toolbar 工具栏。emoji 控制表情候选，emoji:模块id 控制单个词表，dict:库id 控制注释词库。';
  action('ime.toggle','切换状态','目标','将当前状态切换到下一个。comment 切换默认和详细注释。','"comment"',targets+'\nlayout、candwin、preedit 只能循环切换。');
  action('ime.set','指定状态','目标, 状态','用 on 开启、off 关闭。cn-en 的 on 表示中文。comment 请用 default 或 detail。','"comment", "detail"',targets);
  action('ime.schema','切换方案','方案 ID','切换并记住已安装的方案，参数用方案 ID。','"pinyin"');
  action('ime.theme','切换主题','主题名称','按已安装的完整主题名称切换。','"示例主题"');
  action('ime.theme_cycle','轮换主题','方向可省略','next 为下一款，prev 为上一款。','"next"');
  action('ime.reload','重载配置','','重新读取并应用用户配置。配置无法解析时沿用原来的设置。','');
  action('setting.open','打开设置页','页面, 附加参数可省略','用页面 ID 跳转到清风设置。空字符串打开默认页。','"dict"',
    'schema 方案、input 输入、keys 按键、ui 外观、dict 词库、sync 同步、advanced 高级、about 关于。import 打开导入并读取剪贴板。\n第二个字符串可传设置工具参数，如 "--schema=pinyin --type=freq"。');
  action('dict.add','添加用户词','词语, 编码可省略','写入清风用户词库。省略编码时，按当前方案推导。','"春江花月"');
  action('sync.now','立即同步','','执行一次清风数据同步，未启用同步时会给出提示。','');
  action('config.set','写入配置','键路径, 值','按键路径写入配置，使用前核对目标项和允许的值。','"ui.theme.name", "示例主题"');
  action('config.toggle','切换配置','键路径','翻转布尔配置或切换到下一个枚举值。不能用于候选显示名。','"ui.comment.enabled"','示例将切换候选注释开关。');
  action('wind.cli','调用清风命令行','子命令, 参数…, toast=提示, ok=成功文案, wait=毫秒','单个字符串会按空白拆分。分开传参时每个字符串保持完整，适合含空格的路径。','"schema", "rebuild"',
    '示例会重建词库缓存。toast 可选 on、off、error，分别表示总是提示、关闭、仅失败时提示。ok 自定成功提示。wait 默认 10000 毫秒，0 表示不等待。');
  action('ui.toast','显示桌面提示','内容, kind=类型, color=颜色, pos=位置, ms=毫秒','只有内容必填。kind 可用 info、success、error，color 可用 #RRGGBB 或 #RRGGBBAA。','"已处理", kind="success", ms=1800',
    '默认显示 2500 毫秒。pos 默认 bottom_center，另有 center、top、top_center、top_left、top_right、bottom_left、bottom_right。');
  group='短语变量';
  for(const [id,name] of Object.entries({
    Y:'四位年',YYYY:'四位年（同 $Y）',YY:'两位年',M:'月份',MM:'两位月份',D:'日期中的日',DD:'两位日期',
    HH:'两位小时',mm:'两位分钟',ss:'两位秒',WC:'中文星期',YC:'中文年份',MC:'中文月份',DC:'中文日期',
    ts:'秒级时间戳',tsms:'毫秒时间戳',LY:'农历干支年',LZ:'生肖',LYN:'农历年数字',LM:'农历月',LD:'农历日',
    LMD:'农历月日',LF:'传统节日',uuid:'随机 UUID',APP_DIR:'清风安装目录',USER_DATA:'漫游用户数据目录',LOCAL_DATA:'本机数据目录'
  })){
    const dir=id.includes('_'),key=dir?'${'+id+'}':'$'+id;
    add(key,name,key,'输入时由清风替换为'+name+'。'+(id==='LF'?'非节日当天为空。':id==='WC'?'例如「日」，前面可以写「星期」。':''),
      id==='WC'?'星期$WC':key,dir?'用完整的目录变量名。拼接路径时注意命令字符串中的反斜杠要写两次。':
        '也可写成 ${'+id+'}。区分大小写，紧跟英文字母时用大括号分开。要保留美元符号请写 $$。','variable');
  }
  function search(item,q){
    return !q||[item.key,item.name,item.signature,item.description,item.example,item.notes,item.group].join(' ').toLowerCase().includes(q);
  }
  return {entries,lookup,search};
})();
