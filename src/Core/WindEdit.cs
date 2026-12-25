using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

namespace Wdm.Core;

// 用清风设置页相同的外部编辑会话，让输入法自行处理新学词和重载。
public sealed class WindEdit
{
    private readonly string exe,pipe;
    private int pid;
    private readonly bool isolated;
    private bool reloadPhrases;
    private string[] reloadSchemas=Array.Empty<string>();
    private readonly Stack<Dictionary<string,string>> held=new();
    private const int FrameLimit=16*1024*1024;
    private readonly int responseTimeout=15000;
    private readonly Func<(Stream stream,int owner,string image)> connect;
    private static readonly UTF8Encoding Utf8=new(false,true);
    private readonly JavaScriptSerializer json=new(){MaxJsonLength=FrameLimit};
    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle,out int id);

    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern SafeProcessHandle OpenProcess(uint access,bool inherit,int processId);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process,int flags,StringBuilder name,ref int size);

    public WindEdit(string install,int testProcess=0)
    {
        exe=Path.GetFullPath(Path.Combine(install,"wind_input.exe"));
        pid=testProcess;
        isolated=testProcess!=0;
        pipe=isolated ? "wind_input_ctrl_dev" : "wind_input_ctrl";
        connect=ConnectPipe;
    }
    internal WindEdit(string install,int testProcess,Func<(Stream stream,int owner,string image)> open,int timeout=15000)
        :this(install,testProcess)
    {
        if(testProcess<=0||timeout<=0)throw new ArgumentOutOfRangeException();
        connect=open;
        responseTimeout=timeout;
    }
    public string Encode(string word,string scheme="pinyin")
    {
        if(!isolated)
        {
            var processes=Process.GetProcessesByName("wind_input");
            foreach(var p in processes)p.Dispose();
            if(processes.Length==0)return "";
        }
        var result=Call("dict.encodeWords",new { schemaId=DictionaryDomain.CheckId(scheme),texts=new[]{word} });
        if (result is Dictionary<string,object> r && r.TryGetValue("codes",out var codes)
            && codes is System.Collections.IList list && list.Count==1 && list[0] is string code)
            return code.Trim();
        return "";
    }
    private (Stream stream,int owner,string image) ConnectPipe()
    {
        var stream=new NamedPipeClientStream(".",pipe,PipeDirection.InOut,PipeOptions.Asynchronous);
        try{
            stream.Connect(1200);
            if(!GetNamedPipeServerProcessId(stream.SafePipeHandle,out int owner))return (stream,0,"");
            // 清风可能以更高的完整性级别运行。仅申请查询程序路径的最小权限。
            using var process=OpenProcess(0x1000,false,owner);
            int size=32768;
            var image=new StringBuilder(size);
            return (stream,owner,!process.IsInvalid&&QueryFullProcessImageName(process,0,image,ref size)?image.ToString():"");
        }catch{stream.Dispose();throw;}
    }
    private object Call(string method,object args)
    {
        var connection=connect();
        using var stream=connection.stream;
        if (connection.owner<=0||pid!=0&&connection.owner!=pid)
            throw new IOException("清风进程已改变，请刷新后重试。");
        if (!string.Equals(connection.image,exe,StringComparison.OrdinalIgnoreCase))
            throw new IOException("运行中的清风和 WDM 安装路径不一致。");
        pid=connection.owner;
        var data=Encoding.UTF8.GetBytes(json.Serialize(new {version=1,id=1,method,@params=args}));
        async Task<byte[]> Read(int n)
        {
            if (n<1 || n>FrameLimit) throw new IOException("清风回执长度异常。");
            var bytes=new byte[n];
            int offset=0;
            while (offset<n)
            {
                int read=await stream.ReadAsync(bytes,offset,n-offset).ConfigureAwait(false);
                if (read==0) throw new EndOfStreamException();
                offset+=read;
            }
            return bytes;
        }
        async Task<object> Exchange()
        {
            var header=BitConverter.GetBytes(IPAddress.HostToNetworkOrder(data.Length));
            await stream.WriteAsync(header,0,4).ConfigureAwait(false);
            await stream.WriteAsync(data,0,data.Length).ConfigureAwait(false);
            int n=IPAddress.NetworkToHostOrder(BitConverter.ToInt32(await Read(4).ConfigureAwait(false),0));
            var body=await Read(n).ConfigureAwait(false);
            Dictionary<string,object>? reply;
            try{reply=json.Deserialize<Dictionary<string,object>>(Utf8.GetString(body));}
            catch(Exception error) when(error is ArgumentException or InvalidOperationException or FormatException){
                throw new IOException("清风回执无效。",error);
            }
            if (reply==null||!reply.TryGetValue("id",out var id)||!Equals(id,1))
                throw new IOException("清风回执无效。");
            if (reply.TryGetValue("error",out var issue) && issue!=null) throw new IOException(issue.ToString());
            if (!reply.TryGetValue("result",out var result))throw new IOException("清风回执无效。");
            return result;
        }
        var work=Exchange();
        if (Task.WaitAny(new Task[]{work},responseTimeout)<0)
        {
            _=work.ContinueWith(t=>{_=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
            throw new TimeoutException("清风响应超时，请检查官方词库窗口的编辑状态。");
        }
        return work.GetAwaiter().GetResult();
    }
    internal bool Begin(List<Alteration> changes)
    {
        if (!isolated)
        {
            var processes=Process.GetProcessesByName("wind_input");
            foreach (var p in processes) p.Dispose();
            if (processes.Length==0) return false;
        }
        // 磁盘已升级但旧进程尚未退出时，保存仍应以正在提供服务的版本为准。
        var info=Call("system.info",new {}) as Dictionary<string,object>;
        var version=info!=null&&info.TryGetValue("version",out var number)?number as string??"":"";
        if(!WindVersion.Supports(version))throw new InvalidOperationException(WindVersion.Notice(version)+"请重新启动已升级的清风输入法。");
        if (Call("data.editSessions",new {}) is not System.Collections.IList sessions || sessions.Count!=0)
            throw new InvalidOperationException("请先在清风中结束正在进行的外部编辑。");
        // 普通分库的结构或开关变化需要刷新整套方案，全拼和双拼分别刷新。
        if((changes.Count==1&&changes[0].Book.origin=="overrideFile")||
           changes.Any(a=>a.Book.origin=="bookRegistry"||a.Book.origin=="sub"&&a.Structure)){
            var id=changes[0].Book.domain;
            reloadSchemas=id=="pinyin"?new[]{"pinyin","shuangpin"}:new[]{id};
            return true;
        }
        // 分库建删和登记表不是词条编辑会话。事务完成后请清风重新读取整个短语目录。
        reloadPhrases=changes.Any(a=>a.Structure);
        if(reloadPhrases)return true;
        foreach (var a in changes)
        {
            bool main=a.Book.origin=="main";
            var parameters=a.Book.isPhrase?new Dictionary<string,string>{{"kind","phrases"}}:
                new Dictionary<string,string>{{"schemaId",a.Book.domain},{"kind",a.Book.canManageTemp?"temp":main?"words":"user_dict"}};
            if(a.Book.origin=="phraseLib"){
                parameters["kind"]="phrase_lib";
                parameters["name"]=a.Book.phraseSource!.id;
            }
            if(a.Book.canManageRecords)parameters["kind"]=a.Book.group;
            else if (!main&&!a.Book.isPhrase&&!a.Book.canManageTemp) parameters["name"]=a.Book.name;
            var response=Call("data.beginEdit",parameters);
            held.Push(parameters);
            if (response is not Dictionary<string,object> r || !r.TryGetValue("path",out var file) ||
                !string.Equals(file as string,a.Book.PathName,StringComparison.OrdinalIgnoreCase))
                throw new IOException("清风返回的用户词库路径与 WDM 不一致，已停止保存。");
        }
        return true;
    }
    internal string End(bool saved)
    {
        var errors=new List<string>();
        foreach(var schema in reloadSchemas){
            if(!saved)break;
            try{
                if(Call("schema.invalidate",new {id=schema}) is not Dictionary<string,object> reply ||
                    !reply.TryGetValue("ok",out var ok)||!Equals(ok,true))errors.Add("清风未确认方案刷新，请在输入法中刷新。");
            }catch(Exception ex){errors.Add("清风未能刷新方案，请在输入法中刷新。"+ex.Message);}
        }
        reloadSchemas=Array.Empty<string>();
        if(reloadPhrases){
            reloadPhrases=false;
            if(saved){
                try{
                    if(Call("dict.reload",new {}) is not Dictionary<string,object> reply ||
                        !reply.TryGetValue("reloaded",out var items)||items is not System.Collections.IList)
                        errors.Add("清风未确认短语重载，请在输入法中刷新。");
                }catch(Exception ex){errors.Add("清风未能刷新短语。"+ex.Message);}
            }
        }
        while (held.Count!=0)
        {
            try
            {
                var result=Call("data.endEdit",held.Pop()) as Dictionary<string,object>;
                if (result==null || !result.TryGetValue("issues",out var issues) || issues is not System.Collections.IList list || list.Count!=0 ||
                    saved && (!result.TryGetValue("changed",out var changed) || !Equals(changed,true)))
                    errors.Add("清风未确认全部修改，请在官方词库窗口检查并刷新。");
            }
            catch(Exception ex) { errors.Add("结束清风编辑会话失败，请检查官方词库窗口。"+ex.Message); }
        }
        return string.Join(" ",errors.Distinct());
    }
}
