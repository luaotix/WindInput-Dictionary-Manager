using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Wdm.Core;

static partial class Tests
{
    // 请求写入 MemoryStream，回复单独分片读取，可模拟半截帧和挂起的服务。
    private sealed class ReplyStream : MemoryStream
    {
        readonly MemoryStream? response;
        readonly TaskCompletionSource<int> pending=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal ReplyStream(byte[]? frame){if(frame!=null)response=new MemoryStream(frame);}
        public override Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken token)
            =>response==null?pending.Task:Task.FromResult(response.Read(buffer,offset,Math.Min(count,4093)));
        protected override void Dispose(bool disposing)
        {
            if(disposing){pending.TrySetResult(0);response?.Dispose();}
            base.Dispose(disposing);
        }
        internal string Request(){
            var bytes=ToArray();
            Check(bytes.Length>4&&IPAddress.NetworkToHostOrder(BitConverter.ToInt32(bytes,0))==bytes.Length-4,"清风请求帧长度");
            return Encoding.UTF8.GetString(bytes,4,bytes.Length-4);
        }
    }

    static void WindEditTests(string root)
    {
        const int pid=321;
        string image=Path.Combine(root,"wind_input.exe");
        byte[] Header(int n)=>BitConverter.GetBytes(IPAddress.HostToNetworkOrder(n));
        byte[] Frame(byte[] data)=>Header(data.Length).Concat(data).ToArray();
        byte[] Text(string text)=>Frame(Encoding.UTF8.GetBytes(text));
        var json=new JavaScriptSerializer{MaxJsonLength=16*1024*1024};
        byte[] Result(object value)=>Text(json.Serialize(new {id=1,result=value}));
        WindEdit One(byte[]? response,int owner=pid,string? exe=null)=>new(root,pid,()=>
            (new ReplyStream(response),owner,exe??image),response==null?60:15000);
        var ok=Result(new {codes=new[]{" yue "},padding=new string('p',2*1024*1024)});
        Check(One(ok,exe:image.ToUpperInvariant()).Encode("月")=="yue","超过默认序列化长度的合法回复");
        ExpectFailure<IOException>(()=>One(ok,0).Encode("月"),"进程已改变");
        ExpectFailure<IOException>(()=>One(ok,pid+1).Encode("月"),"进程已改变");
        ExpectFailure<IOException>(()=>One(ok,exe:image+".other").Encode("月"),"安装路径不一致");
        ExpectFailure<TimeoutException>(()=>One(null).Encode("月"),"响应超时");
        foreach(int length in new[]{-1,0,16*1024*1024+1})
            ExpectFailure<IOException>(()=>One(Header(length)).Encode("月"),"回执长度异常");
        foreach(var broken in new[]{new byte[2],Header(4).Concat(new byte[2]).ToArray()})
            ExpectFailure<EndOfStreamException>(()=>One(broken).Encode("月"),"");
        foreach(var broken in new[]{Text("{"),Text("null"),Text("{\"id\":2,\"result\":true}"),Text("{\"id\":1}"),
            Frame(new byte[]{0xff,0x80})})
            ExpectFailure<IOException>(()=>One(broken).Encode("月"),"回执无效");
        ExpectFailure<IOException>(()=>One(Text("{\"id\":1,\"error\":\"服务拒绝\"}")).Encode("月"),"服务拒绝");

        const string mainFile="data/pinyin/user.dict.yaml",subFile="data/pinyin/dicts/测试.dict.yaml";
        const string mainText="月\tyue\t1\n",subText="星\txing\t2\n";
        Save(root,mainFile,mainText);
        Save(root,subFile,subText);
        var catalog=Catalog.Load(root,root);
        var store=new Storage(root,root);
        var main=catalog.Books.Single(b=>b.origin=="main");
        var sub=catalog.Books.Single(b=>b.origin=="sub");
        var move=new Change{action="move",target=main.id,rows=new[]{new RowId{book=sub.id,line=1}}};
        var info=Result(new {version=WindVersion.Minimum});
        var idle=Result(Array.Empty<object>());
        var first=Result(new {path=main.PathName});
        var second=Result(new {path=sub.PathName});
        var end=Result(new {changed=true,issues=Array.Empty<object>()});
        var requests=new List<ReplyStream>();
        string SaveWith(params byte[][] frames){
            requests.Clear();
            var queue=new Queue<byte[]>(frames);
            var wind=new WindEdit(root,pid,()=>{
                var response=new ReplyStream(queue.Dequeue());
                requests.Add(response);
                return (response,pid,image);
            });
            try{return store.Save(catalog,move,wind);}
            finally{Check(queue.Count==0&&requests.Count==frames.Length,"外部编辑调用数错误");}
        }
        void Blocked(string reason,params byte[][] frames){
            ExpectFailure<InvalidOperationException>(()=>SaveWith(frames),reason);
            Check(File.ReadAllText(main.PathName)==mainText&&File.ReadAllText(sub.PathName)==subText&&
                store.History().Length==0,"会话失败后不得写入或降级离线保存");
        }
        Blocked("重新启动",Result(new {version="0.137.0-beta.1"}));
        Blocked("正在进行的外部编辑",info,Result(new[]{"occupied"}));
        Blocked("路径与 WDM 不一致",info,idle,Result(new {path=sub.PathName}),end);
        Check(requests.Last().Request().Contains("data.endEdit"),"路径不匹配仍需结束已开启的会话");
        Blocked("第二个库拒绝",info,idle,first,Text("{\"id\":1,\"error\":\"第二个库拒绝\"}"),end);
        Check(requests[2].Request().Contains("data.beginEdit")&&requests[3].Request().Contains("user_dict")&&
            requests[4].Request().Contains("data.endEdit")&&requests[4].Request().Contains("words"),"部分锁定后的释放");
        var status=SaveWith(info,idle,first,second,Result(new {changed=true,issues=new[]{"reload"}}),end);
        Check(status.Contains("文件已保存")&&status.Contains("未确认")&&!status.Contains("已自动刷新")&&
            File.ReadAllText(main.PathName).Contains("星")&&File.ReadAllText(sub.PathName)==""&&
            requests[4].Request().Contains("user_dict")&&requests[5].Request().Contains("words"),"结束会话失败时逆序释放并报告磁盘结果");
        Console.WriteLine("IPC identity, frames, timeout, partial locks, version and refresh errors passed.");
    }
}
