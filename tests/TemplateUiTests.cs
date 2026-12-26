using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Wdm.Desktop;

partial class MainWindow
{
    private async Task TestPhraseTemplates()
    {
        var folder=Directory.CreateDirectory(Path.Combine(profile,"templates")).FullName;
        using var shell=new Form{ShowInTaskbar=false,Opacity=0};
        using var app=new DictionaryWorkspace(home,folder){LaunchDomain="pinyin",LaunchScope="phraseUsers"};
        shell.Controls.Add(app.View);
        shell.Show();
        int dpi=(int)GetDpiForWindow(shell.Handle);
        void ResizeTo(int w,int h)=>shell.ClientSize=new System.Drawing.Size(w*dpi/96,h*dpi/96);
        ResizeTo(1550,1020);
        await app.InitializeAsync("nord");
        var active=app;
        Task<string> Run(string js)=>active.View.ExecuteScriptAsync(js);
        async Task Expect(string test){
            for(int i=0;i<100;i++){
                await Task.Delay(50);
                if(active.Ready&&await Run("!!("+test+")")=="true")return;
            }
            throw new Exception("模板 "+test+" "+await Run("[scope,editing,saving,loading,$('templateNotice').textContent,$('failure').textContent,$('organizerError').textContent,document.body.innerText.slice(-600),window.tplErrors]"));
        }
        async Task Shot(string name){
            if(!UiTestRun.Capture)return;
            await Task.Delay(240);
            using var file=File.Create(Path.Combine(home,"templates-"+name+".png"));
            await app.View.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
        }
        await Expect("!loading&&!$('results').inert&&scope==='phraseUsers'");
        await Run("""
          const tplErrors=[],fillT=(id,v)=>{const el=$(id);el.value=v;el.dispatchEvent(new Event('input',{bubbles:true}))};
          window.tplErrors=tplErrors;window.addEventListener('error',e=>tplErrors.push(e.message));
          const changeT=(id,value)=>{const el=$(id);el.value=value;el.dispatchEvent(new Event('change',{bubbles:true}))};
          const tabT=id=>$(id).dispatchEvent(new KeyboardEvent('keydown',{key:'Tab',bubbles:true,cancelable:true}));
          $('templateOpen').click()
          """);
        await Expect("!$('templates').hidden&&$('templateUse')&&PhraseModel.builtins.every(t=>!PhraseModel.check(t))");
        await Expect("""
          PhraseModel.builtins.every(t=>{
            const values=new Map(t.fields.map((f,i)=>[f.name,t.sample[i]??f.initial]));
            const raw=PhraseModel.render(t,values);
            return t.help&&t.code&&t.effect&&PhraseModel.match(t,PhraseModel.render(t,new Map(),true),true)&&(!t.fields.length||!!PhraseModel.match(t,raw));
          })
          """);
        await Expect("""
          !PhraseModel.match(PhraseModel.builtins.find(t=>t.id==='type'),'$CC("测试", type("甲\\r\\n乙"))') &&
          !!PhraseModel.match(PhraseModel.builtins.find(t=>t.id==='type'),'$CC("测试", type("甲\\n乙"))') &&
          !PhraseModel.match(PhraseModel.builtins.find(t=>t.id==='pair'),'$CC("甲\\n乙", ime.pair("甲\\n", "乙"))')
          """);
        await Expect("""
          $('templateList').innerText.includes('我的模板')&&$('templateList').innerText.includes('预制模板')&&
          $('templateDetail').innerText.includes('shd')&&$('templateDetail').innerText.includes('__1__')&&
          $('templateDetail').innerText.includes('好的，已经收到，谢谢！')&&
          (()=>{const t={name:'旧模板',body:'〔人名〕，你好，〔人名〕',fields:[PhraseModel.field('人名')]};
            PhraseModel.upgrade(t);return t.body==='__1__，你好，__1__'&&!PhraseModel.check(t)&&
              PhraseModel.render(t,new Map([['人名','小明']]))==='小明，你好，小明'})()
          """);
        await Shot("catalog");
        await Run("fillT('templateQuery','ime.pair');$('templateUse').click();fillT('templateValue0','「');fillT('templateValue1','」')");
        await Expect("""buildChange().word==='$CC("「」", ime.pair("「", "」"))'""");
        await Run("""
          fillT('templateValue0','');const pairRaw=$('phraseText');pairRaw.focus();pairRaw.setSelectionRange(6,6);pairRaw.click();
          fillT('phraseText',pairRaw.value.replace('__1__','【'))
          """);
        await Expect("""buildChange().word==='$CC("【」", ime.pair("【", "」"))'&&$('templateValue0').value==='【'""");
        await Run("fillT('templateValue0','「')");
        await Run("""
          changeT('templateSelect','list');fillT('templateValue0','选项');fillT('templateValue1','甲\n乙\n丙');
          document.querySelectorAll('.tplListTools button')[1].click()
          """);
        await Expect("""buildChange().word==='$SS("选项", "甲", "丙", "乙")'""");
        await Run("changeT('templateSelect','pair')");
        await Expect("$('templateValue0').value==='「'&&$('templateValue1').value==='」'");
        await Run("""
          $('cancel').click();$('add').click();fillT('phraseText','今天是');
          document.querySelector('.tplRaw button').click();
          const iq=$('templateDialog').querySelector('input');iq.value='明天';iq.oninput();document.querySelector('.tplInserts button').click()
          """);
        await Expect("""$('phraseText').value==='今天是{date("YYYY年M月D日", "+1d")}'""");
        await Run("$('cancel').click();$('add').click();fillT('editCode','shd');fillT('phraseText','收到，谢谢！')");
        await Shot("plain");
        await Run("$('cancel').click();$('newLibrary').click();fillT('libraryName','常用回复');changeT('libraryTemplate','type');$('organizerSave').click()");
        await Expect("!$('organizer').open&&!loading&&books[+scope]?.name==='常用回复'&&Templates.defaultId(books[+scope])==='type'");
        await Run("$('add').click();fillT('editCode','shd');tabT('editCode')");
        await Expect("document.activeElement.id==='templateValue0'&&$('apply').disabled");
        await Expect("""
          ['editWeight','phrasePosition','phraseEnabled'].every(k=>!$(k).closest('details')&&$(k).offsetWidth>0)&&
          !$('fields').innerText.includes('更多设置')
          """);
        await Expect("""
          $('phraseText').offsetHeight>0&&!$('phraseText').readOnly&&$('phraseText').value==='$CC("__1__", type("__2__"))'
          """);
        await Run("const rawT=$('phraseText');rawT.focus();rawT.setSelectionRange(6,6);rawT.click()");
        await Expect("rawT.value.slice(rawT.selectionStart,rawT.selectionEnd)==='__1__'");
        await Run("tabT('phraseText')");
        await Expect("rawT.value.slice(rawT.selectionStart,rawT.selectionEnd)==='__2__'");
        await Run("fillT('templateValue0','简短');tabT('templateValue0');tabT('templateValue1')");
        await Expect("""document.activeElement.id==='phraseText'&&$('phraseText').value==='$CC("简短", type("__2__"))'&&!$('failure').textContent""");
        await Run("""fillT('phraseText','$CC("手写", type("__2__"))')""");
        await Expect("$('templateValue0').value==='手写'&&!$('templateValue1').value&&$('apply').disabled");
        await Run("""fillT('phraseText','$CC("手写", type("完整内容"))')""");
        await Expect("$('templateValue1').value==='完整内容'&&!$('apply').disabled");
        await Run("""fillT('phraseText','今天是{date("YYYY-MM-DD")}')""");
        await Expect("""buildChange().word==='今天是{date("YYYY-MM-DD")}'&&!$('apply').disabled""");
        await Run("document.querySelector('.tplCustom button').click()");
        await Expect("""$('phraseText').value==='$CC("手写", type("完整内容"))'""");
        await Run("document.querySelector('.tplCustom button').click();changeT('templateSelect','');changeT('templateSelect','type')");
        await Expect("""$('phraseText').value==='今天是{date("YYYY-MM-DD")}'""");
        await Run("document.querySelector('.tplCustom button').click()");
        await Run("fillT('templateValue0','收到');tabT('templateValue0');fillT('templateValue1','好的，已经收到，谢谢！')");
        await Expect("document.activeElement.id==='templateValue1'&&!$('saveNext').disabled");
        await Shot("add");
        await Run("$('saveNext').click()");
        await Expect("!saving&&editing&&$('templateSelect').value==='type'&&!$('editCode').value&&!$('templateValue0').value&&!dirtyEditor()&&currentRows.length===1");
        await Expect("""currentRows[0].word==='$CC("收到", type("好的，已经收到，谢谢！"))'""");
        await Run("""
          fillT('editCode','shd');fillT('templateValue0','收到');fillT('templateValue1','好的，已经收到，谢谢！')
          """);
        await Expect("$('saveNext').disabled&&document.querySelector('#fields .codeSummary').textContent.includes('已收录')");
        await Run("""
          fillT('editCode','rf');fillT('templateValue0','稍候');fillT('templateValue1','请稍等。')
          """);
        await Expect("!$('saveNext').disabled");
        await Run("$('templateValue1').dispatchEvent(new KeyboardEvent('keydown',{ctrlKey:true,key:'Enter',bubbles:true,cancelable:true}))");
        await Expect("!saving&&editing&&!$('editCode').value&&$('templateSelect').value==='type'&&currentRows[0]?.code==='rf'");
        await Run("""
          fillT('editCode','ml');fillT('templateValue0','文集 "样例"');fillT('templateValue1','C:\\new\\text\n下一行\t例子');
          $('phraseText').focus()
          """);
        await Expect("""!$('apply').disabled&&buildChange().word==='$CC("文集 \\"样例\\"", type("C:\\\\new\\\\text\\n下一行\\t例子"))'""");
        await Run("$('apply').click()");
        await Expect("!editing&&!$('results').inert&&currentRows[0]?.code==='ml'");
        await Run("""
          const powerT=()=>$('results').querySelector('.phrasePower'),srcT=currentRows[0].word;
          powerT().click();powerT().click()
          """);
        await Expect("""
          !pendingLibrary&&!$('results').inert&&!$('browse').inert&&$('detail').hidden&&!editing&&!$('organizer').open&&
          powerT().getAttribute('aria-checked')==='false'&&currentRows[0].word===srcT&&!currentRows[0].phrase.enabled
          """);
        await Run("document.querySelector('#results button.columns').click()");
        await Expect("!!$('phraseEnabledSwitch')&&$('phraseEnabledSwitch').getAttribute('aria-checked')==='false'");
        await Shot("disabled");
        await Run("$('phraseEnabledSwitch').click()");
        await Expect("""
          !pendingLibrary&&!$('results').inert&&!$('detail').hidden&&!editing&&
          $('phraseEnabledSwitch')?.getAttribute('aria-checked')==='true'&&currentRows[0].word===srcT&&currentRows[0].phrase.enabled
          """);
        await Run("$('dismiss').click()");
        await Run("document.querySelector('#results button').click();$('single-edit').click()");
        await Expect("""$('templateValue1').value==='C:\\new\\text\n下一行\t例子'&&!dirtyEditor()""");
        await Run("$('cancel').click();document.querySelector('#results button').click()");
        await Expect("!$('saveAsTemplate')");
        await Run("$('templateOpen').click();$('templateNew').click();fillT('templateName','文集回复')");
        await Expect("!$('templateStudio').hidden&&!canHideWorkspace()");
        await Run("""
          const bodyT=$('templateBody');fillT('templateBody','$CC("XX", type("YY"))');
          bodyT.setSelectionRange(5,7);$('makeField').click();
          bodyT.setSelectionRange(bodyT.value.indexOf('YY'),bodyT.value.indexOf('YY')+2);$('makeField').click();
          fillT('slotName1','标题');fillT('slotName2','正文');changeT('slotType2','multi');applyUiTheme('nord-dark')
          """);
        await Expect("""$('templateBody').value==='$CC("__1__", type("__2__"))'&&!$('templateDialog').open""");
        await Shot("studio");
        await Run("$('templateSave').click()");
        await Expect("!Templates.writing&&$('templateStudio').hidden&&Templates.data.templates[0]?.name==='文集回复'");
        await Run("$('templateNew').click();fillT('templateName','问候');fillT('templateBody','__1__你好，__1__。');$('templateSave').click()");
        await Expect("!Templates.writing&&$('templateStudio').hidden&&Templates.data.templates[0].fields.length===1");
        await Run("""
          $('templateUse').click();const greet=$('phraseText');greet.focus();greet.setSelectionRange(1,1);greet.click();
          fillT('phraseText','小你好，__1__。');fillT('phraseText','小明你好，小。')
          """);
        await Expect("$('templateValue0').value==='小明'&&greet.value==='小明你好，小明。'");
        await Run("fillT('templateValue0','小明')");
        await Expect("buildChange().word==='小明你好，小明。'&&!$('templateValue1')");
        await Run("$('cancel').click();$('templateOpen').click();$('templateDelete').click();$('templateConfirm').click()");
        await Expect("!Templates.writing&&Templates.data.templates.length===1&&$('templateDetail').innerText.includes('文集回复')");
        await Run("const savedIdT=Templates.data.templates[0].id;$('templateBack').click();const revT=revision;$('manageLibraries').click();changeT('libraryTemplate',savedIdT);$('organizerSave').click()");
        await Expect("!$('organizer').open&&Templates.defaultId(books[+scope])===savedIdT&&revision===revT");
        await Run("$('add').click();fillT('templateValue0','待确认');fillT('templateValue1','今天可以发出。');fillT('editCode','dqr');applyUiTheme('green');document.documentElement.style.fontSize='18px'");
        ResizeTo(855,650);
        await Expect("!$('apply').disabled&&$('templateSelect').value===savedIdT&&dirtyEditor()");
        await Expect("$('fields').scrollWidth<=$('fields').clientWidth&&$('phraseEnabled').offsetWidth>0");
        await Shot("narrow");
        await Run("$('cancel').click();$('templateOpen').click();fillT('templateQuery','');");
        await Shot("catalog-small");
        await Expect("$('templateList').querySelector('[data-template]').textContent==='文集回复'&&$('templateUse').getBoundingClientRect().right<=innerWidth&&$('templateUse').getBoundingClientRect().bottom<=innerHeight");
        await Run("$('templateNew').click();fillT('templateName','未保存');fillT('templateBody','__1__收到__1__')");
        await Expect("document.querySelectorAll('#templateFields .tplFieldRow').length===1");
        await Run("$('templateCancel').click()");
        await Expect("$('templateDialog').open&&!$('templateStudio').hidden");
        await Run("$('templateConfirm').click();$('templateBack').click();$('query').value='';choose('phraseSystems')");
        await Expect("!$('results').inert&&currentRows.length");
        await Run("document.querySelector('#results button').click()");
        await Expect("!$('saveAsTemplate')&&tplErrors.length===0");
        await Run("$('systemEnabled').click()");
        await Expect("!pendingLibrary&&!$('results').inert&&!$('organizer').open&&currentRows[0].phrase.overrideEnabled===true");
        await Run("$('systemEnabled').click()");
        await Expect("!pendingLibrary&&!$('results').inert&&currentRows[0].phrase.overrideEnabled===false");
        var file=Wdm.Core.ProfileFormat.TemplatePath(folder);
        if(!File.ReadAllText(file).Contains("文集回复"))
            throw new Exception("模板未保存到独立配置目录");
        File.WriteAllText(app.RootsFile,app.TestUser+Environment.NewLine+app.TestUser);
        if(!await app.CanCloseAsync())throw new Exception("离开模板编辑后无法关闭");
        shell.Controls.Remove(app.View);
        app.Dispose();
        // 用旧版的名称占位符重开，确认分库引用、字段类型和磁盘原文都可保留。
        var legacy=File.ReadAllText(file).Replace("__1__","〔标题〕").Replace("__2__","〔正文〕")
            .Replace(",\"slot\":\"1\"","").Replace(",\"slot\":\"2\"","");
        if(legacy.Contains("\"slot\"")||!legacy.Contains("〔标题〕"))throw new Exception("旧模板样本格式错误");
        File.WriteAllText(file,legacy);
        using var reopened=new DictionaryWorkspace(home,folder){LaunchDomain="english",LaunchScope="phraseUsers"};
        active=reopened;
        shell.Controls.Add(active.View);
        await active.InitializeAsync("nord");
        await Expect("!loading&&revision>0&&scope==='phraseUsers'&&Templates.data.templates.length===1");
        await Run("choose(String(books.find(b=>b.name==='常用回复').id));$('add').click()");
        await Expect("$('templateSelect').selectedOptions[0].text==='文集回复'&&$('templateValue1').tagName==='TEXTAREA'");
        await Expect("""$('phraseText').value==='$CC("__1__", type("__2__"))'&&$('templateValue0').labels[0].innerText.includes('标题')""");
        if(File.ReadAllText(file)!=legacy)throw new Exception("仅浏览就改写了旧模板");
        await Run("$('cancel').click();$('templateOpen').click();$('templateEdit').click();$('templateName').value='更名';$('templateName').oninput()");
        var before=File.ReadAllText(file)+" ";
        File.WriteAllText(file,before);
        await Run("$('templateSave').click()");
        await Expect("$('templateNotice').textContent.includes('已更改')&&!$('templateStudio').hidden&&$('templateName').value==='更名'");
        if(File.ReadAllText(file)!=before)throw new Exception("覆盖了其他窗口的模板修改");
        await Run("$('templateCancel').click();$('templateConfirm').click();$('templateBack').click()");
        await Expect("!$('results').inert&&books[+scope]?.name==='常用回复'&&!!document.querySelector('#results .phrasePower')");
        var lib=Path.Combine(reopened.TestUser,"data","phrases","常用回复.phrases.dict.yaml");
        File.AppendAllText(lib,"# 另一窗口写入\n");
        var changed=File.ReadAllBytes(lib);
        await Run("const conflictPower=document.querySelector('#results .phrasePower'),unchanged=conflictPower.getAttribute('aria-checked');conflictPower.click()");
        await Expect("""
          !pendingLibrary&&!$('browse').inert&&!$('sidebar').inert&&$('warning').textContent.includes('已被其他程序改动')&&
          conflictPower.getAttribute('aria-checked')===unchanged&&!conflictPower.hasAttribute('aria-busy')
          """);
        if(!System.Linq.Enumerable.SequenceEqual(changed,File.ReadAllBytes(lib)))throw new Exception("单条开关覆盖了其他窗口的修改");
        shell.Controls.Remove(active.View);
    }
}
