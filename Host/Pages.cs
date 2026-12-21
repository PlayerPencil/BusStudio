using System.Text.Json;

record DevicePage(string Html,string Css,string Js,byte[]? Image=null)
{
    public static DevicePage Read(string folder)
    {
        string Part(string file,bool required=false){
            var f=new FileInfo(Path.Combine(folder,file));
            if(!f.Exists&&!required)return "";
            if(!f.Exists||f.Length>2097152||f.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException($"缺少 {file}、文件是链接或大于 2 MiB");
            return File.ReadAllText(f.FullName);
        }
        var html=Part("index.html",true);
        if(string.IsNullOrWhiteSpace(html))throw new InvalidDataException("index.html 为空");
        var icon=new FileInfo(Path.Combine(folder,"icon.png"));
        byte[]? image=null;
        if(icon.Exists){
            if(icon.Length>262144||icon.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException("设备图标应小于 256 KiB");
            image=File.ReadAllBytes(icon.FullName);
            if(image.Length<24||!image.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10})||
               System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(image.AsSpan(16))>1024||
               System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(image.AsSpan(20))>1024)
                throw new InvalidDataException("需使用 1024×1024 以内的 PNG 图标");
        }
        return new(html,Part("style.css"),Part("app.js"),image);
    }
    public void Write(string folder)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder,"index.html"),Html);
        File.WriteAllText(Path.Combine(folder,"style.css"),Css);
        File.WriteAllText(Path.Combine(folder,"app.js"),Js);
        var icon=Path.Combine(folder,"icon.png");
        if(Image!=null)File.WriteAllBytes(icon,Image);
        else if(File.Exists(icon))File.Delete(icon);
    }
    public static (Profile profile,DevicePage? page) Open(string path)
    {
        if(Path.GetExtension(path).Equals(".json",StringComparison.OrdinalIgnoreCase))return (Profile.Load(path),null);
        if(!Path.GetFileName(path).Equals("index.html",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请选择页面目录中的 index.html");
        var dir=Path.GetDirectoryName(Path.GetFullPath(path))!;
        return (Profile.Load(Path.Combine(dir,"device.json")),Read(dir));
    }
}

sealed partial class Studio
{
    string Cache(string id)=>Path.Combine(folder,"pages",id);
    void ImportPage(string path)
    {
        var (profile,page)=DevicePage.Open(path);
        var p=profile with{Id=smoke?(page==null?"custom-json":"custom-html"):"custom-"+Guid.NewGuid().ToString("N")};
        if(page!=null){
            page.Write(Cache(p.Id));
            File.WriteAllText(Path.Combine(Cache(p.Id),"source.txt"),Path.GetFullPath(path));
        }
        Wire.Save(Path.Combine(folder,p.Id+".json"),p);
        Register(p,DefaultConfig);
        active=devices[p.Id];active.Page=page;Init();
    }
    Task Reload(Session s)
    {
        if(!s.Profile.Id.StartsWith("custom-")||s.Page==null)return Task.CompletedTask;
        var cache=Cache(s.Profile.Id);
        var path=File.ReadAllText(Path.Combine(cache,"source.txt"));
        var (profile,page)=DevicePage.Open(path);
        if(page==null)throw new InvalidDataException("页面来源无效");
        var next=profile with{Id=s.Profile.Id};
        bool mappingChanged=JsonSerializer.Serialize(next,Wire.Json)!=JsonSerializer.Serialize(s.Profile,Wire.Json);
        if(s.Replaying)throw new IOException("请先停止回放");
        if(mappingChanged&&s.Connected&&s.Kind!="demo")
            throw new IOException("信号或轮询配置已改变，请先断开设备再重新加载");
        if(mappingChanged&&s.Recording!=null)throw new IOException("请先停止记录");
        page.Write(cache);
        Wire.Save(Path.Combine(folder,next.Id+".json"),next);
        if(mappingChanged&&!s.Replaying){
            var config=next.Connections?[0]??s.Config;
            s.Config=Expand(next,config);s.Connected=s.Kind=="demo";
            var local=Path.Combine(folder,next.Id+".local.json");
            if(!smoke)Wire.Save(local,s.Config);
        }
        s.Profile=next;s.Page=page;
        if(s==active){Init();Notice("已从源目录重新加载");}
        return Task.CompletedTask;
    }
}
