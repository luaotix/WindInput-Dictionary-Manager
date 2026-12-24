using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Wdm.Core;

namespace Wdm.Desktop;

public sealed partial class DictionaryWorkspace
{
    private sealed class Domains
    {
        public string[] enabled {get;set;}=DictionaryDomain.Defaults;
        public string[] order {get;set;}=Array.Empty<string>();
        public string active {get;set;}="pinyin";
        [System.Web.Script.Serialization.ScriptIgnore] public DictionaryDomain[] all=Array.Empty<DictionaryDomain>();
        [System.Web.Script.Serialization.ScriptIgnore] public string[] notes=Array.Empty<string>();
        internal string StoreId=>active==""?"pinyin":active;
    }
    private Domains domains=new();
    private string? currentDomains;
    internal string DomainsFile=>Path.Combine(profile,"schemes.json");
    private object DomainInfo()=>new {domains.active,domains.enabled,domains.all,domains.notes};
    private static Domains ResolveDomains(string root,string data,Domains state)
    {
        var notes=new System.Collections.Generic.List<string>();
        var all=DictionaryDomain.Discover(root,data,notes);
        var ids=all.Select(d=>d.id).ToArray();
        var order=(state.order??Array.Empty<string>()).Intersect(ids).Union(ids).ToArray();
        var enabled=order.Intersect(state.enabled??Array.Empty<string>()).ToArray();
        if(enabled.Length==0)enabled=order.Where(id=>DictionaryDomain.Defaults.Contains(id)).Take(1).ToArray();
        return new Domains{all=all,notes=notes.ToArray(),order=order,enabled=enabled,
            active=enabled.Contains(state.active)?state.active:enabled.FirstOrDefault()??""};
    }
    private static Catalog LoadSelection(string root,string data,Domains state)
    {
        if(state.active!="")return Catalog.Load(root,data,state.active);
        var blank=new Catalog();
        blank.Warnings.Add("请在设置中勾选要管理的词库方案。");
        return blank;
    }
    private Domains ReadDomains(string? text)
    {
        try{return json.Deserialize<Domains>(text??"{}")??new Domains();}
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or FormatException or OverflowException){
            return new Domains();
        }
    }
    private void LoadDomains()
    {
        currentDomains=PreferenceFile.Read(DomainsFile);
        domains=ResolveDomains(install,user,ReadDomains(currentDomains));
    }
    private void SaveDomains(Domains state)
    {
        var next=json.Serialize(state);
        PreferenceFile.Update(DomainsFile,currentDomains,next);
        currentDomains=next;
    }
    private async Task SwitchDomain(Request request)
    {
        if(loading||saving||request.revision!=revision){
            PostJson(new {domainError="词库正在变化，请稍后重试。",domains=DomainInfo()});return;
        }
        loading=true;
        try {
            if(request.op=="domainOrder"){
                var ids=request.schemes??Array.Empty<string>();
                if(ids.Length!=domains.enabled.Length||ids.Intersect(domains.enabled).Count()!=ids.Length)
                    throw new InvalidOperationException("已开启的方案有变化，请重新排序。");
                // 只替换已开启方案的槽位，临时关闭的方案重新勾选时仍在原位。
                int index=0;
                var order=domains.order.Select(id=>domains.enabled.Contains(id)?ids[index++]:id).ToArray();
                var sorted=new Domains{active=domains.active,all=domains.all,notes=domains.notes,enabled=ids,order=order};
                SaveDomains(sorted);
                domains=sorted;
                PostJson(new {domains=DomainInfo(),domainSaved=true});
                return;
            }
            bool rescan=request.op=="rescan";
            var state=await Task.Run(()=>ResolveDomains(install,user,new Domains{
                order=domains.order,enabled=request.schemes??domains.enabled,active=rescan?domains.active:request.scope}));
            if(!rescan&&!state.enabled.Contains(request.scope))throw new InvalidOperationException("方案已移除或不可用，请重新扫描。");
            if(!rescan&&state.active==domains.active){
                SaveDomains(state);
                domains=state;
                PostJson(new {domains=DomainInfo(),domainSaved=true});
                return;
            }
            var next=await Task.Run(()=>LoadSelection(install,user,state));
            await memoryWrites;
            if(closing)return;
            var store=new Storage(user,profile,state.StoreId);
            string options=store.ReadBookOptions();
            next.Configure(options);
            if(!rescan)SaveDomains(state);
            search?.Cancel();detail?.Cancel();analysis?.Cancel();relations=null;
            storage=store;domains=state;
            Publish(next,null,true,options,request.open);
        }
        catch(Exception ex){PostJson(new {domainError=ex.GetBaseException().Message,domains=DomainInfo()});}
        finally {loading=false;}
    }
}
