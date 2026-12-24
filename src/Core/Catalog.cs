using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Tomlyn;
using Tomlyn.Model;

namespace Wdm.Core;

public sealed class Book
{
    public int id { get; }
    public string name { get; }
    public string group { get; }
    public string file { get; }
    public bool? enabled { get; }
    public int count => Entries.Count;
    internal readonly List<Entry> Entries = new();
    internal readonly string PathName;
    internal byte[]? Original;
    internal int Skipped;
    internal int Word=0, Code=1, Weight=2;
    public bool canManageTemp {get;internal set;}
    public bool canEdit { get; private set; }
    public bool locked { get; internal set; }
    public bool editable { get=>canEdit&&!locked; internal set=>canEdit=value; }
    public string origin { get; internal set; }="";
    public string domain { get; internal set; }="pinyin";
    internal DictionaryDomain Definition=DictionaryDomain.Pinyin;
    public bool thirdParty=>isSystem&&!isPhrase&&Definition.imported;
    public bool pendingCreation { get; internal set; }
    public string identity => origin+"/"+file;
    public List<string> duplicateFiles { get; } = new();
    internal SystemPair? Pair;
    public bool hasOverride=>Pair?.UserHash!=null;
    public bool identicalOverride=>hasOverride&&Pair!.UserHash==Pair.BuiltInHash;
    public bool isSystem => origin is "system" or "builtIn" or "systemPhrase";
    public bool isPhrase => group=="phrase";
    public bool canConfigure {get;internal set;}
    public string[]? offSchemas {get;internal set;}
    public PhraseSource? phraseSource {get;internal set;}

    internal Book(int index, string title, string category, string path, bool? state)
    {
        id = index;
        name = title;
        group = category;
        file = Path.GetFileName(path);
        PathName = Path.GetFullPath(path);
        enabled = state;
    }
}

public sealed class Entry
{
    public int book { get; }
    public string word { get; }
    public string code { get; }
    public string weight { get; }
    public int line { get; }
    public TempUsage? temp {get;internal set;}
    public PhraseInfo? phrase { get; internal set; }
    internal readonly string Key;
    internal readonly int? NumericWeight;
    internal Entry(int source, int number, string text, string spelling, string value)
    {
        book = source;
        line = number;
        word = text;
        code = spelling;
        weight = value;
        NumericWeight=int.TryParse(value,out var numeric)?numeric:null;
        Key = spelling.Replace(" ", "");
    }
}

public sealed class Page
{
    public const int Size = 100;
    public int total { get; internal set; }
    public int page { get; internal set; }
    public List<int> sourceIds { get; } = new();
    public int located {get;internal set;}=-1;
    public int sources => sourceIds.Count;
    public List<Entry> rows { get; } = new();
}

// 一次刷新产生一份只读快照。只有当前页会传给 WebView2。
public sealed partial class Catalog
{
    public readonly List<Book> Books = new();
    public readonly List<string> Warnings = new();
    public DictionaryDomain Domain { get; private set; }=DictionaryDomain.Pinyin;
    public string Scheme=>Domain.id;
    public static Catalog Load(string install, string user,string scheme="pinyin")
    {
        var definition=scheme=="pinyin"?DictionaryDomain.Pinyin:DictionaryDomain.Discover(install,user).SingleOrDefault(d=>d.id==scheme)
            ?? throw new InvalidDataException("找不到词库方案，请重新扫描。");
        var result = new Catalog {Domain=definition};
        result.Scan(install, user);
        foreach(var b in result.Books){
            b.domain=b.isPhrase?"phrases":result.Scheme;
            b.Definition=definition;
            if((b.editable||b.canManageTemp)&&!Storage.LocalFolder(b.PathName,result.UserRoot)){
                b.editable=b.canManageTemp=b.canConfigure=false;
                result.Warnings.Add(b.file+" 所在目录含重定向，仅供查看。");
            }
        }
        return result;
    }

    private TomlTable? Config(string path)
    {
        if (!File.Exists(path)) return null;
        try { return TomlSerializer.Deserialize<TomlTable>(File.ReadAllText(path)); }
        catch (Exception ex) when (ex is TomlException or IOException or UnauthorizedAccessException)
        {
            Warnings.Add(Path.GetFileName(path) + " 读取失败，部分状态未知");
            return null;
        }
    }

    private static object? Value(TomlTable? table, string key) =>
        table != null && table.TryGetValue(key, out var v) ? v : null;

    private void Scan(string install, string user)
    {
        UserRoot=Path.GetFullPath(user);
        SchemaRoot=Path.Combine(UserRoot,"schemas");
        InstalledSchemas=Path.GetFullPath(Path.Combine(install,"data","schemas"));
        var personal = Path.Combine(user, "data", Scheme);
        var builtIn = Path.Combine(install, "data", "schemas", Scheme);
        var localExt = Path.Combine(user, "schemas", Scheme, "ext");
        var active = Value(Value(Config(Path.Combine(user, "config.toml")), "schema") as TomlTable, "active") as string;
        var layout = Scheme=="pinyin" && active=="shuangpin" ? "shuangpin" : Scheme;
        Registry=new BookRegistry(personal,Scheme,Warnings);
        var schemas=Domain.imported?Path.Combine(user,"schemas"):Path.Combine(install,"data","schemas");
        var manifest=Scheme=="pinyin"?Path.Combine(schemas,layout+".schema.toml"):Domain.Manifest;
        var schema=Domain.Config??Config(manifest);
        if (!Directory.Exists(builtIn) && !File.Exists(manifest)) Warnings.Add("未找到"+Domain.label+"方案，请核对安装路径");
        if(Domain.table && new[]{personal,Path.Combine(personal,"dicts")}.Any(dir=>
            Directory.Exists(dir)&&(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0))
            throw new InvalidDataException("用户码表目录含重定向，无法确定写入位置。");
        var main = Path.Combine(personal, "user.dict.yaml");
        if (File.Exists(main)) Add(main, "主词库", "user");
        else if(schema!=null && Directory.Exists(Path.Combine(user,"data"))) PendingMain(main);
        else if(!Directory.Exists(personal))Warnings.Add("未找到用户词库目录，请核对数据路径");
        foreach (var path in Files(Path.Combine(personal, "dicts")))
        {
            var name = Stem(path);
            var off=Registry.Off(name);
            int index=Books.Count;
            Add(path,name,"user",Registry.Valid?!off.Contains(layout):null);
            if(Books.Count>index){
                Books[index].offSchemas=off;
                Books[index].canConfigure=Registry.Valid&&Registry.FileBook.editable;
            }
        }
        if(Scheme=="pinyin") ScanPinyin(builtIn,localExt,schema);
        else ScanTables(schemas,localExt,schema);
        var temp = Path.Combine(personal, "temp.dict.yaml");
        if (File.Exists(temp)) Add(temp, "临时词库", "temp");
        ScanPhrases(install,user,active);
    }
    private void ScanPinyin(string builtIn,string localExt,TomlTable? schema)
    {
        var names = new Dictionary<string,string> {
            ["8105"]="通用字表", ["41448"]="大字表", ["base"]="基础词库",
            ["ext"]="扩展词表", ["others"]="其他词条", ["corrections"]="错音错字提示"
        };
        // 先按清风的相对路径选取实际文件，再合并其他相同副本。
        var seen = new Dictionary<string,Book>(StringComparer.Ordinal);
        foreach (var path in Files(Path.Combine(builtIn, "cn_dicts")))
            AddInstalled(path,names.TryGetValue(Stem(path),out var n)?n:Stem(path),"system",seen);

        var labels = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        if (Value(schema,"dictionaries") is TomlTableArray tables)
            foreach (var table in tables)
                if (Value(table,"path") is string p && Value(table,"label") is string label)
                    labels[Path.GetFileName(p)] = label;
        var installed = Files(Path.Combine(builtIn,"ext"));
        var builtInFiles = new HashSet<string>(installed.Select(Path.GetFileName),StringComparer.OrdinalIgnoreCase);
        string Title(string path)=>labels.TryGetValue(Path.GetFileName(path),out var label)?label:Stem(path);
        foreach(var path in installed)
            AddInstalled(path,Title(path),"ext",seen);
        foreach(var path in Files(localExt))
        {
            if(!builtInFiles.Contains(Path.GetFileName(path)))
                Add(path,Title(path)+" · 用户","ext",origin:"localExt",seen:seen);
        }
    }

    private static string Stem(string path) => Path.GetFileName(path).Substring(0, Path.GetFileName(path).Length - ".dict.yaml".Length);
    private string[] Files(string folder)
    {
        if (!Directory.Exists(folder)) return Array.Empty<string>();
        try { return Directory.GetFiles(folder, "*.dict.yaml").OrderBy(p => p, StringComparer.CurrentCulture).ToArray(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warnings.Add(Path.GetFileName(folder) + " 目录无法读取");
            return Array.Empty<string>();
        }
    }

    private void Add(string path, string title, string group, bool? enabled = null,string? origin=null,
        Dictionary<string,Book>? seen=null,SystemPair? pair=null)
    {
        var book = new Book(Books.Count, title, group, path, enabled);
        book.origin=origin ?? (group=="user" ? (Path.GetFileName(Path.GetDirectoryName(path))=="dicts"?"sub":"main") : group);
        book.Pair=pair;
        try
        {
            using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            using var snapshot=seen!=null || group is "user" or "temp" ? new MemoryStream() : null;
            if(snapshot!=null){
                file.CopyTo(snapshot);
                snapshot.Position=0;
                if(group is "user" or "temp")book.Original=snapshot.ToArray();
            }
            // 对实际解析的同一份字节快照计算摘要，文件名、词条数和文件大小均不能作为合并依据。
            string? fingerprint=null;
            if(seen!=null){
                fingerprint=SystemPair.Fingerprint(snapshot!);
                if(pair!=null&&!book.hasOverride)pair.BuiltInHash=fingerprint;
                if(book.hasOverride){
                    pair!.UserHash=fingerprint;
                    if(book.identicalOverride)book.duplicateFiles.Add("安装目录 · "+book.file);
                }else if(seen.TryGetValue(fingerprint,out var existing)){
                    existing.duplicateFiles.Add((book.origin=="localExt"?"用户目录":"安装目录")+" · "+book.file);
                    return;
                }
                snapshot!.Position=0;
            }
            int skipped = Read((Stream?)snapshot??file, book);
            book.Skipped=skipped;
            if(group=="temp"){
                LoadUsage(book);
                try{CheckTempFile(book);}
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){book.canManageTemp=false;}
                if(!book.canManageTemp)Warnings.Add("临时词库格式或文件权限不支持修改，仅供查看。");
            }
            book.editable = group=="user" && skipped==0 && book.Weight==2 &&
                Math.Min(book.Word,book.Code)==0 && Math.Max(book.Word,book.Code)==1 &&
                (File.GetAttributes(path) & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint))==0;
            Books.Add(book);
            if(fingerprint!=null)seen![fingerprint]=book;
            if (skipped > 0) Warnings.Add($"{book.file} 有 {skipped} 行格式无法识别");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException or InvalidDataException)
        {
            Warnings.Add(book.file + " 无法读取或列定义不受支持");
        }
    }

    private static int Read(Stream stream, Book book,Action<string,string,string>? frequency=null)
    {
        // 允许 UTF-8 文件头，但不能因发现其他编码的 BOM 就切换解码器。
        using var reader = new StreamReader(stream,new UTF8Encoding(true,true),detectEncodingFromByteOrderMarks:false);
        var columns = new List<string>();
        int word=0, code=1, weight=2, number=0, skipped=0, count=-1,created=-1,last=-1;
        bool safeTemp=false;
        bool header=false, block=false, data=false, declared=false;
        string? raw;
        while ((raw = reader.ReadLine()) != null)
        {
            number++;
            if(raw.IndexOf('\0')>=0)throw new InvalidDataException("词库中含有空字符。");
            if (raw.Length==0 || raw[0]=='#') continue;
            if (!data)
            {
                var line = raw.Split('#')[0].Trim();
                if (line.Length == 0) continue;
                if (line=="---") { header=true; continue; }
                if (header && line!="...")
                {
                    if (line.StartsWith("columns:", StringComparison.Ordinal))
                    {
                        declared=true;
                        var list = line.Substring(8).Trim();
                        block = list.Length==0;
                        if (!block) columns.AddRange(list.Trim('[',']').Split(',').Select(Field));
                    }
                    else if (block && line.StartsWith("-")) columns.Add(Field(line.Substring(1)));
                    else block=false;
                    continue;
                }
                if (declared)
                {
                    word=columns.IndexOf("text");
                    code=columns.IndexOf("code");
                    weight=columns.IndexOf("weight");
                    count=columns.IndexOf("count");
                    created=columns.IndexOf("created_at");
                    last=columns.IndexOf("last_used");
                    safeTemp=book.group=="temp" && columns.Count==5 && weight>=0 && count>=0 && created>=0;
                    if (word<0 || code<0) throw new InvalidDataException();
                }
                if(frequency!=null&&last<0)throw new InvalidDataException();
                data=true;
                if (line=="...") continue;
            }
            var parts=raw.Split('\t');
            if (parts.Length<=Math.Max(word,code) || parts[word].Length==0)
            {
                if (!string.IsNullOrWhiteSpace(raw) && !raw.TrimStart().StartsWith("#")) skipped++;
                continue;
            }
            if(frequency!=null){
                if(last<parts.Length)frequency(parts[word],parts[code],parts[last]);
                continue;
            }
            var e=new Entry(book.id,number,parts[word],parts[code],weight>=0 && weight<parts.Length ? parts[weight] : "");
            if(book.group=="temp"){
                if(count>=0&&created>=0&&parts.Length==columns.Count&&parts[code].Length>0&&
                    int.TryParse(parts[count],out int uses)&&uses>=0&&TempUsage.Timestamp(parts[created],out long seconds))
                    e.temp=new TempUsage(uses,seconds);
                else safeTemp=false;
                if(!e.NumericWeight.HasValue)safeTemp=false;
            }
            book.Entries.Add(e);
        }
        if (header && !data) throw new InvalidDataException();
        book.canManageTemp=safeTemp && skipped==0;
        book.Word=word;
        book.Code=code;
        book.Weight=declared && columns.Count!=3 ? -1 : weight;
        return skipped;
    }
    private static string Field(string field) => field.Trim().Trim('"','\'');

    // 选区发生增删后，按原行号补齐批量操作的首屏预览。
    public Entry[] Preview(RowId[] rows)
    {
        if(rows.Length>Page.Size)throw new InvalidDataException("预览条数超限。");
        return rows.Select(row=>{
            var entries=Books[row.book].Entries;
            int lo=0,hi=entries.Count-1;
            while(lo<=hi){
                int mid=lo+(hi-lo)/2;
                var entry=entries[mid];
                if(entry.line==row.line)return entry;
                if(entry.line<row.line)lo=mid+1;else hi=mid-1;
            }
            throw new InvalidDataException("选中项已变化，请重新选择。");
        }).ToArray();
    }

    public Page Search(string scope, string query, bool exact, int page, CancellationToken token = default, bool wordOnly = false, bool allEditable = false,
        int[]? include=null, Func<Entry,bool>? filter=null, string sort="", bool descending=false, int from=-1, int to=-1,int? maxUses=null,int? minIdle=null,Entry? focus=null)
    {
        bool tempScope=scope=="temp" || Books.Any(b=>b.group=="temp"&&scope==b.id.ToString());
        bool Selectable(Book b)=>tempScope?b.canManageTemp:b.editable;
        if(tempScope&&(maxUses.HasValue||minIdle.HasValue)){
            var original=filter;
            filter=e=>e.temp!=null&&(!maxUses.HasValue||e.temp.uses<=maxUses.Value)&&
                (!minIdle.HasValue||e.temp.idle>=minIdle.Value)&&(original==null||original(e));
        }
        var result = new Page { page = Math.Max(0, Math.Min(page, int.MaxValue/Page.Size)) };
        var q = wordOnly ? query : query.Trim();
        var key = q.Replace(" ", "");
        bool range=from>=0 && to>=from;
        int skip = range?from:result.page * Page.Size;
        int limit=allEditable || range ? 100000 : Page.Size;
        List<Entry>? ordered=sort!="" ? new List<Entry>() : null;
        string? cacheKey=ordered!=null && filter==null && !allEditable
            ? string.Join("|",scope,sort,descending,exact,wordOnly,include==null?"*":string.Join(",",include),q) : null;
        void Take(Entry e,int index)
        {
            if (index<skip || range && (index>to || !Selectable(Books[e.book])))return;
            if (range)result.total++;
            if (result.rows.Count<limit)result.rows.Add(e);
        }
        void Window(List<Entry> rows)
        {
            if(focus!=null)result.located=rows.IndexOf(focus);
            if(!range&&!allEditable){
                result.page=result.located>=0?result.located/Page.Size:Math.Min(result.page,Math.Max(0,(rows.Count-1)/Page.Size));
                skip=result.page*Page.Size;
            }
            if(!range)result.total=rows.Count;
            for(int i=skip;i<rows.Count && (range?i<=to:i-skip<limit);i++)Take(rows[i],i);
        }
        var previous=lastSort;
        if(cacheKey!=null && previous?.Key==cacheKey){
            result.sourceIds.AddRange(previous.Sources);
            Window(previous.Rows);
            return result;
        }
        int matched=0;
        foreach (var b in Books)
        {
            token.ThrowIfCancellationRequested();
            if (scope=="all" && include==null && b.isPhrase)continue;
            if (allEditable && !Selectable(b)) continue;
            if (include!=null ? !include.Contains(b.id) : scope!="all" && scope!=b.group && scope!=b.id.ToString()) continue;
            var before=matched;
            if (q.Length==0 && filter==null)
            {
                if(ordered==null&&focus?.book==b.id){
                    var index=b.Entries.IndexOf(focus);
                    if(index>=0)result.located=matched+index;
                }
                if(ordered!=null)ordered.AddRange(b.Entries);
                else for(int i=Math.Max(0,skip-before);i<b.count && (range?i+before<=to:result.rows.Count<limit);i++)
                    Take(b.Entries[i],before+i);
                matched+=b.count;
            }
            else foreach (var e in b.Entries)
            {
                if ((e.line & 1023)==0) token.ThrowIfCancellationRequested();
                if (filter!=null && !filter(e)) continue;
                bool match = q.Length==0 || (exact ? string.Equals(e.word,q,Scheme=="english"&&!b.isPhrase?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal) : e.word.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0);
                if (!match && !wordOnly)
                    match = exact ? string.Equals(e.Key,key,StringComparison.OrdinalIgnoreCase) : e.Key.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0;
                if(!match)continue;
                if(ordered!=null)ordered.Add(e);
                else {
                    if(e==focus)result.located=matched;
                    Take(e,matched);
                }
                matched++;
            }
            if (matched>before) result.sourceIds.Add(b.id);
        }
        if(ordered!=null)
        {
            Order(ordered,sort,descending,token);
            if(cacheKey!=null)lastSort=new SortedResult(cacheKey,ordered,result.sourceIds.ToArray());
            Window(ordered);
        }
        else if(!range){
            result.total=matched;
            // 顺序浏览不建立全库索引。仅当定位到另一页或页数减少时重新取页。
            int target=result.located>=0?result.located/Page.Size:Math.Max(0,(matched-1)/Page.Size);
            if(!allEditable&&(result.located>=0?result.page!=target:result.page>target)){
                var adjusted=Search(scope,query,exact,target,token,wordOnly,include:include,filter:filter);
                adjusted.located=result.located;
                return adjusted;
            }
        }
        return result;
    }
}
