using System;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;
using Wdm.Core;

namespace Wdm.Desktop;

public sealed partial class DictionaryWorkspace
{
    private string? templateSnapshot;
    private bool templateWritable;

    private void LoadTemplates()
    {
        try{
            string path=ProfileFormat.TemplatePath(profile);
            if(File.Exists(path)&&new FileInfo(path).Length>8*1024*1024)
                throw new InvalidDataException("模板文件过大。");
            templateSnapshot=PreferenceFile.Read(path);
            if(templateSnapshot=="")throw new InvalidDataException("模板文件为空。");
            if(templateSnapshot?.Length>1024*1024)throw new InvalidDataException("模板文件过大。");
            templateWritable=true;
            PostJson(new {templateData=templateSnapshot??""});
        }catch(Exception ex){
            templateWritable=false;
            PostJson(new {templateError=ex.Message});
        }
    }

    private async Task TemplateRequest(int id,Request request)
    {
        if(id==0)return;
        try{
            if(request.op=="templates"){
                if(!templateWritable)throw new IOException("无法读取原有模板，已停止写入。");
                if(request.options.Length>1024*1024)throw new IOException("模板总长度超过限制，请缩短模板内容。");
                PreferenceFile.Update(ProfileFormat.TemplatePath(profile),templateSnapshot,request.options);
                templateSnapshot=request.options;
                PostJson(new {id,data=true});
                return;
            }
            if(request.op=="templateDocs"){
                // 只打开固定的官方文档，不使用模板或短语提供的网址。
#if !UI_TEST
                string page=request.scope=="phrases"?"settings/dict/phrases":"guides/command-bar";
                Process.Start(new ProcessStartInfo("https://windinput.com/docs/"+page){UseShellExecute=true})?.Dispose();
#endif
                PostJson(new {id,data=true});
                return;
            }
            string path="";
            if(request.scope=="folder")path=await PickFolder("选择目录","",false);
            else if(!pickingFolder){
                pickingFolder=true;
                try{
                    await Task.Yield();
                    if(closing||View.IsDisposed)return;
                    using var picker=new OpenFileDialog{CheckFileExists=true,RestoreDirectory=true,Title="选择文件"};
                    if(picker.ShowDialog(View.FindForm())==DialogResult.OK)path=picker.FileName;
                }finally{pickingFolder=false;}
            }
            if(!closing)PostJson(new {id,data=path});
        }catch(Exception ex){PostJson(new {id,error=ex.Message});}
    }
}
