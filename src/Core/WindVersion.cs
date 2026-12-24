using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Wdm.Core;

public static class WindVersion
{
    // 兼容要求只在此处维护。切换到正式版门槛时直接填写 "0.138.0"。
    public const string Minimum="0.137.0-beta.2";
    private static readonly Regex Release=new(
        @"^[vV]?(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-(alpha|beta|rc)\.(0|[1-9]\d*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$",
        RegexOptions.CultureInvariant);
    public static string Detect(string root)
    {
        try
        {
            var exe=Path.Combine(root,"wind_input.exe");
            if(!File.Exists(exe))return "";
            // 数字版 FileVersionParts 会丢掉 beta 序号，只取资源中的完整字符串。
            var info=FileVersionInfo.GetVersionInfo(exe);
            return (string.IsNullOrWhiteSpace(info.ProductVersion)?info.FileVersion:info.ProductVersion)?.Trim()??"";
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { return ""; }
    }
    private static int[]? Parse(string? text)
    {
        var match=Release.Match(text?.Trim()??"");
        if(!match.Success)return null;
        var parts=new int[5];
        for(int i=0;i<parts.Length;i++){
            if(i==3)parts[i]=match.Groups[4].Value switch {"alpha"=>0,"beta"=>1,"rc"=>2,_=>3};
            else if(i!=4 || match.Groups[5].Success){
                if(!int.TryParse(match.Groups[i+1].Value,NumberStyles.None,CultureInfo.InvariantCulture,out parts[i]))return null;
            }
        }
        return parts;
    }
    public static bool Supports(string? installed,string minimum=Minimum)
    {
        var current=Parse(installed);
        var required=Parse(minimum);
        if(current==null||required==null)return false;
        for(int i=0;i<current.Length;i++)
            if(current[i]!=required[i])return current[i]>required[i];
        return true;
    }
    public static string Notice(string installed)=>(installed==""?"未能识别清风输入法版本。":"清风输入法 "+installed+" 不适配。")
        +"需要 "+Minimum+" 或更高版本。";
}
