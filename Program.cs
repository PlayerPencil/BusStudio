using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.IO.Ports;
using System.Diagnostics;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        try{
            if(args.Contains("--self-test"))return Checks.Run();
            if(args.Length==2&&args[0]=="--check-profile"){
                var (p,_)=DevicePage.Open(args[1]);
                Console.WriteLine(JsonSerializer.Serialize(new{p.Title,values=p.DemoHex==null?null:p.Decode(Convert.FromHexString(p.DemoHex))},Wire.Json));
                return 0;
            }
            var preview=args.Length==2&&args[0]=="--preview-profile"?args[1]:null;
            using var studio=new Studio(args.Contains("--smoke")||preview!=null,preview);
            Application.Run(studio);
            return Environment.ExitCode;
        }catch(Exception e){
            if(args.Any(x=>x is "--self-test" or "--smoke" or "--preview-profile" or "--check-profile"))Console.Error.WriteLine(e);
            else MessageBox.Show(e.Message,"BusStudio 启动失败");
            return 1;
        }
    }
}

sealed partial class Studio : Form
{
    internal static readonly string Root=AppContext.BaseDirectory;
    const string Address="https://studio.local/index.html";
    static readonly string VersionText=typeof(Studio).Assembly.GetName().Version!.ToString(3);
    readonly Product? product=Product.Read(Root);
    readonly string folder;
    readonly WebView2 view=new(){Dock=DockStyle.Fill};
    readonly System.Windows.Forms.Timer pulse=new(){Interval=50};
    readonly Dictionary<string,Session> devices=[];
    Session active=null!;
    bool runtime=>product!=null;
    bool closing,finished,smoke;
    int ticks;
    internal static JsonElement DefaultConfig=>Wire.Element(new{kind="demo",host="127.0.0.1",port=502,localPort=0,localIp="0.0.0.0",serialPort="COM1",baud=115200,parity="None",dataBits=8,stopBits=1,protocol="raw",backend="auto",channel=0,bitrate=500000});

    readonly bool previewMode;
    JsonElement? previewFrames;
    public Studio(bool test,string? preview)
    {
        smoke=test;
        folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BusStudio",smoke?"AutomatedChecks":product?.ProductId??"BusStudio");
        Directory.CreateDirectory(folder);
        Text=product?.Name??"BusStudio";
        Icon=Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.None;
        MaximumSize=Size.Empty;
        MinimumSize=new(880,580);
        var area=Screen.PrimaryScreen!.WorkingArea;
        Size=new(Math.Min(area.Width,1760),Math.Min(area.Height,1080));
        if(smoke){Opacity=0;ShowInTaskbar=false;}
        Padding=new(4);
        Controls.Add(view);
        previewMode=preview!=null;
        if(product!=null)Register(product.Profile,product.Config);
        else if(preview!=null){
            var (mapping,page)=DevicePage.Open(preview);
            var fixtures=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(preview))!,"preview.json");
            if(mapping.Sdk!=null&&File.Exists(fixtures)){
                if(new FileInfo(fixtures).Length>524288)throw new InvalidDataException("预览数据过大");
                previewFrames=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(fixtures));
                if(previewFrames.Value.GetArrayLength()>2048)throw new InvalidDataException("预览帧超过 2048 条");
            }
            Register(mapping,DefaultConfig);
            devices[mapping.Id].Page=page;
        }
        else{
            LoadBuiltins();
            RegisterInstruments();
            if(!smoke)foreach(var file in Directory.GetFiles(folder,"custom-*.json")){
                try{
                    if(file.EndsWith(".local.json"))continue;
                    var p=Profile.Load(file);
                    if(!p.Id.StartsWith("custom-"))continue;
                    Register(p,DefaultConfig);
                    if(File.Exists(Path.Combine(Cache(p.Id),"index.html")))devices[p.Id].Page=DevicePage.Read(Cache(p.Id));
                }catch(Exception e){Trace.WriteLine(e);}
            }
        }
        active=devices.GetValueOrDefault("battery")??devices.Values.FirstOrDefault()!;
        if(runtime&&Directory.Exists(Path.Combine(Root,"device")))active.Page=DevicePage.Read(Path.Combine(Root,"device"));
        pulse.Tick+=Tick;
        Shown+=Boot;
        FormClosing+=async (_,e)=>{
            if(finished)return;
            e.Cancel=true;
            if(closing)return;
            closing=true;pulse.Stop();
            foreach(var d in devices.Values)try{await d.DisposeAsync();}catch(Exception ex){if(!smoke)MessageBox.Show(ex.Message);}
            finished=true;BeginInvoke(Close);
        };
    }
    void Register(Profile p,JsonElement cfg)
    {
        if(!runtime&&p.Connections!=null)cfg=p.Connections[0];
        var file=Path.Combine(folder,p.Id+".local.json");
        if(!smoke&&File.Exists(file)){
            try{var c=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(file));if(c.Str("kind")!=""&&Allowed(p,c.Str("kind")))cfg=Expand(p,c);}catch(Exception e) when(e is JsonException or InvalidDataException or FormatException or OverflowException){Trace.WriteLine(e);}
        }
        cfg=Expand(p,cfg);
        devices[p.Id]=new(p,cfg){Connected=cfg.Str("kind")=="demo"};
    }
    async void Boot(object? sender,EventArgs args)
    {
        try{
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(folder,"Browser"));
            await view.EnsureCoreWebView2Async(env);
            var web=view.CoreWebView2;
            web.Settings.AreDefaultContextMenusEnabled=false;
            web.Settings.AreDevToolsEnabled=!runtime;
            web.Settings.AreBrowserAcceleratorKeysEnabled=false;
            web.SetVirtualHostNameToFolderMapping("studio.local",Path.Combine(Root,"web"),CoreWebView2HostResourceAccessKind.Deny);
            web.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!=Address;
            web.FrameCreated+=(_,e)=>e.Frame.NavigationStarting+=(_,n)=>n.Cancel=n.Uri is not ("about:srcdoc" or "about:blank");
            web.NewWindowRequested+=(_,e)=>e.Handled=true;
            web.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            web.WebMessageReceived+=(_,e)=>{
                if(e.Source!=Address||closing)return;
                var raw=e.WebMessageAsJson;
                BeginInvoke(async ()=>{
                    try{if(!closing)await Dispatch(JsonSerializer.Deserialize<JsonElement>(raw));}
                    catch(OperationCanceledException){}
                    catch(Exception ex){Notice(ex.Message);Status(ex.Message);}
                });
            };
            web.Navigate(Address);
            if(smoke)await Smoke(web);
        }catch(Exception e){
            Environment.ExitCode=1;
            if(smoke)Console.Error.WriteLine(e);else MessageBox.Show(e.Message,"界面加载失败");
            Close();
        }
    }
    void Post(object value)
    {
        if(!closing&&view.CoreWebView2!=null)view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(value,Wire.Json));
    }
    void Notice(string message)=>Post(new{type="notice",message});
    void Status(string message)=>Post(new{type="status",message,config=active?.Config,connected=active?.Connected??false,recording=active?.Recording!=null});
    object Catalog()=>devices.Values.Select(s=>new{s.Profile.Id,s.Profile.Title,s.Profile.Icon,image=s.Page?.Image,connected=s.Connected,kind=s.Kind,recording=s.Recording!=null,
            count=s.Profile.Signals.Length,interfaces=s.Profile.Connections?.Select(c=>c.Str("kind"))});
    void Init(bool home=false)
    {
        Post(new{type="init",home=(home||active==null)&&!runtime&&!previewMode,canRestore=hidden.Count>0,
            profile=active?.Profile,page=active?.Page,profiles=Catalog(),sdkToken=active?.Scope?.Token,previewMode,previewFrames,runtime,productName=Text,version=VersionText,config=active?.Config,
            presets=active==null?null:Presets(active.Profile),ports=CanDiscovery.SerialChoices(),recording=active?.Recording!=null,connected=active?.Connected??false});
        pulse.Start();
    }
    void Tick(object? sender,EventArgs args)
    {
        ticks++;
        foreach(var s in devices.Values){
            if(s.Connected&&s.Kind=="demo"&&!s.Replaying&&ticks%2==0)s.TickDemo();
            if(s.Scope is {} scope){
                if(!s.Connected){
                    s.Scope=null;
                    Post(new{type="sdkEnd",id=s.Profile.Id,token=scope.Token});
                }else{
                    var batch=new List<Frame>();
                    int size=0;
                    while(batch.Count<512&&size<262144&&s.Frames.Reader.TryRead(out var item)){
                        batch.Add(item);size+=item.Hex.Length;
                    }
                    Post(new{type="sdkTick",id=s.Profile.Id,token=scope.Token,frames=batch});
                    if(s==active&&batch.Count>0)Post(new{type="frames",frames=batch});
                }
            }
            if(s!=active){
                if(Interlocked.Exchange(ref s.Message,null)!=null)Post(new{type="catalog",profiles=Catalog()});
                if(s.Scope==null)for(int n=0;n<2048&&s.Frames.Reader.TryRead(out _);n++){}
                continue;
            }

            if(ticks%5==0&&s.Profile.Id.StartsWith("tool-"))Post(s.InstrumentState());
            if(Interlocked.Exchange(ref s.Latest,null) is {} data)Post(data);
            if(Interlocked.Exchange(ref s.CanReply,null) is {} response)Post(new{type="modbus",hex=response});
            if(Interlocked.Exchange(ref s.Mapped,null) is {} vals)Post(new{type="mapped",values=vals});
            var frames=new List<Frame>();
            int payload=0;
            while(s.Scope==null&&frames.Count<512&&payload<262144&&s.Frames.Reader.TryRead(out var f)){frames.Add(f);payload+=f.Hex.Length;}
            if(frames.Count>0)Post(new{type="frames",frames});
            if(Interlocked.Exchange(ref s.Message,null) is {} msg)Status(msg);
            if(ticks%20==0&&Interlocked.Exchange(ref s.Dropped,0) is >0 and var lost)Status($"界面队列跳过 {lost} 条报文");
        }
    }
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern nint SendMessage(nint h,int m,nint w,nint l);
    void Window(string action)
    {
        switch(action){
            case "close":Close();break;
            case "drag":ReleaseCapture();SendMessage(Handle,0xA1,2,0);break;
            case "min":WindowState=FormWindowState.Minimized;break;
            case "max":MaximizedBounds=Screen.FromControl(this).WorkingArea;WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;break;
        }
    }
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if(m.Msg!=0x84||WindowState!=FormWindowState.Normal||m.Result!=1)return;
        var p=PointToClient(Cursor.Position);
        bool l=p.X<4,r=p.X>=Width-4,t=p.Y<4,b=p.Y>=Height-4;
        m.Result=t?(l?13:r?14:12):b?(l?16:r?17:15):l?10:r?11:1;
    }
}
