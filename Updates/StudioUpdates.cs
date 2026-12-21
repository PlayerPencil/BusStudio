using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

public static class StudioUpdates
{
    private static readonly HttpClient Web = new();
    internal record Release(string ProductId,string Kind,string Version,string MinEngine,string Sha256);
    private static bool busy;

    public static async Task ShowAsync(Form owner,string productId,string version,bool runtime,string home)
    {
        if (busy) { MessageBox.Show(owner,"已有更新任务正在进行"); return; }
        busy=true;
        try
        {
            var path=Path.Combine(AppContext.BaseDirectory,"runtime.json");
            string current=runtime?ReadProduct(path,productId)["profileVersion"]?.ToString()??"0.0.0":version;
            if(runtime && File.Exists(path+".previous"))
            {
                var restore=MessageBox.Show(owner,"要恢复上个模板吗？选择“否”继续检查更新。","模板版本 "+current,MessageBoxButtons.YesNoCancel);
                if(restore==DialogResult.Cancel)return;
                if(restore==DialogResult.Yes)
                {
                    var old=ReadProduct(path+".previous",productId);
                    InstallProfile(path,productId,old["profile"]!.ToJsonString(),old["profileVersion"]?.ToString()??"0.0.0");
                    MessageBox.Show(owner,"已恢复模板，请重新启动。");
                    return;
                }
            }
            var trustPath=Path.Combine(AppContext.BaseDirectory,"update-trust.json");
            if(!File.Exists(trustPath))throw new InvalidDataException("尚未配置可信发布者。请由产品发布者在安装目录部署 update-trust.json（公钥及 GitHub 仓库名）。");
            var trust=JsonNode.Parse(File.ReadAllText(trustPath))!;
            var repo=trust["repository"]?.ToString()??"";
            var source=MessageBox.Show(owner,$"产品 {productId}  当前版本 {current}\n是：检查 GitHub 发布 {repo}\n否：打开本地更新清单","软件更新",MessageBoxButtons.YesNoCancel);
            if(source==DialogResult.Cancel)return;
            string? local=null;
            if(source==DialogResult.No)
            {
                using var dlg=new OpenFileDialog {Filter="更新清单|release.json"};
                if(dlg.ShowDialog(owner)!=DialogResult.OK)return;
                local=Path.GetDirectoryName(dlg.FileName)!;
            }
            else if(!Regex.IsMatch(repo,@"\A[A-Za-z0-9_-]+/[A-Za-z0-9_-][A-Za-z0-9._-]*\z")) throw new InvalidDataException("请输入 owner/repository 格式的仓库名");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(5));
            async Task<byte[]> Read(string name,int max)
            {
                await using Stream input=local!=null?File.OpenRead(Path.Combine(local,name)):
                    await Web.GetStreamAsync($"https://github.com/{repo}/releases/latest/download/{name}",timeout.Token);
                using var output=new MemoryStream();
                var block=new byte[65536];
                int n;
                while((n=await input.ReadAsync(block,timeout.Token))>0)
                {
                    if(output.Length+n>max)throw new InvalidDataException("更新文件过大");
                    output.Write(block,0,n);
                }
                return output.ToArray();
            }
            var item=Verify(await Read("release.json",16384),await Read("release.sig",512),trust["publicKey"]!.ToString(),productId,runtime,version);
            if(Version.Parse(item.Version)<=Version.Parse(current)){MessageBox.Show(owner,"当前版本已是最新版本。");return;}
            if(MessageBox.Show(owner,$"已验证发布者。是否更新至 {item.Version}？\n"+(runtime?"替换当前设备模板，重启生效。":"新版独立安装，保留原版本。"),"确认更新",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
            var bytes=await Read(runtime?"profile.json":"studio.bus",runtime?524288:268435456);
            if(!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)),item.Sha256,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("发布文件与清单不符，拒绝安装");
            if(runtime)
            {
                InstallProfile(path,productId,System.Text.Encoding.UTF8.GetString(bytes),item.Version);
                MessageBox.Show(owner,"模板已更新，请重新启动。可从更新菜单恢复上个模板。");
            }
            else
            {
                var dir=await Task.Run(()=>InstallStudio(home,item.Version,bytes,trustPath));
                MessageBox.Show(owner,"新版已独立安装至\n"+dir+"\n结束当前工作后退出并打开新版 BusStudio.exe。如需回退，请启动原程序。");
                Process.Start(new ProcessStartInfo(dir){UseShellExecute=true});
            }
        }
        catch(Exception ex){MessageBox.Show(owner,ex.Message,"更新提示",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        finally{busy=false;}
    }

    internal static Release Verify(byte[] data,byte[] signature,string key,string product,bool runtime,string version)
    {
        using var ec=ECDsa.Create();
        ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key),out _);
        if(!ec.VerifyData(data,signature,HashAlgorithmName.SHA256))throw new InvalidDataException("更新清单签名无效");
        var item=JsonSerializer.Deserialize<Release>(data,Wire.Json)!;
        if(item.ProductId!=product || item.Kind!=(runtime?"profile":"studio") || !Regex.IsMatch(item.Version,@"\A\d+\.\d+\.\d+\z") || Version.Parse(item.MinEngine)>Version.Parse(version))
            throw new InvalidDataException("产品、运行模式或版本不兼容");
        return item;
    }

    private static JsonObject ReadProduct(string path,string product)
    {
        var obj=JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        if(obj["productId"]?.ToString()!=product)throw new InvalidDataException("产品不匹配");
        return obj;
    }

    internal static void InstallProfile(string path,string product,string text,string version)
    {
        var obj=ReadProduct(path,product);
        var old=Profile.Parse(obj["profile"]!.ToJsonString(),product);
        var next=Profile.Parse(text,old.Id);
        if(old.Id!=next.Id)throw new InvalidDataException("模板 ID 不一致");
        obj["profile"]=JsonSerializer.SerializeToNode(next,Wire.Json);
        obj["profileVersion"]=version;
        string tmp=path+"."+Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(tmp,obj.ToJsonString(Wire.Json));
            File.Replace(tmp,path,path+".previous");
        }
        finally{if(File.Exists(tmp))File.Delete(tmp);}
    }

    internal static string InstallStudio(string home,string version,byte[] bytes,string trustPath)
    {
        string parent=Path.GetFullPath(Path.Combine(home,"versions"));
        string target=Path.Combine(parent,Version.Parse(version).ToString());
        if(Directory.Exists(target))throw new IOException("该版本已安装于 "+target);
        string stage=Path.Combine(parent,"pending-"+Guid.NewGuid().ToString("N"));
        using var archive=new ZipArchive(new MemoryStream(bytes),ZipArchiveMode.Read);
        long budget=768L*1024*1024;
        if(archive.Entries.Count>10000)throw new InvalidDataException("文件过多");
        foreach(var entry in archive.Entries)
        {
            var parts=entry.FullName.Replace('\\','/').TrimEnd('/').Split('/');
            if(parts.Any(p=>p is "" or "." or ".." || p.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || p.EndsWith('.') || p.EndsWith(' ')) ||
                entry.Length>budget)throw new InvalidDataException("更新文件大小或路径无效");
            budget-=entry.Length;
        }
        foreach(string file in new[]{"BusStudio.exe","BusStudio.dll","studio.mode","web/index.html"})
            if(archive.GetEntry(file)==null)throw new InvalidDataException("缺少发布文件 "+file);
        Directory.CreateDirectory(stage);
        try
        {
            archive.ExtractToDirectory(stage);
            if(File.Exists(Path.Combine(stage,"runtime.json")))throw new InvalidDataException("不允许混用专版和工作台");
            File.Copy(trustPath,Path.Combine(stage,"update-trust.json"),false);
            Directory.Move(stage,target);
            return target;
        }
        finally
        {
            if(Directory.Exists(stage)&&Path.GetDirectoryName(stage)==parent&&Path.GetFileName(stage).StartsWith("pending-"))
                Directory.Delete(stage,true);
        }
    }
}
