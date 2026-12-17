// Build 36786 / Windows x64 / .NET Framework 4.8
using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32;

public class Edit {
    public long at {get;set;}
    public int remove {get;set;}
    public string kind {get;set;}
    public string data {get;set;}
}
public class Bundle {
    public string name {get;set;}
    public long before {get;set;}
    public long after {get;set;}
    public string original {get;set;}
    public string patched {get;set;}
    public Edit[] ops {get;set;}
}
public static class Patch {
    static JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 4000000 };
    static Dictionary<string,string> strings;
    static string home = AppDomain.CurrentDomain.BaseDirectory;
    const string data = "NoRestForTheWicked_Data";
    const string sub = @"StreamingAssets\aa\StandaloneWindows64";
    public static T Load<T>(string file) { return json.Deserialize<T>(File.ReadAllText(file, Encoding.UTF8)); }
    public static Bundle[] ReadPlan() {
        strings = Load<Dictionary<string,string>>(Path.Combine(home,"strings.json"));
        Bundle[] files=Load<Bundle[]>(Path.Combine(home,"layout.json"));
        Require(files.Length==9 && strings.Count==1463,"补丁数据不完整。");
        foreach(Bundle item in files)
            Require(Regex.IsMatch(item.name,@"^[a-zA-Z0-9_]+\.bundle$"),"资源文件名不正确。");
        return files;
    }
    static void Require(bool ok,string reason) { if(!ok) throw new IOException(reason); }
    static void Guard() {
        Require(Process.GetProcessesByName("NoRestForTheWicked").Length==0,"请先退出游戏。");
    }
    static string Locate(string given) {
        var folders=new List<string>();
        if(!String.IsNullOrEmpty(given)) folders.Add(given);
        else {
            folders.Add(home);
            var steam=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string;
            if(steam!=null) {
                var libraries=new List<string>{steam};
                var vdf=Path.Combine(steam,@"steamapps\libraryfolders.vdf");
                if(File.Exists(vdf))
                    foreach(Match m in Regex.Matches(File.ReadAllText(vdf),"\"path\"\\s+\"([^\"]+)\""))
                        libraries.Add(m.Groups[1].Value.Replace(@"\\",@"\"));
                foreach(string lib in libraries)
                    folders.Add(Path.Combine(lib,@"steamapps\common\No Rest for the Wicked Playtest"));
            }
        }
        foreach(string folder in folders) {
            var root=Path.GetFullPath(folder);
            if(File.Exists(Path.Combine(root,data,@"StreamingAssets\build_version.json"))) return root;
        }
        if(String.IsNullOrEmpty(given)){
            Console.WriteLine("请从 Steam 浏览本地文件，粘贴 Playtest 游戏目录后回车。");
            var input=Console.ReadLine();
            if(!String.IsNullOrWhiteSpace(input)) return Locate(input.Trim().Trim('"'));
        }
        throw new IOException("找不到测试版安装目录。");
    }
    static byte[] Read(Stream f,int n) {
        var a=new byte[n];int i=0;
        while(i<n) { int got=f.Read(a,i,n-i); if(got==0)throw new EndOfStreamException();i+=got; }
        return a;
    }
    // Each index is an array of 24-byte Unity records. Apply only 32-bit relative changes.
    static byte[] Index(byte[] input, string packed,bool undo) {
        using(var gz=new GZipStream(new MemoryStream(Convert.FromBase64String(packed)), CompressionMode.Decompress)){
            var diff=Read(gz,input.Length);
            Require(input.Length%24==0 && gz.ReadByte()==-1,"索引长度错误。");
            for(int i=0;i<input.Length;i+=4){
                uint x=BitConverter.ToUInt32(diff,i);
                if(x==0)continue;
                Require(i%24>=8 && i%24<=16,"索引超出范围。");
                uint y=BitConverter.ToUInt32(input,i);
                uint z=unchecked(undo ? y-x : y+x);
                for(int j=0;j<4;j++) input[i+j]=(byte)(z>>(8*j));
            }
            return input;
        }
    }
    static byte[] Encode(string s) {
        var a=Encoding.UTF8.GetBytes(s);
        var ret=new byte[4+(a.Length+3)/4*4];
        Buffer.BlockCopy(BitConverter.GetBytes(a.Length),0,ret,0,4);
        Buffer.BlockCopy(a,0,ret,4,a.Length);
        return ret;
    }
    static string Digest(HashAlgorithm h) {
        h.TransformFinalBlock(new byte[0],0,0);
        return BitConverter.ToString(h.Hash).Replace("-","").ToLowerInvariant();
    }
    static void Feed(HashAlgorithm h,byte[] buf,int n) {
        if(n>0)h.TransformBlock(buf,0,n,null,0);
    }
    public static string Generate(Bundle plan,string src,string dest,string backup,bool undo) {
        Edit[] ops=undo ? Load<Edit[]>(backup) : plan.ops;
        var reverse=new List<Edit>();
        var buf=new byte[4*1024*1024];
        using(var f=new FileStream(src, FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan))
        using(var w=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536))
        using(var h=new SHA256Cng())
        using(var g=new SHA256Cng()){
            int percent=0;
            for(int i=0;i<=ops.Length;i++) {
                long stop=i==ops.Length ? f.Length : ops[i].at;
                Require(stop>=f.Position && stop<=f.Length,"偏移位置错误。");
                while(f.Position<stop) {
                    int n=f.Read(buf,0,(int)Math.Min(buf.Length,stop-f.Position));
                    Require(n>0,"读取文件失败。");
                    Feed(h,buf,n);Feed(g,buf,n);w.Write(buf,0,n);
                    if(f.Position*100/f.Length>=percent+20) {
                        percent+=20;Console.Write("  {0}%",percent);
                    }
                }
                if(i==ops.Length)break;
                var op=ops[i];
                var a=Read(f,op.remove);
                Feed(h,a,a.Length);
                bool table=op.kind=="offsets";
                byte[] b;
                if(table)b=Index(a,op.data,undo);
                else if(op.kind=="zh" && !undo)b=Encode(strings[op.data]);
                else if(op.kind=="bytes")b=Convert.FromBase64String(op.data);
                else throw new IOException("无效的操作。");
                if(!undo)reverse.Add(new Edit {at=w.Position,remove=b.Length,kind=table?"offsets":"bytes",
                    data=table ? op.data : Convert.ToBase64String(a)});
                Feed(g,b,b.Length);w.Write(b,0,b.Length);
            }
            Console.WriteLine();
            Require(Digest(h)==(undo?plan.patched:plan.original),"源文件不匹配。请检查版本、其他模组或 Steam 更新。");
            Require(Digest(g)==(undo?plan.original:plan.patched) && w.Length==(undo?plan.before:plan.after),"生成文件校验失败。");
            w.Flush(true);
        }
        return json.Serialize(reverse);
    }
    static void Change(Bundle r,string path,string backup,bool undo) {
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        DateTime t=File.GetLastWriteTimeUtc(path);
        try {
            string original=Generate(r,path,tmp,backup,undo);
            if(!undo) {
                if(File.Exists(backup))Require(File.ReadAllText(backup)==original,"已存在其他版本的备份。");
                else {
                    var partial=backup+"."+Guid.NewGuid().ToString("N");
                    File.WriteAllText(partial,original);
                    File.Move(partial,backup);
                }
            }
            Guard();
            Require(File.GetLastWriteTimeUtc(path)==t,"处理期间游戏文件已更新。");
            File.Replace(tmp,path,null);
        } finally {if(File.Exists(tmp))File.Delete(tmp);}
    }
    public static int Main(string[] args) {
        try {
            Console.OutputEncoding=Encoding.UTF8;
            Console.WriteLine("恶意不息  |  1.0 Beta 民间简中补丁  |  Build 36786");
            Require(args.Length>0 && (args[0]=="install"||args[0]=="restore"||args[0]=="check"),"请用安装或还原脚本启动。");
            bool undo=args[0]=="restore";
            var root=Locate(args.Length>1?args[1]:null);
            var stream=Path.Combine(root,data,"StreamingAssets");
            Require(Regex.IsMatch(File.ReadAllText(Path.Combine(stream,"build_version.json")),"\"BuildID\"\\s*:\\s*36786\\s*[,}]"),"仅支持 Playtest 36786，未修改文件。");
            string dir=Path.Combine(root,data,sub);
            string back=Path.Combine(root,"NRFTW-zh-backup-36786");
            var files=ReadPlan();
            var todo=new List<Bundle>();
            Console.WriteLine(root);
            foreach(var r in files) {
                long n=new FileInfo(Path.Combine(dir,r.name)).Length;
                Require(n==r.before||n==r.after,"资源大小不符，已停止。");
                if(n==(undo?r.after:r.before)){
                    Require(!undo||File.Exists(Path.Combine(back,r.name+".json")),"缺少本机还原数据，请使用 Steam 验证文件完整性。");
                    todo.Add(r);
                }
            }
            Console.WriteLine("按文件大小判断，已汉化 {0}/9 个资源包。",undo?todo.Count:9-todo.Count);
            if(args[0]=="check" || todo.Count==0)return 0;
            Guard();
            Require(new DriveInfo(Path.GetPathRoot(dir)).AvailableFreeSpace>=26000000000L,"请在游戏盘保留至少 26 GB 可用空间。");
            Console.WriteLine("{0}，将处理 {1} 个文件。确认目录正确后按 Y 回车，其他输入退出。",undo?"还原原版":"安装汉化",todo.Count);
            if(!String.Equals(Console.ReadLine(),"Y",StringComparison.OrdinalIgnoreCase))return 1;
            Directory.CreateDirectory(back);
            int index=0;
            foreach(var r in todo){
                Guard();
                Console.WriteLine("[{0}/{1}] {2}",++index,todo.Count,r.name);
                Change(r,Path.Combine(dir,r.name),Path.Combine(back,r.name+".json"),undo);
            }
            Console.WriteLine(undo?"已还原原版。":"汉化完成。请在 Steam 启动 Playtest，语言选择简体中文。");
            return 0;
        } catch(Exception e) {
            Console.Error.WriteLine("已停止。"+e.Message);
            Console.Error.WriteLine("若已有部分文件完成，排除问题后可重试，或运行还原原版。");
            return 1;
        }
    }
}
