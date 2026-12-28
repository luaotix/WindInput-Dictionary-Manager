using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Wdm.Core;

namespace Wdm.Desktop;

public sealed partial class DictionaryWorkspace
{
    private sealed class ListChanges
    {
        public string? density {get;set;}
        public bool resetWidths {get;set;}
        public bool resetColumns {get;set;}
    }

    // 同 WTM 使用 uiTheme / font / shortcuts。词库布局只改指定字段，不传回整份分类和保护记录。
    private Dictionary<string,object> interfaceOptions=new();
    private string currentAppearance="{}";
    private bool damagedAppearance;

    private string LoadInterface()
    {
        currentAppearance=ReadOptions(InterfaceFile);
        damagedAppearance=false;
        try {
            interfaceOptions=json.Deserialize<Dictionary<string,object>>(currentAppearance)
                ?? throw new ArgumentException();
            if(interfaceOptions.TryGetValue("startup",out var data)&&data is Dictionary<string,object> startup)
                startup.Remove("filters");
        }
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or FormatException or OverflowException) {
            interfaceOptions=new();
            damagedAppearance=true;
        }
        if(interfaceOptions.TryGetValue("uiTheme",out var id) && id is string theme && Palettes.ContainsKey(theme))return theme;
        var legacy=Path.Combine(profile,"palette.txt");
        var fallback=File.Exists(legacy)?File.ReadAllText(legacy).Trim():"";
        var resolved=Palettes.ContainsKey(fallback)?fallback:WdmInfo.Themes[0];
        interfaceOptions["uiTheme"]=resolved;
        return resolved;
    }

    private string UpdatedLayout(ListChanges changes)
    {
        var next=json.Deserialize<Dictionary<string,object>>(currentOptions);
        if(changes.density!=null){
            if(changes.density is not ("compact" or "normal" or "open"))throw new InvalidDataException("请选择词条行距。");
            next["density"]=changes.density;
        }
        if(changes.resetWidths){next.Remove("widths");next.Remove("tempWidths");next.Remove("freqWidths");next.Remove("shadowWidths");}
        if(changes.resetColumns){next.Remove("columnOrder");next.Remove("tempOrder");next.Remove("freqOrder");next.Remove("shadowOrder");}
        return json.Serialize(next);
    }

    private void SaveInterface(Request r)
    {
        var next=new Dictionary<string,object>(interfaceOptions);
        if(r.uiTheme!=null){
            if(!Palettes.ContainsKey(r.uiTheme))throw new InvalidDataException("请选择有效的界面配色。");
            next["uiTheme"]=r.uiTheme;
        }
        if(r.startup!=null){
            if(r.startup.mode is not ("last" or "all" or "fixed") || r.startup.mode=="fixed" &&
               (!domains.enabled.Contains(r.startup.domain)||r.startup.root!=RootKey||string.IsNullOrEmpty(r.startup.scope)))
                throw new InvalidDataException("请选择有效的启动方案和位置。");
            next["startup"]=r.startup;
        }
        if(r.defaultWeight.HasValue)next["defaultWeight"]=r.defaultWeight.Value;
        if(r.lowercaseEnglishCode.HasValue)next["lowercaseEnglishCode"]=r.lowercaseEnglishCode.Value;
        if(r.wrapWords.HasValue)next["wrapWords"]=r.wrapWords.Value;
        if(r.wrapPhrases.HasValue)next["wrapPhrases"]=r.wrapPhrases.Value;
        if(r.font!=null){
            if(!r.font.TryGetValue("size",out var size)||size is not int s||s is <12 or >20||
               !r.font.TryGetValue("points",out var points)||points is not int n||n is <10 or >72)
                throw new InvalidDataException("请检查界面和词条的字号。");
            next["font"]=r.font;
        }
        if(r.shortcuts!=null){
            var used=new HashSet<string>();
            foreach(var combo in r.shortcuts.Values)
                if(!string.IsNullOrEmpty(combo) && !used.Add(combo))throw new InvalidDataException("请检查重复的快捷键。");
            var keys=next.TryGetValue("shortcuts",out var old) && old is Dictionary<string,object> saved
                ?new Dictionary<string,object>(saved):new Dictionary<string,object>();
            foreach(var key in r.shortcuts)keys[key.Key]=key.Value;
            next["shortcuts"]=keys;
        }
        if(r.limits!=null)next["limits"]=r.limits;
        var editGlobal=r.startup!=null||r.limits!=null||r.uiTheme!=null||r.defaultWeight.HasValue||r.lowercaseEnglishCode.HasValue||
            r.wrapWords.HasValue||r.wrapPhrases.HasValue||r.font!=null||r.shortcuts!=null;
        var text=editGlobal?json.Serialize(next):currentAppearance;
        if(editGlobal && text.Length>500000)throw new InvalidDataException("本地偏好过大。");
        string? layout=null;
        if(r.listChanges!=null){
            // CommitSettings 已排除其他操作，同时修改存储上限时会自行占用 loading。
            if(catalog==null||r.revision!=revision)throw new InvalidOperationException("词库正在变化，请稍后重试。");
            layout=UpdatedLayout(r.listChanges);
            if(layout.Length>500000)throw new InvalidDataException("词库偏好过大。");
        }

        PreferenceFile.Locked(InterfaceFile,()=>{
            if(editGlobal && ReadOptions(InterfaceFile)!=currentAppearance)
                throw new InvalidOperationException("其他窗口已修改全局设置。请重新打开当前窗口后再修改。");
            if(layout!=null && storage.ReadBookOptions()!=currentOptions)
                throw new InvalidOperationException("其他窗口已修改词库设置，请刷新词库后重试。");
            // 先替换全局偏好，按方案的文件仍由 Storage 在原互斥锁中二次检查并提交。
            // 第二步失败只回退本次写入，保留来自其他窗口的改动。
            bool existed=File.Exists(InterfaceFile);
            if(editGlobal){
                if(damagedAppearance && existed)
                    File.Copy(InterfaceFile,InterfaceFile+"."+Guid.NewGuid().ToString("N")+".original");
                WritePreference(InterfaceFile,text);
            }
            if(layout!=null){
                try { storage.UpdateBookOptions(currentOptions,layout); }
                catch(Exception error){
                    if(editGlobal){
                        try {
                            if(ReadOptions(InterfaceFile)!=text)throw new IOException("偏好已被其他窗口更改。");
                            if(existed)WritePreference(InterfaceFile,currentAppearance);
                            else File.Delete(InterfaceFile);
                        }
                        catch(Exception rollback){
                            throw new IOException("列表设置未保存，全局偏好未能回退。请检查设置。"+rollback.Message,error);
                        }
                    }
                    throw;
                }
                currentOptions=layout;
            }
            if(editGlobal){
                interfaceOptions=next;
                currentAppearance=text;
                damagedAppearance=false;
                if(r.startup!=null)TrimViews(r.startup);
            }
        });
    }
}
