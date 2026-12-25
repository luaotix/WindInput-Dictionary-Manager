using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Wdm.Core;

static partial class Tests
{
    static void LinkTests(string root)
    {
        var user=Path.Combine(root,"合成用户");
        var data=Path.Combine(user,"data");
        var target=Path.Combine(root,"另一目录");
        var install=Path.Combine(root,"程序");
        var profile=Path.Combine(root,"设置");
        const string words="data/pinyin/user.dict.yaml";
        const string original="星海\txing hai\t5\n";
        Save(user,words,original);
        Save(install,"data/pinyin/freq.table.yaml","---\ncolumns: [code,text,count,last_used]\n...\nstar\t星\t1\t123456\n");
        Save(user,"data/pinyin/temp.dict.yaml","---\ncolumns: [text,code,weight,count,created_at]\n...\n星\tstar\t1\t1\t123456\n");
        Save(user,"data/schemas/样本.dict.yaml",original);
        Save(install,"data/schemas/样本.dict.yaml",original);
        var snapshot=Catalog.Load(install,user);
        var store=new Storage(user,profile);
        var main=snapshot.Books.Single(b=>b.origin=="main");
        var temp=snapshot.Books.Single(b=>b.group=="temp");
        // 只在本轮合成目录内创建一个连接，用同一份内容模拟扫描后目录被替换。
        var boundary=Path.GetFullPath(root)+Path.DirectorySeparatorChar;
        Check(new[]{data,target}.All(p=>Path.GetFullPath(p).StartsWith(boundary,StringComparison.OrdinalIgnoreCase)),"夹具路径越界");
        Directory.Move(data,target);
        var start=new ProcessStartInfo("pwsh.exe","-NoProfile -NonInteractive -Command \"New-Item -ItemType Junction -Path $env:WDM_LINK -Target $env:WDM_TARGET -ErrorAction Stop | Out-Null\""){
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardError=true,StandardErrorEncoding=System.Text.Encoding.UTF8
        };
        start.EnvironmentVariables["WDM_LINK"]=data;
        start.EnvironmentVariables["WDM_TARGET"]=target;
        using(var process=Process.Start(start)){
            string error=process!.StandardError.ReadToEnd();
            process.WaitForExit();
            Check(process.ExitCode==0&&(File.GetAttributes(data)&FileAttributes.ReparsePoint)!=0,"未建立隔离目录连接。"+process.ExitCode+" "+error);
        }
        try{
            var outside=Catalog.Load(install,install);
            ExpectFailure<IOException>(()=>outside.ExportRecords("freq",Path.Combine(data,"pinyin/test.yaml")),"目录链接");
            Check(!File.Exists(Path.Combine(target,"pinyin/test.yaml")),"导出不能通过父目录连接写入");
            var add=new Change{action="add",target=main.id,word="新词",code="xin ci",weight="3"};
            ExpectFailure<IOException>(()=>store.Save(snapshot,add),"目录含重定向");
            ExpectFailure<IOException>(()=>store.Save(snapshot,new Change{action="createBook",name="测试"}),"分库目录异常");
            ExpectFailure<IOException>(()=>Catalog.CheckTempFile(temp),"目录已重定向");
            ExpectFailure<IOException>(()=>Catalog.CheckPhraseFolder(Path.Combine(data,"phrases")),"短语目录含重定向");
            Check(!Catalog.Load(install,user).Books.Single(b=>b.origin=="main").editable,"父目录重定向时应只读");
            Check(DictionaryDomain.ResolveTable(user,"data/schemas/样本.dict.yaml")==null,"不能经链接解析码表");
            var linked=Catalog.Load(install,data);
            var pair=new SystemPair(Path.Combine(data,"schemas","样本.dict.yaml"),Path.Combine(install,"data","schemas","样本.dict.yaml"));
            ExpectFailure<IOException>(()=>linked.CheckOverridePath(pair),"重定向");
            var backups=new Storage(user,data);
            ExpectFailure<IOException>(()=>backups.PlanCleanup("all",0),"备份目录包含重定向");
            ExpectFailure<IOException>(()=>backups.History(),"备份目录包含重定向");
            var location=new ProfileLocation(Directory.CreateDirectory(Path.Combine(root,"WDM")).FullName,user);
            ExpectFailure<IOException>(()=>location.Schedule(Path.Combine(data,"新位置")),"目录链接");
            ExpectFailure<IOException>(()=>location.InspectExisting(data),"目录链接");
            location.Schedule(profile);
            location.ApplyPending();
            Check(location.Warning.Contains("链接")&&location.Active==user&&!Directory.Exists(profile),"不得迁移含链接的目录");
            Check(File.ReadAllText(Path.Combine(user,words))==original&&!Directory.Exists(Path.Combine(target,"Backups")),
                "链接目标不应被写入");
        }finally{
            if((File.GetAttributes(data)&FileAttributes.ReparsePoint)!=0)Directory.Delete(data,false);
        }
        Console.WriteLine("Directory junction guards for entries, libraries, phrases, overrides, backups and migration passed.");
    }
}
