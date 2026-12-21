using System.Text.Json;
using System.Text.RegularExpressions;

record Product(string ProductId,string Name,Profile Profile,JsonElement Config,string ProfileVersion="1.0.0")
{
    public static Product? Read(string root)
    {
        var path=Path.Combine(root,"runtime.json");
        if(!File.Exists(path)&&File.Exists(Path.Combine(root,"studio.mode")))return null;
        if(!File.Exists(path))throw new InvalidDataException("缺少产品清单，请恢复程序目录。");
        var item=JsonSerializer.Deserialize<Product>(File.ReadAllText(path),Wire.Json)??throw new InvalidDataException("产品清单损坏");
        if(!Regex.IsMatch(item.ProductId,@"^[a-zA-Z0-9_-]{1,64}$")||item.ProductId.Equals("BusStudio",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("产品 ID 无效");
        return item with{Profile=Profile.Parse(JsonSerializer.Serialize(item.Profile,Wire.Json),"device")};
    }

    public static string Export(string root,string parent,string name,Profile profile,JsonElement config,DevicePage? page=null)
    {
        name=name.Trim();
        if(name.Length is 0 or >60||name.EndsWith('.')||name.IndexOfAny(Path.GetInvalidFileNameChars())!=-1||
            Regex.IsMatch(name,@"^(CON|AUX|PRN|NUL|COM\d|LPT\d)(\.|$)",RegexOptions.IgnoreCase))
            throw new IOException("请填写有效的软件名称");
        if(!File.Exists(Path.Combine(root,"coreclr.dll")))throw new IOException("请使用自包含发行版导出。在源码目录执行 ./build.ps1 生成。");
        var target=Path.Combine(parent,name);
        if(Directory.Exists(target)||File.Exists(target))throw new IOException("同名目录已存在。请选择其他目录或名称。");
        var id="device-"+Guid.NewGuid().ToString("N");
        string tmp=Path.Combine(parent,"."+id);
        Directory.CreateDirectory(tmp);
        try{
            foreach(var f in Directory.GetFiles(root)){
                string file=Path.GetFileName(f);
                if(Path.GetExtension(f).ToLowerInvariant() is ".dll" or ".dat" ||file is "BusStudio.deps.json" or "BusStudio.runtimeconfig.json" or "BusStudio.exe" or "WebView2.LICENSE.txt" or "THIRD-PARTY.txt")
                    File.Copy(f,Path.Combine(tmp,file=="BusStudio.exe"?name+".exe":file));
            }
            foreach(var dir in new[]{"web","runtimes","zh-Hans"}){
                string folder=Path.Combine(root,dir);
                if(!Directory.Exists(folder))continue;
                foreach(string file in Directory.EnumerateFiles(folder,"*",new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint})){
                    var dest=Path.Combine(tmp,Path.GetRelativePath(root,file));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.Copy(file,dest);
                }
            }
            page?.Write(Path.Combine(tmp,"device"));
            Wire.Save(Path.Combine(tmp,"runtime.json"),new Product(id,name,profile,config));
            if(!File.Exists(Path.Combine(tmp,name+".exe"))||Read(tmp)==null)throw new IOException("导出校验失败");
            Directory.Move(tmp,target);
            return Path.Combine(target,name+".exe");
        }catch{if(Directory.Exists(tmp))Directory.Delete(tmp,true);throw;}
    }
}
