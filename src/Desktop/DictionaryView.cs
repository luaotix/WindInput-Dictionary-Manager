using System;
using System.IO;
using System.Linq;
using System.Text;

// 页面打包只依赖资源目录和宿主提供的配色，不依赖主窗口、个人目录或词库。
internal static class DictionaryView
{
#if WDM_STABLE
    private const string Channel="正式版";
#else
    private const string Channel="预览版";
#endif
    private static readonly string[] Styles={"components","style","editor","library","interaction","organization","domains","preferences","phrases","overrides","inspection","templates"};
    private static readonly string[] Scripts={"typography","components","bridge","app","preferences","settings","editor","addition","library","columns","interaction","organization","domains","phrases","libraries","overrides","data","temporary","resume","templateModel","phraseSyntax","phraseSource","templates","templateStudio","shortcuts","inspection"};

    private static Stream Open(string directory,string file)
    {
        if(directory.Length!=0)return File.OpenRead(Path.Combine(directory,file));
        return typeof(DictionaryView).Assembly.GetManifestResourceStream("desktop."+file)
            ?? throw new InvalidDataException("缺少词库界面资源 "+file);
    }

    internal static string Read(string directory,string file)
    {
        using var reader=new StreamReader(Open(directory,file),Encoding.UTF8);
        return reader.ReadToEnd();
    }

    internal static byte[] Build(string directory,string theme,string paletteCss)
    {
        string Asset(string file)=>Read(directory,file);
        using var logo=Open(directory,"brand.png");
        using var buffer=new MemoryStream();
        logo.CopyTo(buffer);
        var styles=Asset("design.css")+paletteCss+string.Join("\n",Styles.Select(f=>Asset(f+".css")));
        var scripts="'use strict';\n"+string.Join("\n",Scripts.Select(f=>Asset(f+".js")));
        var html=Asset("index.html").Replace("THEME_ID",theme).Replace("WDM_VERSION",WdmInfo.Version)
            .Replace("WDM_CHANNEL",Channel)
            .Replace("BRAND_DATA",Convert.ToBase64String(buffer.ToArray()))
            .Replace("/*style*/",styles).Replace("/*script*/",scripts);
#if WDM_MODULE
        html=html.Replace("<html lang=", "<html data-embedded lang=");
#endif
        return Encoding.UTF8.GetBytes(html);
    }
}
