using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Wdm.Core;

public sealed class Addition
{
    public string[] existing {get;internal set;}=Array.Empty<string>();
    public CodeInspection?[] existingChecks {get;internal set;}=Array.Empty<CodeInspection?>();
    public List<string> notes {get;}=new();
    public int count=>Lines.Count;
    public int skipped {get;internal set;}
    public string error {get;internal set;}="";
    internal readonly List<string> Lines=new();
}

public sealed partial class Catalog
{
    // 只缓存本次快照最后一个词的命中，不受列表分页限制。逐行输入编码时无需反复扫描大词库。
    private sealed record CodeMatches(string Word,Entry[] Entries);
    private volatile CodeMatches? recentCodes;

    public Addition CheckAddition(Change change,bool preview=true)
    {
        if(change.action!="add"||change.target<0||change.target>=Books.Count||!Books[change.target].editable)
            throw new InvalidOperationException("请选择可编辑的目标库。");
        var target=Books[change.target];
        Entry? source=null;
        if(change.supplementLine!=0){
            source=target.Entries.FirstOrDefault(e=>e.line==change.supplementLine);
            if(source==null||source.word!=change.word||source.phrase?.overrides==true)
                throw new InvalidOperationException("原记录已变化或不支持补充编码，请重新选择。");
        }
        var word=source?.word??(target.isPhrase?change.word:change.word.Trim());
        var result=new Addition();
        var others=new HashSet<string>();
        IEnumerable<Entry> local;
        if(preview){
            var hits=recentCodes;
            if(hits==null||hits.Word!=word){
                var entries=new List<Entry>();
                if(word.Length>0)foreach(var book in Books)
                    foreach(var row in book.Entries)if(row.word==word)entries.Add(row);
                recentCodes=hits=new CodeMatches(word,entries.ToArray());
            }
            local=hits.Entries.Where(e=>e.book==target.id);
            foreach(var row in hits.Entries)if(row.book!=target.id)others.Add(Document.CodeKey(row.code));
        }else{
            // 保存重新核对目标库，文件本身的外部变化仍由 Storage 在写入前检查。
            local=target.Entries.Where(e=>e.word==word);
        }
        result.existing=local.Select(e=>e.code).Distinct().ToArray();
        if(preview)result.existingChecks=result.existing.Select(code=>CodeInspection.Scan(target,code)).ToArray();
        var weight=change.weight.Trim();
        string? phraseFields=null;
        try{
            if(target.isPhrase)phraseFields=PhraseInfo.FormatFields(change,target,source);
            else Document.ValidateFields(word,weight);
        }catch(InvalidDataException ex){
            result.error=ex.Message;
            return result;
        }
        var existing=new HashSet<string>(result.existing.Select(Document.CodeKey));
        var seen=new HashSet<string>();
        foreach(var code in new[]{change.code}.Concat(change.extraCodes??Array.Empty<string>())){
            if(string.IsNullOrWhiteSpace(code)){
                if(result.notes.Count==0)result.error="请填写首个编码。";
                result.notes.Add("");
                continue;
            }
            try{CodeInspection.Validate(target,code);}
            catch(InvalidDataException ex){
                if(result.error=="")result.error=$"第 {result.notes.Count+1} 个编码：{ex.Message}";
                result.notes.Add("请检查");
                continue;
            }
            var key=Document.CodeKey(code);
            if(!seen.Add(key)||existing.Contains(key)){
                result.notes.Add(existing.Contains(key)?"已收录":"本次重复");
                result.skipped++;
                continue;
            }
            result.Lines.Add(phraseFields!=null?code+"\t"+phraseFields:Document.FormatLine(target,word,code,weight));
            result.notes.Add(others.Contains(key)?"其他库已收录":"可新增");
        }
        return result;
    }
}
