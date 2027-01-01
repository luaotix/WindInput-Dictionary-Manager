using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Wdm.Core;

// 只索引已填写的备注。保留原码，正文用摘要识别，避免把命令、路径等再复制一份。
internal sealed record NoteKey(string book,string code,string word);
internal sealed record NoteItem(NoteKey key,string text);
internal sealed record NoteFile(int version,NoteItem[] notes);
internal sealed record NoteDelta(NoteKey? from,NoteKey? to,string text);

public sealed class EntryNotes
{
    internal const string FileName="notes.json";
    public static EntryNotes Empty {get;}=new(new(),new());
    private readonly Dictionary<NoteKey,string> items;
    private readonly Dictionary<Book,string> books;
    private readonly HashSet<string> codes;
    internal EntryNotes(Dictionary<NoteKey,string> items,Dictionary<Book,string> books)
    {
        this.items=items;
        this.books=books;
        codes=new HashSet<string>(items.Keys.Select(k=>k.code),StringComparer.Ordinal);
    }
    internal bool HasNotes(Book book)=>books.ContainsKey(book);
    public string? Find(Entry row)
    {
        if(!books.TryGetValue(row.Source,out var book)||!codes.Contains(row.code))return null;
        return items.TryGetValue(Storage.NoteId(book,row.word,row.code),out var text)?text:null;
    }
    public Dictionary<string,string> ForPage(Page page)
    {
        var found=new Dictionary<string,string>();
        foreach(var row in page.rows)if(Find(row) is string text)found[row.book+":"+row.line]=text;
        return found;
    }
}

public sealed partial class Storage
{
    private string NotesPath=>Path.Combine(Path.GetDirectoryName(SettingsFile)!,EntryNotes.FileName);
    private string NoteBook(Book b)=>NoteBook(b.domain,b.PathName);
    private string NoteBook(string scheme,string path)=>Hash(Encoding.UTF8.GetBytes(key+"\0"+scheme+"\0"+path.ToUpperInvariant()));
    internal static NoteKey NoteId(string book,string word,string code)=>new(book,code,Hash(Encoding.UTF8.GetBytes(word)));
    private static bool ValidNoteKey(NoteKey? id)=>id!=null&&id.code!=null&&id.book!=null&&id.word!=null&&
        id.book.Length==64&&id.word.Length==64&&ValidDigest(id.book)&&ValidDigest(id.word);
    private static bool ValidNote(string? text)=>!string.IsNullOrWhiteSpace(text)&&text!.Length<=10000&&!text.Contains('\0');

    private Dictionary<NoteKey,string> LoadNotes(out byte[]? original)
    {
        ProfileFormat.NoLinks(NotesPath);
        var items=new Dictionary<NoteKey,string>();
        try{
            if(new FileInfo(NotesPath).Length>32*1024*1024)throw new IOException("备注文件过大。");
            original=File.ReadAllBytes(NotesPath);
        }catch(FileNotFoundException){original=null;return items;}
        catch(DirectoryNotFoundException){original=null;return items;}
        var invalid=new InvalidDataException("备注文件格式异常，已保留原文件。");
        try{
            var data=JsonSerializer.Deserialize<NoteFile>(original);
            if(data?.version!=1||data.notes==null)throw invalid;
            foreach(var item in data.notes){
                if(item==null||!ValidNoteKey(item.key)||!ValidNote(item.text)||items.ContainsKey(item.key))throw invalid;
                items.Add(item.key,item.text);
            }
        }catch(JsonException){throw invalid;}
        return items;
    }
    private EntryNotes IndexNotes(Catalog catalog,Dictionary<NoteKey,string> items)
    {
        if(items.Count==0)return EntryNotes.Empty;
        var ids=new HashSet<string>(items.Keys.Select(k=>k.book));
        var books=new Dictionary<Book,string>();
        foreach(var book in catalog.Books){
            var id=NoteBook(book);
            if(ids.Contains(id))books.Add(book,id);
        }
        return new EntryNotes(items,books);
    }
    public EntryNotes ReadNotes(Catalog catalog)=>IndexNotes(catalog,LoadNotes(out _));
    private Alteration NoteFileChange(byte[]? before,Dictionary<NoteKey,string> items)
    {
        var file=new Book(-1,"词条备注","layout",NotesPath,null){origin="entryNotes",Original=before};
        var bytes=items.Count==0?null:JsonSerializer.SerializeToUtf8Bytes(
            new NoteFile(1,items.Select(pair=>new NoteItem(pair.Key,pair.Value)).ToArray()));
        if(bytes?.Length>32*1024*1024)throw new IOException("备注文件超出个人配置文件大小上限。");
        return new Alteration(file,bytes);
    }

    // 单独保存备注只写 WDM 个人目录。持锁合并其他窗口对不同条目的修改。
    public EntryNotes SaveNote(Catalog catalog,RowId target,string previous,string text)
    {
        if(catalog.Scheme!=domain||PathKey(catalog.UserRoot)!=key||target.book<0||target.book>=catalog.Books.Count)
            throw new InvalidOperationException("词库已变化，请刷新后重新选择。");
        var row=catalog.Preview(new[]{target}).Single();
        var id=NoteId(NoteBook(row.Source),row.word,row.code);
        text=text.Trim();
        if(text!=""&&!ValidNote(text))throw new InvalidDataException("请填写不超过 10000 个字符的备注，不能含空字符。");
        EntryNotes result=EntryNotes.Empty;
        PreferenceFile.Locked(NotesPath,()=>{
            if(row.Source.Original!=null)Verify(row.Source.PathName,row.Source.Original);
            var items=LoadNotes(out var before);
            items.TryGetValue(id,out var current);
            if((current??"")!=previous)throw new IOException("这条备注已在其他窗口修改，请刷新后重新核对。");
            if((current??"")!=text){
                if(text=="")items.Remove(id);
                else items[id]=text;
                if(before==null)Directory.CreateDirectory(Path.GetDirectoryName(NotesPath)!);
                Commit(new[]{NoteFileChange(before,items)});
            }
            result=IndexNotes(catalog,items);
        });
        return result;
    }

    private NoteDelta[] ReadNoteBackup(Backup backup)
    {
        if(backup.noteHash==null)return Array.Empty<NoteDelta>();
        var file=Path.Combine(root,backup.id,"notes.bak");
        ProfileFormat.NoLinks(file);
        var bytes=File.ReadAllBytes(file);
        var invalid=new InvalidDataException("备注备份不完整，已停止恢复。");
        if(Hash(bytes)!=backup.noteHash)throw invalid;
        var books=new HashSet<string>(backup.files.Select(f=>NoteBook(backup.domain,f.path)));
        bool Valid(NoteKey? k)=>k==null||ValidNoteKey(k)&&books.Contains(k.book);
        try{
            var changes=JsonSerializer.Deserialize<NoteDelta[]>(bytes);
            if(changes==null||changes.Length==0||changes.Any(d=>d==null||d.from==d.to||
                !Valid(d.from)||!Valid(d.to)||!ValidNote(d.text)))throw invalid;
            return changes;
        }catch(JsonException){throw invalid;}
    }

    // 首次添加备注可能晚于移动或改码。仅在受影响的库里有这类备注时，核对恢复前后的实际行。
    private IEnumerable<NoteDelta> LaterNotes(List<Alteration> plan,EntryNotes index,NoteDelta[] restored)
    {
        var files=plan.Where(a=>(a.Book.group is "user" or "phrase" or "temp")&&a.Book.origin!="phraseRegistry").ToArray();
        var known=new HashSet<NoteKey?>(restored.Select(d=>d.to));
        var pending=new Dictionary<NoteKey,Entry>();
        foreach(var file in files){
            if(!index.HasNotes(file.Book))continue;
            var book=NoteBook(file.Book);
            foreach(var row in file.Book.Entries){
                if(index.Find(row)==null)continue;
                var id=NoteId(book,row.word,row.code);
                if(!known.Contains(id))pending[id]=row;
            }
        }
        if(pending.Count==0)yield break;
        var words=new HashSet<string>(pending.Values.Select(r=>r.word));
        var added=new Dictionary<(string word,string code),NoteKey>();
        var edits=new Dictionary<int,NoteKey>();
        foreach(var file in files){
            if(file.After==null)continue;
            var book=NoteBook(file.Book);
            var original=file.Book.Entries;
            var rows=Catalog.RestoredEntries(file);
            var existing=new HashSet<(string,string)>(original.Where(r=>words.Contains(r.word)).Select(r=>(r.word,r.code)));
            for(int i=0;i<rows.Count;i++){
                var row=rows[i];
                if(files.Length==1&&original.Count==rows.Count&&row.line==original[i].line&&
                    (row.word!=original[i].word||row.code!=original[i].code))
                    edits[row.line]=NoteId(book,row.word,row.code);
                if(!words.Contains(row.word))continue;
                if(existing.Contains((row.word,row.code))){
                    pending.Remove(NoteId(book,row.word,row.code));
                    continue;
                }
                var dest=NoteId(book,row.word,row.code);
                added[(row.word,row.code)]=dest;
                if(row.inspection is {repairable:true,cleaned:string code})added[(row.word,code)]=dest;
            }
        }
        foreach(var pair in pending){
            var row=pair.Value;
            if(!edits.TryGetValue(row.line,out var dest))added.TryGetValue((row.word,row.code),out dest);
            yield return new NoteDelta(pair.Key,dest,index.Find(row)!);
        }
    }

    // 备份只记录本次转移或删除的备注。恢复移动时把最新备注移回，不覆盖无关的后续修改。
    private void CommitWithNotes(Catalog catalog,Change change,List<Alteration> plan,string description,
        SubBackup? operation,NoteDelta[] restored,Action verifyCommit)
    {
        void Save(List<NoteDelta> changes,Alteration? file=null){
            BackupAll(plan,description,operation,changes);
            verifyCommit();
            if(file==null)Commit(plan);
            else Commit(plan.Concat(new[]{file}));
        }
        if(change.action is not ("edit" or "move" or "transferTemp" or "delete" or "deleteTemp" or
            "renameBook" or "renameLibrary" or "deleteBook" or "deleteLibrary" or "systemReset" or "restore")){
            Save(new());
            return;
        }
        PreferenceFile.Locked(NotesPath,()=>{
            var items=LoadNotes(out var before);
            var changes=new List<NoteDelta>();
            void Move(NoteKey? from,NoteKey? to,string text){
                if(from==to)return;
                if(from!=null){
                    if(!items.TryGetValue(from,out var current))return;
                    if(change.action=="restore"&&to==null&&current!=text)
                        throw new InvalidOperationException("备注后来又发生了变化，已停止恢复。");
                    text=current;
                    items.Remove(from);
                }
                if(to!=null){
                    if(items.ContainsKey(to))throw new InvalidOperationException("目标已有另一条备注，已停止保存。");
                    items.Add(to,text);
                }
                changes.Add(new NoteDelta(from,to,text));
            }
            if(change.action=="restore"){
                if(items.Count!=0){
                    var later=LaterNotes(plan,IndexNotes(catalog,items),restored).ToArray();
                    foreach(var d in later)Move(d.from,d.to,d.text);
                }
                foreach(var d in restored)Move(d.to,d.from,d.text);
            }else if(items.Count>0){
                var index=IndexNotes(catalog,items);
                if(change.action is "renameBook" or "renameLibrary" or "deleteBook" or "deleteLibrary"){
                    var source=NoteBook(catalog.Books[change.target]);
                    var target=plan.FirstOrDefault(a=>(a.Book.origin is "sub" or "phraseLib")&&a.After!=null)?.Book;
                    var dest=target==null?null:NoteBook(target);
                    foreach(var id in items.Keys.Where(k=>k.book==source).ToArray())
                        Move(id,dest==null?null:id with{book=dest},items[id]);
                }else if(change.action=="systemReset"){
                    var system=catalog.Preview(change.rows).Single();
                    var main=catalog.Books.Single(b=>b.origin=="userPhrase");
                    Move(NoteId(NoteBook(main),system.word,system.code),null,"");
                }else{
                    foreach(var group in change.rows.GroupBy(r=>r.book)){
                        var source=catalog.Books[group.Key];
                        if(!index.HasNotes(source))continue;
                        var rows=group.ToDictionary(r=>r.line);
                        foreach(var entry in source.Entries){
                            if(!rows.TryGetValue(entry.line,out var row)||index.Find(entry) is not string text)continue;
                            var id=NoteId(NoteBook(source),entry.word,entry.code);
                            NoteKey? next=null;
                            if(change.action=="edit"){
                                var word=source.isPhrase?PhraseInfo.PhraseText(PhraseInfo.EncodeText(change.word)):change.word;
                                next=NoteId(id.book,word,change.code);
                            }else if(change.action is "move" or "transferTemp"){
                                var code=row.repair||row.correction!=null?entry.inspection!.cleaned!:entry.code;
                                next=id with{book=NoteBook(catalog.Books[change.target]),code=code};
                            }
                            Move(id,next,text);
                        }
                    }
                }
            }
            Save(changes,changes.Count==0?null:NoteFileChange(before,items));
        });
    }
}
