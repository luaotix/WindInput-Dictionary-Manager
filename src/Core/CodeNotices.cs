using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Wdm.Core;

// 每次更新返回新快照，正在进行的列表查询继续使用原快照。
public sealed class CodeNotices
{
    public static CodeNotices Empty {get;}=new("",new());
    internal const string FileName="ignored-codes.json";
    private readonly string root;
    private readonly HashSet<string> ignored;
    internal CodeNotices(string root,HashSet<string> ignored)
    {
        this.root=root;
        this.ignored=ignored;
    }
    internal bool Show(Entry row)=>ignored.Count==0||!ignored.Contains(Storage.NoticeId(root,row));
}

public sealed partial class Storage
{
    private string NoticeFile=>Path.Combine(Path.GetDirectoryName(SettingsFile)!,CodeNotices.FileName);

    // 原码逐字参与匹配，保留大小写、空白和零宽字符。短语共用同一文件，不随查看方案改变。
    internal static string NoticeId(string root,Entry row)=>Hash(Encoding.UTF8.GetBytes(
        string.Join("\0",root,row.Source.PathName.ToUpperInvariant(),row.word,row.code)));

    private HashSet<string> ReadIgnoredCodes()
    {
        ProfileFormat.NoLinks(NoticeFile);
        var text=PreferenceFile.Read(NoticeFile);
        if(text==null)return new();
        try{
            var data=JsonSerializer.Deserialize<Dictionary<string,string[]>>(text);
            if(data?.Count==1&&data.TryGetValue("ignoredCodes",out var ids)&&ids!=null&&
                ids.All(id=>id?.Length==64&&id.All(Uri.IsHexDigit)))
                return new HashSet<string>(ids,StringComparer.OrdinalIgnoreCase);
        }catch(JsonException){}
        throw new InvalidDataException("编码忽略记录格式异常，已保留原文件。");
    }

    public CodeNotices ReadCodeNotices()=>new(key,ReadIgnoredCodes());

    public CodeNotices IgnoreCode(Entry row)
    {
        if(!row.HasCodeIssue())throw new InvalidOperationException("这条编码无需忽略。");
        // 多个窗口可共用个人目录，持锁读取最新记录再合并，写入成功后才取消提示。
        HashSet<string> ids=null!;
        PreferenceFile.Locked(NoticeFile,()=>{
            ids=ReadIgnoredCodes();
            if(ids.Add(NoticeId(key,row)))
                PreferenceFile.Write(NoticeFile,JsonSerializer.Serialize(new {ignoredCodes=ids}));
        });
        return new CodeNotices(key,ids);
    }
}
