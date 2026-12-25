using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Wdm.Core;

namespace Wdm.Desktop;

public sealed partial class DictionaryWorkspace
{
    // JavaScriptSerializer 限制的是转义后的字符数。为回执和保存请求的其他字段留出空间。
    private string RecordPreview(string body)
    {
        int budget=json.MaxJsonLength-4096;
        foreach(char ch in body){
            budget-=ch switch {
                '\t' or '\r' or '\n' or '\\' or '"' => 2,
                < ' ' or '<' or '>' or '&' or '\'' or '\u0085' or '\u2028' or '\u2029' => 6,
                _=>1
            };
            if(budget<0)throw new InvalidDataException("记录正文过长，无法预览。请减少记录或分批导入。");
        }
        return body;
    }

    private async Task<string?> RecordFileAsync(Request request,Catalog snapshot)
    {
        var scope=request.scope;
        var table=snapshot.Tables.Single(t=>t.group==scope);
        if(request.op=="editRecords")return await Task.Run(()=>RecordPreview(snapshot.RecordBody(scope)));
        pickingFolder=true;
        try{
            await Task.Yield();
            if(closing||View.IsDisposed)return null;
            bool export=request.op=="exportRecords";
            using FileDialog dialog=export?new SaveFileDialog{FileName=snapshot.Scheme+"-"+table.file,DefaultExt="yaml",OverwritePrompt=false}:
                new OpenFileDialog{CheckFileExists=true};
            dialog.Title=(export?"导出":"导入")+table.name;
            dialog.Filter="清风数据文件 (*.yaml)|*.yaml|所有文件 (*.*)|*.*";
            dialog.RestoreDirectory=true;
            if(dialog.ShowDialog(View.FindForm())!=DialogResult.OK)return null;
            if(closing||catalog!=snapshot||request.revision!=revision)throw new InvalidOperationException("数据已变化，请重试。");
            var path=dialog.FileName;
            if(!export)return await Task.Run(()=>RecordPreview(snapshot.ImportFile(scope,path)));
            if(File.Exists(path))throw new IOException("请使用新文件名，避免覆盖已有数据。");
            await Task.Run(()=>snapshot.ExportRecords(scope,path));
            return Path.GetFileName(path);
        }finally{pickingFolder=false;}
    }
}
