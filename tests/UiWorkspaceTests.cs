using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Wdm.Desktop;

partial class MainWindow
{
    private async Task TestEditorActions()
    {
        var folder=Directory.CreateDirectory(Path.Combine(profile,"editor-actions")).FullName;
        using var shell=new Form{ShowInTaskbar=false,Opacity=0,ClientSize=new System.Drawing.Size(2180,1460)};
        using var app=new DictionaryWorkspace(home,folder){LaunchDomain="pinyin",LaunchScope="phraseUsers"};
        shell.Controls.Add(app.View);
        shell.Show();
        await app.InitializeAsync("green");
        Task<string> Run(string js)=>app.View.ExecuteScriptAsync(js);
        async Task Expect(string condition){
            for(int i=0;i<100;i++){
                await Task.Delay(50);
                if(app.Ready&&await Run("!!("+condition+")")=="true")return;
            }
            throw new Exception("编辑操作 "+condition+" "+await Run("[scope,editing,actionOpen,document.activeElement.id,$('detail').hidden,$('single').innerText,$('editor').innerText.slice(0,160),$('warning').textContent]"));
        }
        async Task Shot(string name){
            if(!UiTestRun.Capture)return;
            await Task.Delay(180);
            using var output=File.Create(Path.Combine(home,"actions-"+name+".png"));
            await app.View.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,output);
        }
        await Expect("revision&&!loading&&!$('results').inert&&currentRows[0]?.code==='wind'");
        File.WriteAllText(app.RootsFile,app.TestUser+Environment.NewLine+app.TestUser);
        File.WriteAllText(Path.Combine(app.TestUser,"data/phrases/常用回复.phrases.dict.yaml"),"---\ncolumns: [code,text,weight,position,enabled]\nwind: {kind: phrase_lib, escape: true}\n...\n");
        await Run("$('refresh').click()");
        await Expect("!loading&&!$('results').inert&&books.some(b=>b.origin==='phraseLib')&&currentRows[0]?.code==='wind'");
        await Run("""
          const framed=el=>getComputedStyle(el).borderStyle==='solid',
            fits=el=>el.clientWidth>0&&el.scrollWidth<=el.clientWidth+1,
            topActions=()=>{
              const rect=id=>$(id).getBoundingClientRect();
              return ['editor','apply','cancel'].every(id=>fits($(id)))&&rect('cancel').right<rect('apply').left&&
                rect('apply').bottom<=rect('fields').top&&rect('editor').right-rect('apply').right<24;
            };
          $('results').querySelector('input').click()
          """);
        await Expect("!$('weights')&&$('move').innerText==='移动'&&['remove','move'].every(id=>framed($(id)))");
        await Shot("batch");
        await Run("$('move').click()");
        await Expect("actionOpen==='move'&&topActions()&&!$('apply').disabled");
        await Shot("move");
        await Run("$('cancel').click()");
        await Expect("selection.size===1&&!editing");
        await Run("$('unselect').click();$('results').querySelector('button').click()");
        await Expect("['edit','supplement','move','delete'].every(op=>framed($('single-'+op))&&fits($('single-'+op)))");
        await Shot("single");
        foreach(var op in new[]{"edit","supplement","move","delete"}){
            await Run($"$('single-{op}').click()");
            await Expect($"actionOpen==='{op}'&&topActions()");
            if(op=="delete")await Expect("document.activeElement===$('cancel')&&$('apply').classList.contains('danger')");
            await Run("$('fields').scrollTop=9999");
            await Expect("topActions()");
            await Run("document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))");
            await Expect($"!editing&&!$('detail').hidden&&document.activeElement===$('single-{op}')");
        }
        shell.ClientSize=new System.Drawing.Size(1780,1220);
        await Run("applyUiTheme('nord-dark');document.documentElement.style.fontSize='20px';$('single-delete').click()");
        await Task.Delay(200);
        await Expect("topActions()&&$('fields').clientHeight>50");
        await Shot("delete");
    }

    private async Task TestEntryNotes()
    {
        var folder=Directory.CreateDirectory(Path.Combine(profile,"note-test")).FullName;
        var file=Path.Combine(folder,"notes.json");
        using var shell=new Form{ShowInTaskbar=false,Opacity=0,ClientSize=new System.Drawing.Size(2170,1390)};
        using var app=new DictionaryWorkspace(home,folder){LaunchDomain="pinyin",LaunchScope="phraseUsers"};
        shell.Controls.Add(app.View);
        shell.Show();
        await app.InitializeAsync("nord");
        Task<string> Run(string js)=>app.View.ExecuteScriptAsync(js);
        async Task Expect(string condition){
            for(int i=0;i<120;i++){
                await Task.Delay(50);
                if(app.Ready&&await Run("!!("+condition+")")=="true")return;
            }
            throw new Exception("备注 "+condition+" "+await Run("[scope,editing,saving,loading,currentRows[0]?.code,$('detail').hidden,$('failure').textContent,$('warning').textContent,$('editor').innerText.slice(0,300),$('count').textContent]"));
        }
        async Task Shot(string name){
            if(!UiTestRun.Capture)return;
            await Task.Delay(200);
            using var output=File.Create(Path.Combine(home,"note-"+name+".png"));
            await app.View.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,output);
        }
        await Expect("revision&&!loading&&!$('results').inert&&currentRows[0]?.code==='wind'");
        await Run("""
          const noteRow=i=>$('results').children[i],noteButton=i=>noteRow(i).querySelector('.columns'),
            noteKey=(key,ctrlKey=false)=>document.dispatchEvent(new KeyboardEvent('keydown',{key,ctrlKey,bubbles:true})),
            fillNote=text=>{$('noteText').value=text;$('noteText').dispatchEvent(new Event('input'))},
            noteLine=()=>noteRow(0).querySelector('.entryNote'),fitsNote=()=>noteLine().scrollWidth<=noteLine().clientWidth+1&&noteLine().scrollHeight<=noteLine().clientHeight+1,
            noteBody='开场问候，输入编码后选择这条短语。';
          noteButton(0).click();$('editNote').click();fillNote('取消测试')
          """);
        await Expect("dirtyEditor()&&document.activeElement===$('noteText')");
        await Run("noteKey('Escape')");
        await Expect("!editing&&!$('detail').hidden&&!noteLine()");
        if(File.Exists(file))throw new Exception("取消不应写入备注");
        await Run("$('editNote').click();fillNote(noteBody);noteKey('s',true)");
        await Expect("!editing&&!$('results').inert&&noteLine()?.textContent===noteBody&&!$('detail').hidden&&noteRow(0).offsetHeight>noteRow(1).offsetHeight&&!('note' in currentRows[1])&&fitsNote()");
        if(!File.Exists(file))throw new Exception("没有保存备注");
        await Shot("nord");
        await Run("applyUiTheme('nord-dark');$('editNote').click();fillNote(noteBody+'\\n'+ '长备注自动换行'.repeat(8))");
        await Shot("edit");
        await Run("$('apply').click()");
        await Expect("!editing&&!$('results').inert&&noteLine().textContent.includes('长备注')&&fitsNote()");
        await Run("applyUiTheme('green');document.documentElement.style.fontSize='20px';$('wrapText').click()");
        shell.ClientSize=new System.Drawing.Size(1760,1200);
        await Task.Delay(250);
        await Expect("fitsNote()&&noteRow(0).offsetHeight>noteRow(1).offsetHeight");
        await Shot("green");
        await Run("$('query').value='开场问候';search()");
        await Expect("!$('results').inert&&currentRows.length===1&&noteLine()");
        await Run("noteButton(0).click();$('editNote').click();fillNote('  ')");
        await Expect("$('apply').textContent==='删除备注'");
        await Run("$('apply').click()");
        await Expect("!editing&&!$('results').inert&&!currentRows.length");
        if(File.Exists(file))throw new Exception("清空最后一条备注后文件没有移除");
        File.WriteAllText(app.RootsFile,app.TestUser+Environment.NewLine+app.TestUser);
        await Run("$('query').value='星河';choose('all')");
        await Expect("!$('results').inert&&currentRows.length>=2&&currentRows.some(r=>rowBook(r).isSystem)");
        await Run("noteButton(currentRows.findIndex(r=>rowBook(r).isSystem)).click();$('editNote').click();fillNote('仅系统来源');$('apply').click()");
        await Expect("!editing&&!$('results').inert&&currentRows.filter(r=>r.note).length===1");
        await Run("const oldNoteRevision=revision;$('refresh').click()");
        await Expect("revision>oldNoteRevision&&!loading&&!$('results').inert&&currentRows.some(r=>rowBook(r).isSystem&&r.note==='仅系统来源')&&!currentRows.some(r=>!rowBook(r).isSystem&&r.note)");
    }

    private async Task TestCodeInspection()
    {
        var folder=Directory.CreateDirectory(Path.Combine(profile,"code-checks")).FullName;
        using var shell=new Form{ShowInTaskbar=false,Opacity=0,Size=new System.Drawing.Size(1100,780)};
        using var app=new DictionaryWorkspace(home,folder){LaunchDomain="english",LaunchScope="all"};
        var active=app;
        shell.Controls.Add(app.View);
        shell.Show();
        await app.InitializeAsync("nord");
        Task<string> Run(string js)=>active.View.ExecuteScriptAsync(js);
        async Task Expect(string condition){
            for(int i=0;i<120;i++){
                await Task.Delay(50);
                if(active.Ready&&await Run(condition)=="true")return;
            }
            throw new Exception("编码检查 "+condition+" "+await Run("[scope,editing,saving,loading,selection.size,$('failure').textContent,$('warning').textContent,$('editor').innerText.slice(0,350),$('count').textContent,currentRows.slice(0,2)]"));
        }
        async Task Shot(string name){
            if(!UiTestRun.Capture)return;
            await Task.Delay(180);
            using var file=File.Create(Path.Combine(home,name+".png"));
            await app.View.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
        }
        await Expect("!loading&&!$('results').inert&&currentRows.length>0");
        File.AppendAllText(Path.Combine(app.TestUser,"data/schemas/english/en.dict.yaml"),
            "LongExample\t"+new string('a',33)+"\n");
        await Run("$('refresh').click()");
        await Expect("!loading&&!$('results').inert&&currentRows.some(r=>r.word==='LongExample')&&$('codeNotice').hidden");
        await Run("$('query').value='LongExample';search()");
        await Expect("!$('results').inert&&currentRows.length===1&&$('codeNotice').hidden");
        await Run("$('results').querySelector('button').click()");
        await Expect("$('codeDetails').innerText.includes('最多 32 个字符')&&$('codeNotice').hidden");
        await Run("$('clear').click()");
        await Expect("!$('results').inert&&currentRows.length>1");
        int dpi=(int)GetDpiForWindow(shell.Handle);
        shell.ClientSize=new System.Drawing.Size(1340*dpi/96,900*dpi/96);
        var main=Path.Combine(app.TestUser,"data/phrases.dict.yaml");
        var dest=Path.Combine(Directory.CreateDirectory(Path.Combine(app.TestUser,"data/phrases")).FullName,"模糊音纠正.phrases.dict.yaml");
        string sample="---\ncolumns: [code,text,weight,position,enabled,category,overrides_system]\nwind: {kind: phrases, escape: true}\n...\n"+
            " srsm\t算什么\t1800\t1\t1\t\t0\nwwsm\t为什么\t1800\t0\t1\t\t0\n kjsm\t看什么\t1800\t0\t1\t\t0\n"+
            "z\u200Bw\t零宽示例\t1200\t0\t1\t\t0\n\u3000kg\t全角空格\t1200\t0\t1\t\t0\nａｂ\t全角字母\t1200\t0\t1\t\t0\n"+
            string.Concat(Enumerable.Range(1,100).Select(i=>$"key{i}\t短语{i}\t1000\t0\t1\t\t0\n"))+"tail \t末尾空格\t1000\t0\t1\t\t0\n";
        File.WriteAllText(main,sample);
        File.WriteAllText(dest,"---\ncolumns: [code,text,weight,position,enabled]\nwind: {kind: phrase_lib, escape: true}\n...\n");
        await Run(@"const typeCode=v=>{$('editCode').value=v;$('editCode').dispatchEvent(new Event('input',{bubbles:true}))},
            item=word=>$('results').children[currentRows.findIndex(r=>r.word===word)],
            viewWord=word=>item(word).querySelector('button').click(),
            findWord=word=>{$('query').value=word;search()},
            selectTarget=()=>{$('destination').value=books.find(b=>b.name==='模糊音纠正').id;$('destination').onchange()},
            copied=el=>{getSelection().selectAllChildren(el);const data=new DataTransfer();
              el.dispatchEvent(new ClipboardEvent('copy',{clipboardData:data,bubbles:true,cancelable:true}));
              getSelection().removeAllRanges();return data.getData('text/plain')};
            $('refresh').click()");
        await Expect("!loading&&!$('results').inert&&books.some(b=>b.name==='模糊音纠正')");
        await Run("choose(String(books.find(b=>b.origin==='userPhrase').id));$('books').scrollTop=$('books').scrollHeight");
        await Expect("!$('results').inert&&currentRows.length===100&&currentRows[0].word==='算什么'");
        await Expect("$('results').querySelector('.codeMark').title.includes('U+0020')&&copied($('results').querySelector('.codeText'))===' srsm'");
        await Expect("!$('codeFilter')&&!$('codeNotice').hidden&&$('codeReason').textContent.includes('6 条')&&currentRows[5].word==='末尾空格'&&copied($('results').querySelectorAll('.codeText')[2])==='z\\u200bw'");
        await Shot("code-pinned");
        await Run("$('repairCode').click()");
        await Expect("editing&&$('editCode').value==='srsm'&&dirtyEditor()&&$('phrasePosition').value==='1'");
        await Run("$('cancel').click();viewWord('全角字母');$('single-edit').click();$('cancel').click()");
        await Expect("!$('detail').hidden&&$('codeReason').textContent.includes('全角字母')&&document.activeElement===$('single-edit')");
        await Run("$('repairCode').click()");
        await Expect("editing&&$('editCode').value==='ａｂ'&&$('editCode').selectionEnd===1");
        await Run("$('cancel').click()");
        await Run("$('results').querySelector('button').click()");
        await Expect("$('codeDetails').innerText.includes('第 1 个字符')&&!!$('single-edit')");
        await Shot("code-invisible");
        if(!await app.TrySetUiThemeAsync("green"))throw new Exception("编码检查青绿配色");
        await Run("$('single-edit').click()");
        await Expect("!!$('editCodeCheck')?.querySelector('button')");
        await Run("$('editCodeCheck').querySelector('button').click()");
        await Expect("$('editCode').value==='srsm'&&!$('editCodeCheck')");
        await Run("typeCode('a\\u200bb')");
        await Expect("$('editCodeCheck')?.querySelector('[data-token=ZWSP]')?.title.includes('第 2 个字符')");
        shell.ClientSize=new System.Drawing.Size(795*dpi/96,550*dpi/96);
        await Run("settingsData.font.size=19;applyFonts()");
        await Shot("code-small");
        await Run("$('cancel').click();findWord('为什么')");
        await Expect("!$('results').inert&&$('codeNotice').hidden&&currentRows.length===1");
        await Run("findWord('末尾空格')");
        await Expect("!$('results').inert&&!$('codeNotice').hidden&&currentRows.length===1");
        await Shot("code-pinned-small");
        await Expect("$('results').clientHeight>=$('results').firstElementChild.offsetHeight&&$('ignoreCode').getBoundingClientRect().right<=innerWidth");
        await Run("$('ignoreCode').click()");
        await Expect("!$('results').inert&&$('codeNotice').hidden&&currentRows[0].code==='tail '");
        await Run("findWord('')");
        await Expect("!$('results').inert&&$('codeReason').textContent.includes('5 条')&&currentRows[5].word==='为什么'");
        await Run("const oldRevision=revision;$('refresh').click()");
        await Expect("revision>oldRevision&&!loading&&!$('results').inert&&$('codeReason').textContent.includes('5 条')");
        await Run("$('allRows').click();$('selectMatches').click()");
        await Expect("selection.size===107");
        await Run("$('move').click()");
        await Expect("editing&&!!$('destination')");
        await Run("selectTarget()");
        await Expect("buildChange().rows.filter(r=>r.correction).length===4&&buildChange().rows.some(r=>r.correction==='tail')");
        await Run("document.querySelector('.moveChecks input').click()");
        await Expect("buildChange().rows.some(r=>r.correction==='zw')");
        await Run("$('cancel').click();$('unselect').click();settingsData.font.size=14;applyFonts()");
        if(File.ReadAllText(main)!=sample)throw new Exception("取消修改了短语原件");
        shell.ClientSize=new System.Drawing.Size(1340*dpi/96,900*dpi/96);
        if(!await app.TrySetUiThemeAsync("nord"))throw new Exception("编码检查浅色配色");
        await Run("['算什么','为什么','看什么'].forEach(w=>item(w).querySelector('input').click());$('move').click();selectTarget()");
        await Expect("editing&&$('apply').textContent==='修正后移动'&&buildChange().rows.filter(r=>r.correction).length===2");
        await Shot("code-move");
        await Run("$('cancel').click()");
        if(!await app.TrySetUiThemeAsync("nord-dark"))throw new Exception("编码检查深色配色");
        await Run("$('unselect').click()");
        await Shot("code-pinned-dark");
        await Run("['算什么','为什么','看什么'].forEach(w=>item(w).querySelector('input').click())");
        await Run("$('move').click();selectTarget()");
        await Shot("code-dark");
        await Run("$('apply').click()");
        await Expect("!editing&&!saving&&!$('results').inert");
        if(!File.ReadAllText(dest).Contains("srsm\t算什么\t1800\t1\t1\nwwsm\t为什么\t1800\t0\t1\nkjsm\t看什么\t1800\t0\t1")||
            !File.ReadAllText(main).Contains("z\u200Bw\t零宽示例")||File.ReadAllText(main).Contains("算什么"))
            throw new Exception("修正移动内容与预览不符");
        await Run("choose(String(books.find(b=>b.origin==='userPhrase').id));findWord('零宽示例')");
        await Expect("!$('results').inert&&!$('codeNotice').hidden&&currentRows.length===1");
        await Run("$('repairCode').click()");
        await Expect("editing&&$('editCode').value==='zw'");
        await Run("$('apply').click()");
        await Expect("!editing&&!saving&&!$('results').inert&&$('codeNotice').hidden&&currentRows[0].code==='zw'");
        if(!File.ReadAllText(main).Contains("zw\t零宽示例\t1200\t0\t1"))throw new Exception("提示栏修复未保存");
        // 前面已有三行被移走。销毁工作区，用原个人目录重新打开，不能依靠行号或页面内存。
        File.WriteAllText(app.RootsFile,app.TestUser+Environment.NewLine+app.TestUser);
        if(!await app.CanCloseAsync())throw new Exception("忽略提示后无法正常关闭窗口");
        shell.Controls.Remove(app.View);
        app.Dispose();
        using var reopened=new DictionaryWorkspace(home,folder){LaunchDomain="english",LaunchScope="phraseUsers"};
        active=reopened;
        shell.Controls.Add(reopened.View);
        await reopened.InitializeAsync("nord");
        await Expect("revision>0&&!loading&&!$('results').inert&&scope==='phraseUsers'");
        await Run("$('query').value='末尾空格';search()");
        await Expect("!$('results').inert&&currentRows.length===1&&currentRows[0].code==='tail '&&$('codeNotice').hidden");
        File.WriteAllText(main,File.ReadAllText(main).Replace("tail \t末尾空格","tail\u200b\t末尾空格"));
        await Run("$('refresh').click()");
        await Expect("!loading&&!$('results').inert&&currentRows[0]?.code==='tail\\u200b'&&!$('codeNotice').hidden&&$('codeReason').textContent.includes('零宽空格')");
        // 移除首屏后只剩简要行。预览期间可取消，末尾不可修正的编码仍须阻止保存。
        File.WriteAllText(main,sample.Substring(0,sample.IndexOf(" srsm",StringComparison.Ordinal))+
            string.Concat(Enumerable.Range(0,1000).Select(i=>$" key{i}\t批量{i}\t1000\t0\t1\t\t0\n"))+
            "z\u200bw\t批量可选\t1000\t0\t1\t\t0\nbad#code\t批量禁止\t1000\t0\t1\t\t0\n");
        await Run("$('query').value='批量';$('refresh').click()");
        await Expect("!loading&&!$('results').inert&&currentRows[0]?.word==='批量0'");
        await Run("$('allRows').click();$('selectMatches').click()");
        await Expect("selection.size===1002");
        await Run(@"$('allRows').click();$('move').click();$('move').click();
            const locked=actionOpen==='preview'&&$('sidebar').inert&&$('apply').disabled;
            $('cancel').click()");
        await Expect("locked&&!editing&&!$('sidebar').inert&&selection.size===902");
        await Run("$('move').click()");
        await Expect("actionOpen==='move'&&!!$('destination')");
        await Run(@"const pickDest=()=>{$('destination').value=books.find(b=>b.name==='模糊音纠正').id;$('destination').onchange()};
            pickDest()");
        await Expect("$('apply').disabled&&document.querySelectorAll('.moveChecks .codeText').length===100&&$('fields').innerText.includes('802 条未展示')");
        await Run("$('cancel').click();selection.delete([...selection.keys()].at(-1));$('move').click()");
        await Expect("actionOpen==='move'&&!!$('destination')");
        await Run("pickDest()");
        await Expect("!$('apply').disabled&&buildChange().rows.filter(r=>r.repair).length===800");
        await Run("document.querySelector('.moveChecks input').click();$('apply').click()");
        await Expect("!editing&&!saving&&!$('results').inert");
        if(!File.ReadAllText(dest).Contains("key999\t批量999")||!File.ReadAllText(dest).Contains("zw\t批量可选")||
            !File.ReadAllText(main).Contains("bad#code\t批量禁止"))throw new Exception("未展示行的修正或保留与选择不符");
    }

    private async Task TestRecords()
    {
        var folder=Directory.CreateDirectory(Path.Combine(profile,"records")).FullName;
        using var shell=new Form{ShowInTaskbar=false,Opacity=0,Size=new System.Drawing.Size(1100,780)};
        using var app=new DictionaryWorkspace(home,folder){LaunchDomain="pinyin",LaunchScope="all"};
        shell.Controls.Add(app.View);
        shell.Show();
        await app.InitializeAsync("nord");
        Task<string> Run(string js)=>app.View.ExecuteScriptAsync(js);
        async Task Expect(string condition){
            for(int i=0;i<100;i++){
                await Task.Delay(60);
                if(app.Ready&&await Run(condition)=="true")return;
            }
            throw new Exception("其他 "+condition+" "+await Run("[scope,editing,saving,loading,$('failure').textContent,$('warning').textContent,$('editor').innerText,$('books').innerText,$('count').textContent,currentRows.slice(0,4)]"));
        }
        async Task Shot(string name){
            if(!UiTestRun.Capture)return;
            await Task.Delay(180);
            using var file=File.Create(Path.Combine(home,name+".png"));
            await app.View.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
        }
        await Expect("domain.id==='pinyin'&&!loading&&!$('results').inert&&currentRows.length>0");
        app.TestRecordPreview();
        int dpi=(int)GetDpiForWindow(shell.Handle);
        shell.ClientSize=new System.Drawing.Size(1240*dpi/96,950*dpi/96);
        var dir=Path.Combine(app.TestUser,"data","pinyin");
        File.WriteAllText(Path.Combine(dir,"freq.table.yaml"),"---\ncolumns: [code, text, count, last_used]\n...\nxinghe\t星河\t25\t1797857559\nyunhai\t云海\t6\t1797857569\n");
        File.WriteAllText(Path.Combine(dir,"shadow.dict.yaml"),"---\ncolumns: [code, text, action, position, cand_id]\n...\n*\t原点\tdelete\t\t\nxing he\t星河\tpin\t0\t\nyun hai\t云海\tdelete\t\t\n");
        await Run(@"const nav=id=>document.querySelector('#books [data-scope='+id+']'),
            pick=()=>document.querySelector('#results button').click(),
            fill=(id,v)=>{const el=$(id);el.value=v;el.dispatchEvent(new Event('input',{bubbles:true}))};
            $('refresh').click()");
        await Expect("!loading&&!$('results').inert&&otherBook('shadow')?.count===3");
        await Run(@"prefs.folders=[{id:'personal',label:'个人词库',color:'teal'}];
            for(const b of books.filter(assignable))prefs.categories[b.identity]='personal';
            prefs.folds.personal=false;applyOrganization();navigation();nav('shadow').click()");
        await Expect(@"!$('results').inert&&currentRows.length===3&&!nav('pending')&&document.querySelectorAll('#books [data-scope=temp]').length===1&&
            [...document.querySelectorAll('[data-section]')].map(e=>e.dataset.section).join()==='users,system,other,phrase'&&
            $('results').innerText.includes('屏蔽整词')&&$('results').innerText.includes('置顶')&&!$('recordTools').hidden");
        await Run("settings(true);showTab('theme')");
        await Expect("$('listPreview').querySelectorAll('[data-col=position]')[1]?.textContent==='1'&&$('listPreview').textContent.includes('屏蔽此编码')");
        await Run("settings(false)");
        await Run("pick()");
        await Expect("!!$('single-edit')&&$('single-delete').innerText==='撤销调整'");
        await Shot("records");
        await Run("$('single-edit').click();$('adjustMode').value='pin';$('adjustMode').dispatchEvent(new Event('change'));fill('adjustCode','yuan dian');fill('adjustPosition','3')");
        await Expect("dirtyEditor()&&!$('apply').disabled&&buildChange().position===3");
        await Shot("records-edit");
        await Run("$('apply').click()");
        await Expect("!editing&&!$('results').inert&&currentRows[0]?.adjustment?.position==='2'");
        await Run("$('add').click();fill('adjustWord','星光');fill('adjustCode','*');$('apply').click()");
        await Expect("!editing&&!$('results').inert&&currentRows.length===4&&currentRows[3].code==='*'");
        await Run("pick();$('single-delete').click();$('apply').click()");
        await Expect("!editing&&!$('results').inert&&currentRows.length===3&&currentRows[0].word==='星河'");
        await Run("$('editRecords').click()");
        await Expect("!!$('recordBody')&&$('recordBody').value.includes('星河')&&!dirtyEditor()");
        await Run("fill('recordBody',$('recordBody').value.replace('星光','月光'));$('apply').click()");
        await Expect("!editing&&!$('results').inert&&currentRows[2]?.word==='月光'");
        await Run("$('clearRecords').click()");
        await Expect("editing&&buildChange().action==='clearRecords'&&$('fields').innerText.includes('全部 3 条')");
        await Run("$('cancel').click();$('allRows').click();fill('query','xinghe')");
        await Expect("!$('results').inert&&currentRows.length===1&&!selection.size&&currentRows[0].word==='星河'");
        await Run("fill('query','');nav('freq').click()");
        await Expect("!$('results').inert&&currentRows.length===2&&$('add').hidden&&$('results').innerText.includes('25')");
        await app.TrySetUiThemeAsync("nord-dark");
        await Run("pick()");
        await Expect("!$('single-edit')&&$('single-delete').innerText==='删除词频'");
        await Shot("records-freq");
        await Run("$('allRows').click();$('remove').click()");
        await Expect("editing&&buildChange().rows.length===2&&!$('weights')&&$('move').hidden");
        await Run("$('apply').click()");
        await Expect("!editing&&!$('results').inert&&!currentRows.length&&$('clearRecords').disabled");
        await Run("$('history').click()");
        await Expect("!!$('backupId')&&!$('apply').disabled");
        await Run("$('apply').click()");
        await Expect("!editing&&!$('results').inert&&currentRows.length===2");
        await app.TrySetUiThemeAsync("green");
        shell.ClientSize=new System.Drawing.Size(795*dpi/96,550*dpi/96);
        await Run("settingsData.font.size=19;applyFonts();nav('shadow').click();nav('shadow').scrollIntoView({block:'nearest'})");
        await Expect("!$('results').inert&&currentRows.length===3&&$('clearRecords').getBoundingClientRect().right<=innerWidth");
        await Shot("records-small");
    }

    private async Task TestAdditions()
    {
        var folder=Directory.CreateDirectory(Path.Combine(profile,"additions")).FullName;
        using var shell=new Form{ShowInTaskbar=false,Opacity=0,Size=new System.Drawing.Size(930,710)};
        using var app=new DictionaryWorkspace(home,folder){LaunchDomain="english",LaunchScope="all"};
        shell.Controls.Add(app.View);
        shell.Show();
        await app.InitializeAsync("nord");
        Task<string> Run(string js)=>app.View.ExecuteScriptAsync(js);
        async Task CaptureAddition(string name){
            if(!UiTestRun.Capture)return;
            await Task.Delay(200);
            using var file=File.Create(Path.Combine(home,name+".png"));
            await app.View.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
        }
        async Task Expect(string condition){
            for(int i=0;i<120;i++){
                await Task.Delay(50);
                if(app.Ready&&await Run(condition)=="true")return;
            }
            throw new Exception("一词多码 "+condition+" "+await Run("[domain.id,scope,editing,saving,$('query').value,$('apply').disabled,$('failure').textContent,$('warning').textContent,$('editor').innerText,$('quick').innerText,currentRows.slice(0,5).map(r=>r.code)]"));
        }
        await Expect("domain.id==='english'&&!loading&&!$('results').inert&&currentRows.length>0");
        int dpi=(int)GetDpiForWindow(shell.Handle);
        shell.ClientSize=new System.Drawing.Size(1100*dpi/96,785*dpi/96);
        await Run(@"const fill=(id,value)=>{const el=$(id);el.value=value;el.dispatchEvent(new Event('input',{bubbles:true}))};
            const enter=id=>$(id).dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}));
            const saveCodes=()=>document.dispatchEvent(new KeyboardEvent('keydown',{key:'s',ctrlKey:true,bubbles:true,cancelable:true}));
            const chooseRow=()=>document.querySelector('#results button').click();
            fill('query','SpaceTome')");
        await Expect("!$('results').inert&&!currentRows.length&&!$('quick').hidden&&$('quickCode').value==='spacetome'");
        await Run("fill('quickCode','space\\u200btome')");
        await Expect("!!$('quickCodeCheck')?.querySelector('button')");
        await Run("$('quickCodeCheck').querySelector('button').click()");
        await Expect("!$('quickCodeCheck')&&$('quickCode').value==='spacetome'");
        await Run(@"const bounds=id=>{const r=$(id).getBoundingClientRect();return [r.x,r.y,r.width,r.height]};
            const quickLayout=()=>JSON.stringify(['quickCode','quickWeight','quickBook','quickSave'].map(bounds));
            const beforeCodes=quickLayout(),targetId=$('quickBook').value;
            fill('quickWeight','2000');$('quickMore').click()");
        await Expect("editing&&$('editor').hidden&&!$('lookup').hidden&&!document.querySelector('.work').offsetWidth&&$('quickCode').value==='spacetome'&&$('quickWeight').value==='2000'&&document.activeElement===$('quickExtra1')&&$('quickBook').value===targetId&&quickLayout()===beforeCodes");
        await Run("fill('quickExtra1','s\\u200bpa')");
        await Expect("!!$('quickExtra1Check')?.querySelector('button')");
        await Run("$('quickExtra1Check').querySelector('button').click()");
        await Expect("$('quickSave').textContent==='保存 2 条'&&quickLayout()===beforeCodes&&bounds('quickExtra1')[0]===bounds('quickCode')[0]&&bounds('quickExtra1')[2]===bounds('quickCode')[2]");
        await Run("enter('quickExtra1');fill('quickExtra2','space');$('quickMore').click();fill('quickExtra3','SPA')");
        await Expect("!$('quickSave').disabled&&$('quickSave').textContent==='保存 3 条'&&$('quickExtra3Note').textContent==='本次重复'&&dirtyEditor()&&quickLayout()===beforeCodes");
        if(await app.CanCloseAsync())throw new Exception("遗漏编码草稿");
        await Run("$('editStay').click();$('quickExtra3').parentElement.lastChild.click();$('quickRegen').click()");
        await Expect("!$('quickExtra3')&&$('quickCode').value==='spacetome'&&$('quickExtra2').value==='space'&&$('quickSave').textContent==='保存 3 条'");
        await CaptureAddition("multiple-codes");
        await Run("saveCodes()");
        await Expect("!editing&&!$('results').inert&&currentRows.map(r=>r.code).join()==='spacetome,spa,space'&&currentRows.every(r=>r.weight==='2000')&&!$('notice').hidden&&$('notice').textContent.includes('新增 3 条')");
        if(!app.TestStorage.History().Single().title.Contains("3 条"))throw new Exception("一词多码未生成单条保存记录");
        await Run("fill('query','wert')");
        await Expect("$('notice').hidden&&!$('notice').textContent&&!$('results').inert&&!$('lookup').hidden&&$('quickCode').value==='wert'&&!$('quickExtra1')");
        // 按实际坐标点击，避免 element.click() 绕过父元素的 inert 限制。
        async Task ClickButton(string id){
            var point=json.Deserialize<double[]>(await Run("(()=>{const [x,y,w,h]=bounds('"+id+"');return [x+w/2,y+h/2]})()"));
            foreach(var type in new[]{"mousePressed","mouseReleased"})
                await app.View.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                    json.Serialize(new {type,x=point[0],y=point[1],button="left",buttons=type=="mousePressed"?1:0,clickCount=1}));
        }
        async Task ClickClear(){
            await ClickButton("clear");
            await Expect("!editing&&!addition&&!$('query').value&&$('clear').hidden&&$('lookup').hidden&&!$('quickExtra1')&&!$('results').inert&&currentRows.length>0&&document.activeElement===$('query')");
        }
        await Run("$('quickMore').click()");
        await Expect("document.activeElement===$('quickExtra1')&&!$('clear').closest('[inert]')");
        await ClickClear();
        await Run("fill('query','wert')");
        await Expect("!$('lookup').hidden&&$('quickCode').value==='wert'");
        await Run("enter('quickCode');fill('quickExtra1','wt');document.dispatchEvent(new KeyboardEvent('keydown',{key:'f',ctrlKey:true,bubbles:true,cancelable:true}));enter('query')");
        await Expect("document.activeElement===$('query')&&$('query').selectionEnd===4&&$('quickExtra1').value==='wt'&&dirtyEditor()");
        await ClickClear();
        await Run("fill('query','FirstWord')");
        await Expect("!$('lookup').hidden&&$('quickCode').value==='firstword'");
        await Run("enter('quickCode');fill('quickExtra1','first');fill('query','wert')");
        await Expect("!editing&&!addition&&!$('quickExtra1')&&!$('lookup').hidden&&$('quickCode').value==='wert'&&$('quickSave').textContent==='添加并保存'");
        if(app.TestStorage.History().Length!=1)throw new Exception("清空或更换搜索词不应产生保存记录");
        await Run("enter('quickCode');fill('quickExtra1','x'.repeat(33))");
        await Expect("$('quickSave').disabled&&$('quickSummary').textContent.includes('32')");
        await Run("$('quickExtra1').parentElement.lastChild.click()");
        await Expect("!editing&&!addition&&!$('quickSave').disabled&&$('quickSave').textContent==='添加并保存'&&document.activeElement===$('quickCode')&&!$('query').closest('header').inert");
        await Run("$('quickMore').click();fill('quickExtra1','temp');document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))");
        await Expect("!editing&&!$('quickExtra1')&&$('query').value==='wert'&&$('quickCode').value==='wert'");
        await Run("fill('query','SpaceTome')");
        await Expect("!$('results').inert&&currentRows.length===3");
        await Run("chooseRow();$('single-supplement').click()");
        await Expect("actionOpen==='supplement'&&!!$('clear').closest('[inert]')&&$('editWord').readOnly&&$('editWeight').value==='2000'&&document.querySelector('.existingCodes').textContent.includes('spacetome、spa、space')");
        await Run("fill('editCode','spa')");
        await Expect("$('apply').disabled&&$('editCodeNote').textContent==='已收录'");
        await Run("enter('editCode');fill('extraCode1','x'.repeat(33))");
        await Expect("$('apply').disabled&&document.querySelector('#fields .codeSummary').textContent.includes('32')");
        await Run("fill('extraCode1','spt');fill('editWeight','1500')");
        await Expect("!$('apply').disabled&&$('apply').textContent==='保存 1 条'");
        await CaptureAddition("supplement");
        await Run("$('apply').click()");
        await Expect("!editing&&!$('results').inert&&currentRows.length===4&&currentRows[1].weight==='2000'&&currentRows[3].weight==='1500'");
        await Run("$('history').click()");
        await Expect("!!$('backupId')&&!$('apply').disabled");
        await Run("$('apply').click()");
        await Expect("!editing&&!$('results').inert&&currentRows.length===3");
        if(!await app.TrySetUiThemeAsync("nord-dark"))throw new Exception("词条补码配色");
        await Run("chooseRow();$('single-supplement').click();fill('editCode','spt');$('addCode').click();fill('extraCode1','sptm')");
        await Expect("$('apply').textContent==='保存 2 条'&&dirtyEditor()");
        await Run("document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))");
        await Expect("!editing&&currentRows.length===3&&!addition");
        // 首行直接补一个编码。WebView2 确认组字时最后一次 input 仍可标为 isComposing。
        await Run("fill('query','Python')");
        await Expect("!$('results').inert&&!currentRows.length&&!$('quick').hidden&&$('quickCode').value==='python'");
        await Run("fill('quickCode','py');fill('quickWeight','100');$('quickSave').click()");
        await Expect("!$('results').inert&&currentRows.length===1&&currentRows[0].code==='py'");
        await Run("chooseRow();$('single-supplement').click()");
        await Expect("actionOpen==='supplement'&&document.activeElement===$('editCode')&&$('apply').disabled&&document.querySelector('.existingCodes').textContent==='已有编码 · py'");
        await Run("fill('editCode','pyt')");
        await Expect("!$('apply').disabled&&$('apply').textContent==='保存 1 条'&&!$('extraCode1')");
        await Run("fill('editCode','py')");
        await Expect("$('apply').disabled&&$('editCodeNote').textContent==='已收录'");
        await Run("fill('editCode','')");
        await Expect("$('apply').disabled&&!$('editCodeNote').textContent");
        await app.View.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.imeSetComposition",
            json.Serialize(new {text="pyt",selectionStart=3,selectionEnd=3}));
        await app.View.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.insertText",json.Serialize(new {text="pyt"}));
        await Expect("$('editCode').value==='pyt'&&!$('extraCode1')&&!$('apply').disabled&&$('apply').textContent==='保存 1 条'");
        await CaptureAddition("supplement-single");
        await ClickButton("apply");
        await Expect("!editing&&!$('results').inert&&currentRows.map(r=>r.code).join()==='py,pyt'&&currentRows.every(r=>r.word==='Python'&&r.weight==='100')");
        if(!await app.TrySetUiThemeAsync("green"))throw new Exception("短语补码配色");
        shell.ClientSize=new System.Drawing.Size(790*dpi/96,540*dpi/96);
        await Run("settingsData.font.size=19;applyFonts()");
        await Run("fill('query','wert')");
        await Expect("!$('lookup').hidden&&$('quickCode').value==='wert'&&!$('results').inert");
        await Run("const narrowCodes=quickLayout();enter('quickCode');fill('quickExtra1','wt')");
        await Expect("$('quickSave').textContent==='保存 2 条'&&quickLayout()===narrowCodes");
        await CaptureAddition("quick-codes-small");
        if(await Run("$('lookup').scrollWidth<=$('lookup').clientWidth&&$('quickSave').getBoundingClientRect().right<=innerWidth&&$('quickBook').offsetWidth>110&&$('query').offsetWidth>60")!="true")
            throw new Exception("窄窗加词布局 "+await Run("[innerWidth,$('lookup').scrollWidth,$('lookup').clientWidth,bounds('quickSave'),bounds('quickBook'),bounds('query')]"));
        await Run("for(let i=0;i<8;i++)$('quickMore').click()");
        await Expect("document.activeElement===$('quickExtra9')&&$('quickExtras').scrollTop>0&&$('quickSave').getBoundingClientRect().top>0");
        await Run("$('quickCancel').click();fill('query','')");
        await Expect("!editing&&!$('results').inert&&!$('quickExtra1')");
        await Run("$('add').click()");
        await Expect("editing&&$('apply').disabled");
        await Run("fill('editWord','Example');fill('editCode','ex');fill('editWord','   ');saveCodes()");
        await Expect("editing&&!saving&&$('apply').disabled&&!$('failure').textContent");
        await Run("$('cancel').click();choose('phraseUsers');$('add').click()");
        await Expect("editing&&$('apply').disabled");
        await Run("fill('phraseText','多码短语\\n            \\n正文');fill('editCode','testa');enter('editCode');fill('extraCode1','testb');fill('phrasePosition','4');fill('phraseEnabled','0');fill('editWeight','10001')");
        await Expect("$('apply').disabled&&addition.summary.textContent.startsWith('短语权重')&&!$('editCodeNote').textContent&&!$('extraCode1Note').textContent");
        await Run("fill('editWeight','1000')");
        await Expect("$('apply').textContent==='保存 2 条'");
        await Run("saveCodes()");
        await Expect("!editing&&!$('results').inert&&$('query').value==='多码短语'&&currentRows.length===2&&currentRows.every(r=>!r.phrase.enabled&&r.phrase.position===4)");
        await Run("chooseRow();$('single-supplement').click();fill('editCode','testc')");
        await Expect("$('phraseText').readOnly&&$('phraseEnabled').value==='0'&&$('phrasePosition').value==='4'&&$('apply').textContent==='保存 1 条'");
        await CaptureAddition("supplement-phrase");
        await Expect("$('fields').scrollWidth<=$('fields').clientWidth&&$('apply').getBoundingClientRect().bottom<=innerHeight");
        shell.Size=new System.Drawing.Size(930,710);
        await Expect("innerWidth<=930&&$('fields').clientHeight>50&&$('fields').scrollWidth<=$('fields').clientWidth&&$('apply').getBoundingClientRect().bottom<=innerHeight");
        await Run("$('apply').click()");
        await Expect("!editing&&!$('results').inert&&currentRows.length===3&&currentRows[2].phrase.position===4&&!currentRows[2].phrase.enabled");
        await Run("const beforeNotify=revision;$('add').click();fill('phraseText','保留我的草稿')");
        app.NotifyPhrasesChanged();
        app.NotifyPhrasesChanged();
        await Expect("pendingPhraseRefresh&&editing&&revision===beforeNotify&&$('phraseText').value==='保留我的草稿'");
        await Run("$('cancel').click()");
        await Expect("!pendingPhraseRefresh&&!editing&&!loading&&!$('results').inert&&revision===beforeNotify+1");
        await Run("const beforeLoad=revision;$('refresh').click()");
        app.NotifyPhrasesChanged();
        await Expect("revision===beforeLoad+2&&!pendingPhraseRefresh&&!loading&&!$('results').inert");
        await Run("const beforeSave=revision;$('add').click();fill('phraseText','保存期间刷新');fill('editCode','refreshcode');$('apply').click()");
        app.NotifyPhrasesChanged();
        await Expect("revision===beforeSave+2&&!pendingPhraseRefresh&&!editing&&!saving&&!loading&&!$('results').inert&&currentRows[0]?.word==='保存期间刷新'");
        shell.Close();
    }

    private async Task TestWorkspace()
    {
        string folder=Path.Combine(profile,"workspace");
        Directory.CreateDirectory(folder);
        using var shell=new Form{ShowInTaskbar=false,Opacity=0,Size=Size};
        using var app=new DictionaryWorkspace(home,folder);
        shell.Controls.Add(app.View);
        shell.Show();
        await app.InitializeAsync();
        Task<string> Run(string js)=>app.View.ExecuteScriptAsync(js);
        async Task Expect(string condition)
        {
            for(int i=0;i<120;i++){
                await Task.Delay(50);
                if(app.Ready && await Run(condition)=="true")return;
            }
            throw new Exception(condition+" "+await Run("[domain.id,revision,loading,changingDomain,changingPaths,document.body.inert,document.body.dataset.page,$('title').textContent,$('detail').hidden,currentRows.length,$('warning').textContent,$('analysis').scrollTop,window.scrollMemory?.top]"));
        }
        await Expect("!loading && currentRows.length===100");
        var paletteFolder=Directory.CreateDirectory(Path.Combine(folder,"colors")).FullName;
        var colors=json.Deserialize<Dictionary<string,Dictionary<string,string>>>(
            File.ReadAllText(Path.Combine(home,"desktop",UiPalette.FileName)));
        var baseTheme=colors[WdmInfo.Themes[0]];
        foreach(var role in new[]{"paper","accent"}){
            var previous=baseTheme[role];
            baseTheme[role]+="80";
            File.WriteAllText(Path.Combine(paletteFolder,UiPalette.FileName),json.Serialize(colors));
            try{
                UiPalette.Read(paletteFolder);
                throw new Exception("透明窗口颜色未被拒绝 "+role);
            }catch(InvalidDataException ex) when(ex.Message.Contains(role)&&ex.Message.Contains("不透明色")){}
            baseTheme[role]=previous;
        }
        if(app.View.CoreWebView2.Settings.IsPinchZoomEnabled||app.View.CoreWebView2.Settings.IsSwipeNavigationEnabled)
            throw new Exception("缩放与滑动导航仍开启");
        await Run("$('page').value='2';$('page').onkeydown({key:'Enter',isComposing:true,target:$('page')})");
        await Expect("page===0 && !$('results').inert");
        app.TestSaving=true;
        try{
            await Run("$('refresh').click()");
            await Expect("!loading && !$('results').inert && $('warning').textContent.includes('稍后刷新')");
        }finally{app.TestSaving=false;}
        await Run("send('history',{revision:revision-1}).catch(e=>window.historyError=e.message)");
        await Expect("window.historyError?.includes('词库正在变化')");
        string options=app.TestBookOptions;
        var originalOptions=File.Exists(options)?File.ReadAllBytes(options):null;
        File.WriteAllText(options,"{\"locked\":[]}");
        try{
            await Run("window.oldOrder=resultColumns.join();window.oldFolds=JSON.stringify(folds);$('books').querySelector('.fold').click();moveColumn('word',1)");
            await Expect("$('orgStatus').textContent.includes('其他窗口') && resultColumns.join()===window.oldOrder && JSON.stringify(folds)===window.oldFolds && $('results').querySelector('.columns').firstChild.dataset.col==='word' && !!$('groups').querySelector('button.active')");
        }finally{
            if(originalOptions==null)File.Delete(options);
            else File.WriteAllBytes(options,originalOptions);
        }
        await Run("fontList.TestVariable=[{tag:'wght',name:'Weight',min:1,max:950,default:400}];window.fontSample={...defaultFonts(),ui:'TestVariable',weight:950};setupFonts(window.fontSample);$('uiFamily').value='';$('uiFamily').onchange()");
        await Expect("window.fontSample.weight===900 && $('previewWeightValue').validity.valid");
        string nav=Path.Combine(folder,"navigation.json"),appearance=Path.Combine(folder,"appearance.json");
        foreach(var invalid in new[]{"{broken","{\"bad\":null,\"part\":{\"positions\":null}}"}){
            File.WriteAllText(appearance,invalid=="{broken"?"{broken":"{\"startup\":null}");
            File.WriteAllText(nav,invalid);
            if(!await app.CanCloseAsync())throw new Exception("偏好损坏后无法保存位置");
            if(!Directory.GetFiles(folder,"navigation.json.*.original").Any(p=>File.ReadAllText(p)==invalid)
                ||!File.ReadAllText(nav).Contains("\"active\":true"))throw new Exception("损坏位置未备份、重建");
        }
        File.Delete(appearance);
        using(var probe=new MainWindow(Path.Combine(profile,"closing")){ShowInTaskbar=false,Opacity=0}){
            probe.Show();
            var rect=probe.Bounds;
            rect.Offset(4,6);
            var memory=Marshal.AllocHGlobal(16);
            try{
                Marshal.Copy(new[]{rect.Left,rect.Top,rect.Right,rect.Bottom},0,memory,4);
                int dpi=(int)GetDpiForWindow(probe.Handle);
                var msg=Message.Create(probe.Handle,WM_DPICHANGED,(IntPtr)(dpi|(dpi<<16)),memory);
                probe.WndProc(ref msg);
                if(probe.Bounds!=rect)throw new Exception("未采用 DPI 变更的建议矩形");
            }finally{Marshal.FreeHGlobal(memory);}
            probe.ApproveClose();
            probe.workspace.TestSaving=true;
            await Task.Delay(100);
            if(probe.IsDisposed||probe.allowClose)throw new Exception("保存期间的关闭许可未撤销");
            probe.workspace.TestSaving=false;
            probe.Close();
        }
        await Run("changeDomain('wubi86')");
        await Expect("!changingDomain && domain.id==='wubi86' && !$('results').inert");
        await Run("const phraseId=books.find(b=>b.isPhrase).id;$('subject').add(new Option('短语',phraseId));$('subject').value=String(phraseId);startCompare(phraseId)");
        await Expect("!!report");
        await Expect("$('subject').selectedIndex>=0 && !books[report.source].isPhrase");
        await Run("$('report').style.minHeight='200vh';$('analysis').scrollTop=130;window.scrollMemory=workspaceSnapshot().memory;settings(true)");
        await Expect("window.scrollMemory.top===130 && workspaceSnapshot().memory.top===130");
        await Run("settings(false);$('analysis').scrollTop=0;resumeAnalysis=window.scrollMemory;finishComparison()");
        await Expect("Math.abs($('analysis').scrollTop-130)<1");
        await Run("settings(true);commitOrganization(p=>p.folds.pending=false,'整理完成')");
        await Expect("!pendingOrg && !$('preferences').hidden && previousPage==='analysis' && !!report");
        await Run("settings(false)");
        await Expect("!$('analysis').hidden && !!report");
        await Run("changeDomain('pinyin')");
        await Expect("domain.id==='pinyin' && currentRows.length===100");
        await Run("document.querySelector('#results button').click()");
        await Expect("!!$('single-edit') && !$('detail').hidden");
        await Run("changeDomain('wubi86')");
        await Expect("domain.id==='wubi86' && !$('analysis').hidden && !!report");
        await Run("document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}))");
        await Expect("!$('browse').hidden && $('detail').hidden && !$('single-edit') && $('title').textContent.includes('五笔') && currentRows.length>0 && !$('results').inert");
        foreach(var action in new[]{"changeDomain('pinyin')","$('scanDomains').click()"}){
            app.TestVersion="0.137.0-beta.1";
            await Run(action);
            await Expect("$('compatibility').open && !document.body.inert && !document.body.hasAttribute('aria-busy') && !changingDomain && !changingPaths");
            app.TestVersion=Wdm.Core.WindVersion.Minimum;
            await Run("$('versionRetry').click()");
            await Expect("!$('compatibility').open && !loading && !document.body.inert && currentRows.length>0");
        }
        await Run("send('settings',{revision,listChanges:{density:'compact'},limits:{mode:'forever',limit:1,cache:19}}).then(()=>window.limitSaved=true)");
        await Expect("window.limitSaved===true");
        if(!File.ReadAllText(app.TestBookOptions).Contains("compact"))throw new Exception("未同时保存行距与存储上限");
        using(var otherShell=new Form{ShowInTaskbar=false,Opacity=0,Size=Size})
        using(var other=new DictionaryWorkspace(home,folder)){
            otherShell.Controls.Add(other.View);
            otherShell.Show();
            await other.InitializeAsync();
            for(int i=0;i<100&&!other.Ready;i++)await Task.Delay(50);
            if(!other.Ready||other.View.CoreWebView2.BrowserProcessId!=app.View.CoreWebView2.BrowserProcessId)
                throw new Exception("同一配置的第二个窗口未复用浏览器。");
            other.View.Dispose();
            if(other.TestSessionOpen||!app.TestSessionOpen)throw new Exception("宿主直接释放控件时错误释放了共享参数");
        }
        await Run("settings(true);showTab('storage');$('cacheConfirm').click();window.cacheLocked=clearingCache && document.body.inert && closeSnapshot()===true;settings(false)");
        await Expect("window.cacheLocked && !clearingCache && !document.body.inert && !$('preferences').hidden && $('storageStatus').dataset.state==='ok'");
        await Run("showTab('general');$('startMode').value='fixed';$('startMode').onchange({target:$('startMode')});$('startDomain').value='english';$('startDomain').onchange({target:$('startDomain')})");
        await Expect("!$('startScope').disabled && settingsDraft.value.startup.domain==='english'");
        await Run("$('saveOptions').click()");
        await Expect("!savingOptions && !dirtySettings() && settingsData.startup.domain==='english'");
        const string toggleEnglish="$('domainChoices').querySelector('input[value=english]').click()";
        await Run(toggleEnglish);
        await Expect("!changingDomain && settingsDraft.value.startup.domain===domain.id && $('startScope').value==='all'");
        await Expect("!dirtySettings() && $('discard').disabled && $('saveOptions').disabled");
        await Run("$('keepSort').click();"+toggleEnglish);
        await Expect("!changingDomain && $('startDomain').value==='english' && !$('startScope').disabled && !$('keepSort').checked && dirtySettings()");
        await Run("$('keepSort').click();"+toggleEnglish);
        await Expect("!changingDomain && !dirtySettings() && $('startDomain').value===domain.id");
        await Run("$('defaultWeight').value='2112';$('defaultWeight').oninput();$('discard').click()");
        await Expect("!dirtySettings() && $('defaultWeight').value===String(settingsData.defaultWeight) && $('startDomain').value===domain.id");
        await Run("$('back').click()");
        await Expect("$('preferences').hidden && !pendingExit && $('exitGuard').hidden");
        await Run("settings(true);"+toggleEnglish);
        await Expect("!changingDomain && !dirtySettings() && $('startDomain').value==='english' && !$('startScope').disabled");
        await Run("$('defaultWeight').value='2334';$('defaultWeight').oninput();"+toggleEnglish);
        await Expect("!changingDomain && $('startDomain').value===domain.id && settingsDraft.value.defaultWeight===2334 && dirtySettings()");
        await Run("$('back').click()");
        await Expect("!!pendingExit && !$('exitGuard').hidden");
        await Run("$('exitDiscard').click()");
        await Expect("$('preferences').hidden && !pendingExit && $('exitGuard').hidden");
        await Run("settings(true)");
        await Expect("!dirtySettings() && $('startDomain').value===domain.id && $('defaultWeight').value===String(settingsData.defaultWeight)");
        await Run("$('keepSort').click();$('saveOptions').click()");
        await Expect("!savingOptions && !dirtySettings() && settingsData.startup.domain===domain.id && !settingsData.startup.sort");
        await Run("$('back').click();choose('all');saveWorkspace()");
        await Expect("!$('browse').hidden && !$('results').inert && currentRows.length>0");
        foreach(bool changeRoot in new[]{false,true}){
            var edit=changeRoot?"$('user').value+='-unsaved';$('user').oninput()":
                "$('defaultWeight').value='2666';$('defaultWeight').oninput();settingsDraft.patch({uiTheme:'green'})";
            var oldRoot=await Run("rootKey");
            var savedAppearance=File.ReadAllText(appearance);
            await Run("settings(true);showTab('general');"+edit);
            await Expect("dirtySettings() || pathsEdited()");
            app.TestVersion="0.137.0-beta.1";
            await Run(toggleEnglish);
            await Expect("$('compatibility').open && !$('versionDraft').hidden && !changingDomain && !changingPaths");
            var allowed=await app.CanCloseAsync();
            var guarded=await Run("!!pendingExit || !$('exitGuard').hidden");
            await Run("$('versionRetry').click()");
            await Expect("$('compatibility').open && !$('compatibility').inert && (dirtySettings() || pathsEdited()) && !$('versionDraft').hidden");
            app.TestVersion=Wdm.Core.WindVersion.Minimum;
            if(changeRoot)await Run("$('versionUser').value="+json.Serialize(app.TestNewRoot()));
            await Run("$('versionRetry').click()");
            await Expect("!$('compatibility').open && !loading");
            if(!allowed||guarded!="false")
                throw new Exception($"版本阻断期间关窗许可 {allowed}，后台退出确认 {guarded}，恢复状态 "+
                    await Run("[!!settingsDraft,!!pendingExit,$('browse').hidden,$('count').textContent]"));
            await Expect("!settingsDraft && !pendingExit && $('exitGuard').hidden && !$('sidebar').inert && !$('prefScroll').inert && !$('browse').hidden && !$('results').inert && currentRows.length>0 && !pathsEdited() && document.documentElement.dataset.uiTheme===settingsData.uiTheme");
            if(File.ReadAllText(appearance)!=savedAppearance)throw new Exception("版本恢复时提交了未保存的设置");
            if((await Run("rootKey")!=oldRoot)!=changeRoot)throw new Exception("重新检测后使用了错误的用户目录");
            await Run("settings(true)");
            await Expect("!dirtySettings() && settingsDraft.value.startup.root===rootKey && settingsDraft.value.startup.domain===domain.id && settingsDraft.value.limits.cache===19 && $('defaultWeight').value===String(settingsData.defaultWeight)");
            await Run("$('back').click()");
            await Expect("!settingsDraft && !pendingExit");
        }
        await Run("settings(false);choose('phraseUsers')");
        await Expect("!$('results').inert && phraseMode()");
        var phrases=Path.Combine(app.TestUser,"data/phrases.dict.yaml");
        using(var output=new StreamWriter(phrases,false,new UTF8Encoding(false))){
            output.Write("---\ncolumns: [code, text, weight, position, enabled, category, overrides_system]\nwind: {kind: phrases, escape: true}\n...\n");
            for(int i=0;i<100000;i++)output.WriteLine($"example{i}\t长短语示例{i}\t1000\t0\t1\t\t{(i==99999?1:0)}");
        }
        await Run("$('refresh').click()");
        await Expect("!loading && currentRows[0]?.word==='长短语示例0'");
        await Run("$('results').querySelector('input').click();$('selectMatches').click()");
        await Expect("selection.size===100000 && !$('selectMatches').disabled && [...selection.values()].at(-1).phrase.overrides");
        await Run("$('allRows').click();$('remove').click()");
        await Expect("actionOpen==='delete' && $('fields').textContent.includes('长短语示例100 · example100') && $('fields').textContent.includes('覆盖记录')");
        await Run("$('cancel').click();$('unselect').click();anchor=99999;clickSelection({shiftKey:true},currentRows[0])");
        await Expect("selection.size===100000 && !pendingRange && !$('count').textContent.includes('失败')");
        await Run("selection.delete(keyOf(currentRows[0]));selection.set('extra',currentRows[1]);updateSelection();$('allRows').click()");
        await Expect("selection.size===100000 && $('allRows').indeterminate && $('warning').textContent.includes('最多选择')");
        await Run("$('unselect').click()");
        await Run("$('add').click();$('phraseText').value='尚未保存的长短语'.repeat(20)");
        if(await app.TrySetUiThemeAsync("green"))throw new Exception("编辑未保存时应推迟宿主换色");
        if(await app.CanCloseAsync())throw new Exception("关闭时遗漏短语草稿");
        await Expect("$('editExit').open && document.activeElement===$('editStay')");
        await Run("$('editStay').click()");
        await Expect("!$('editExit').open && editing && $('phraseText').value==='尚未保存的长短语'.repeat(20)");
        app.TestSaving=true;
        try{
            await Run("$('editCode').value='testdraft';$('editCode').dispatchEvent(new Event('input',{bubbles:true}));$('apply').click()");
            await Expect("!saving && editing && $('failure').textContent.includes('稍后重试')");
        }finally{app.TestSaving=false;}
        var beforeRetry=File.GetLastWriteTimeUtc(phrases);
        app.TestVersion="0.137.0-beta.1";
        await Run("$('apply').click()");
        await Expect("!saving && editing && !$('compatibility').open && $('failure').textContent.includes('0.137.0-beta.1') && $('phraseText').value==='尚未保存的长短语'.repeat(20)");
        if(File.GetLastWriteTimeUtc(phrases)!=beforeRetry)throw new Exception("清风版本不符时修改了短语");
        app.TestVersion=Wdm.Core.WindVersion.Minimum;
        bool closed=false;
        app.CloseRequested+=()=>closed=true;
        if(await app.CanCloseAsync())throw new Exception("保存失败后未保护草稿");
        await Run("$('editDiscard').click()");
        for(int i=0;!closed&&i<60;i++)await Task.Delay(50);
        if(!closed)throw new Exception("放弃编辑后未收到关闭请求");
        int failed=0;
        app.RendererFailed+=_=>failed++;
        if(await app.TestCloseAsync(()=>Task.FromResult("{"))||!app.Ready)
            throw new Exception("异常的关闭快照需要保留窗口，不能误报渲染失败");
        if(await app.TestCloseAsync(()=>Task.FromException<string>(new InvalidOperationException("模拟控制器失效")))||app.Ready)
            throw new Exception("脚本执行失效后仍在等待渲染器处理关闭请求");
        app.TestRendererFailure();
        await Task.Delay(100);
        if(failed!=1||app.Ready||!await app.CanCloseAsync())throw new Exception("渲染失败后宿主应只收到一次通知且可关闭");
        bool heldDuringDispose=false;
        app.View.Disposed+=(_,_)=>heldDuringDispose=app.TestSessionOpen;
        app.Dispose();
        if(!heldDuringDispose||app.TestSessionOpen)throw new Exception("应在控件完成释放后再解除最后一个窗口的缓存参数");
        using var reopened=new DictionaryWorkspace(home,folder);
        shell.Controls.Add(reopened.View);
        await reopened.InitializeAsync();
        for(int i=0;i<100&&!reopened.Ready;i++)await Task.Delay(50);
        if(!reopened.Ready||reopened.TestCacheLimit()!=19)throw new Exception("立即重开时没有使用已保存的缓存上限");
        await TestFailedBrowserStartup(shell);
    }

    private async Task TestFailedBrowserStartup(Form shell)
    {
        // 用独立的 WebView2 持续占用测试目录，验证冲突不会被无限重试或留下缓存参数。
        var folder=Path.Combine(profile,"incompatible-browser");
        var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(folder,"WebView2"),
            new CoreWebView2EnvironmentOptions{
                AdditionalBrowserArguments="--disk-cache-size=3145728 --disable-background-networking --disable-component-update --host-resolver-rules=\"MAP * ~NOTFOUND\""
            });
        using var holder=new WebView2();
        shell.Controls.Add(holder);
        await holder.EnsureCoreWebView2Async(env);
        using var failed=new DictionaryWorkspace(home,folder);
        shell.Controls.Add(failed.View);
        try{
            await failed.InitializeAsync();
            throw new Exception("未检测到同目录 WebView2 参数冲突");
        }catch(InvalidOperationException ex) when(ex.Message.Contains("运行参数不一致")){}
        if(failed.Ready||failed.TestSessionOpen||failed.TestNewCacheLimit(37)!=37)
            throw new Exception("初始化失败后仍占用了缓存参数，影响后续窗口");
        foreach(bool viewOnly in new[]{false,true}){
            using var interrupted=new DictionaryWorkspace(home,folder);
            shell.Controls.Add(interrupted.View);
            var startup=interrupted.InitializeAsync();
            for(int i=0;i<200&&!startup.IsCompleted&&!interrupted.TestHasCacheMap();i++)await Task.Delay(10);
            if(startup.IsCompleted||!interrupted.TestHasCacheMap())throw new Exception("未进入初始化期间的共享参数检查");
            if(viewOnly)interrupted.View.Dispose();
            else interrupted.Dispose();
            var released=!interrupted.TestHasCacheMap();
            await startup;
            if(!released||interrupted.Ready||interrupted.TestHasCacheMap())
                throw new Exception("初始化尚未完成时关闭窗口，临时缓存参数没有立即释放");
        }
    }
}

namespace Wdm.Desktop
{
    public sealed partial class DictionaryWorkspace
    {
        internal void TestRecordPreview(){
            RecordPreview(new string('a',3*1024*1024));
            try{RecordPreview(new string('<',3*1024*1024));}
            catch(InvalidDataException ex) when(ex.Message.Contains("无法预览")){return;}
            throw new Exception("转义后超出消息长度的记录正文未拦截");
        }
        internal bool TestSaving{set=>saving=value;}
        internal string TestBookOptions=>storage.SettingsFile;
        internal string TestNewRoot()=>MakeFixture();
        internal bool TestHasCacheMap(){
            try{
                using var map=System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting(CacheMapName);
                return true;
            }catch(FileNotFoundException){return false;}
        }
        internal bool TestSessionOpen=>browserSession?.SafeMemoryMappedFileHandle.IsClosed==false;
        internal int TestNewCacheLimit(int requested){
            var session=SharedCacheLimit(requested);
            using(session.map)return session.cache;
        }
        internal int TestCacheLimit(){
            using var view=browserSession!.CreateViewAccessor(0,sizeof(int));
            return view.ReadInt32(0);
        }
        internal Task<bool> TestCloseAsync(Func<Task<string>> capture)=>CheckCloseAsync(capture);
        internal void TestRendererFailure()=>ReportRendererFailure();
    }
}
