using System;
using System.IO;
using System.Threading;

namespace Wdm.Core;

// 互斥范围是同一份偏好文件。回调只执行同步文件操作，不能跨线程释放互斥锁。
public static class PreferenceFile
{
    public static void Locked(string path,Action action,int timeout=0)
    {
        using var mutex=new Mutex(false,@"Local\WdmPreference-"+Storage.PathKey(path));
        try{if(!mutex.WaitOne(timeout))throw new IOException("另一个窗口正在保存 "+Path.GetFileName(path)+"，请稍后重试。");}
        catch(AbandonedMutexException){}
        try{action();}finally{mutex.ReleaseMutex();}
    }

    public static string? Read(string file)
    {
        try{
            using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            using var reader=new StreamReader(stream);
            return reader.ReadToEnd();
        }catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
    }

    public static void Write(string file,string text,string? backup=null)
    {
        Locked(file,()=>{
            var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(temp,text);
                if(File.Exists(file))File.Replace(temp,file,backup);
                else File.Move(temp,file);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        });
    }

    public static void Update(string file,string? before,string? after)
    {
        Locked(file,()=>{
            var current=Read(file);
            if(current==after)return;
            if(current!=before)throw new IOException("其他窗口已更改 "+Path.GetFileName(file)+"，请重新打开 WDM 后再修改。");
            if(after==null)File.Delete(file);
            else Write(file,after);
        });
    }
}
