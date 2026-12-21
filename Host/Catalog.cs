using System.Text.Json;

sealed partial class Studio
{
    readonly HashSet<string> hidden=[];
    string HiddenFile=>Path.Combine(folder,"hidden.json");
    void LoadBuiltins(bool restore=false)
    {
        if(restore){
            hidden.Clear();
            if(!smoke)Wire.Save(HiddenFile,hidden);
        }else if(!smoke&&File.Exists(HiddenFile)){
            hidden.UnionWith(JsonSerializer.Deserialize<string[]>(File.ReadAllText(HiddenFile))??[]);
        }
        foreach(var file in Directory.GetFiles(Path.Combine(Root,"profiles"),"*.json").Order()){
            var p=Profile.Load(file);
            if(!devices.ContainsKey(p.Id)&&!hidden.Contains(p.Id))Register(p,DefaultConfig);
        }
    }
    bool Allowed(Profile p,string kind)=>p.Allows(kind)&&(!runtime||p.Connections!=null||
        product!.Config.Str("kind")=="demo"||product.Config.Str("kind")==kind);
    JsonElement[]? Presets(Profile p)
    {
        if(p.Connections!=null)return p.Connections;
        if(runtime&&product!.Config.Str("kind")!="demo")return [product.Config];
        return null;
    }
    static JsonElement Expand(Profile p,JsonElement cfg)
    {
        var result=DefaultConfig.EnumerateObject().ToDictionary(x=>x.Name,x=>x.Value);
        var kind=cfg.Str("kind");
        if(p.Connections!=null){
            var match=p.Connections.FirstOrDefault(x=>x.Str("kind")==kind);
            if(match.ValueKind==JsonValueKind.Undefined)throw new InvalidDataException("该设备不支持所选接口");
            foreach(var x in match.EnumerateObject())result[x.Name]=x.Value;
        }
        foreach(var x in cfg.EnumerateObject())result[x.Name]=x.Value;
        if(kind=="can"&&result["backend"].ToString()=="virtual")result["backend"]=Wire.Element("auto");
        if(p.Id.StartsWith("tool-")&&p.Connections!=null){
            var preset=p.Connections.First(c=>c.Str("kind")==kind);
            result["protocol"]=Wire.Element(preset.Str("protocol","raw"));
        }
        var value=Wire.Element(result);
        Profile.ValidateConnection(value);
        return value;
    }
    async Task Remove(string id)
    {
        if(id.StartsWith("tool-")||!devices.TryGetValue(id,out var s)||s.Opening||s.Recording!=null||s.Replaying)
            throw new IOException("请先停止记录、回放或连接操作");
        if(id.StartsWith("custom-")){
            var path=Path.Combine(folder,id+".json");
            if(File.Exists(path))File.Move(path,path+".removed",true);
        }else{
            hidden.Add(id);
            if(!smoke)Wire.Save(HiddenFile,hidden);
        }
        devices.Remove(id);
        if(active==s)active=devices.Values.FirstOrDefault()!;
        await s.DisposeAsync();
        Init(true);
    }
}
