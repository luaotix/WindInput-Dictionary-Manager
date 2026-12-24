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
    private static readonly string[] Styles={"components","style","editor","library","interaction","organization","domains","preferences","phrases","overrides"};
    private static readonly string[] Scripts={"typography","components","bridge","app","preferences","settings","editor","library","columns","interaction","organization","domains","phrases","libraries","overrides","data","temporary","resume","shortcuts"};

    internal static byte[] Build(string directory,string theme,string paletteCss)
    {
        string Asset(string file)=>File.ReadAllText(Path.Combine(directory,file));
        var styles=Asset("design.css")+paletteCss+string.Join("\n",Styles.Select(f=>Asset(f+".css")));
        var scripts="'use strict';\n"+string.Join("\n",Scripts.Select(f=>Asset(f+".js")));
        var html=Asset("index.html").Replace("THEME_ID",theme).Replace("WDM_VERSION",WdmInfo.Version)
            .Replace("WDM_CHANNEL",Channel)
            .Replace("BRAND_DATA",Convert.ToBase64String(File.ReadAllBytes(Path.Combine(directory,"brand.png"))))
            .Replace("/*style*/",styles).Replace("/*script*/",scripts);
        return Encoding.UTF8.GetBytes(html);
    }
}
