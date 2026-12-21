using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json;

record Signal(string Name, int Offset, string Type, double Scale, string Unit);
record Profile(int Version, string Title, int Columns, Signal[] Signals)
{
    public static Profile Load(string path)
    {
        if (new FileInfo(path).Length > 65536) throw new InvalidDataException("文件超过 64 KB");
        var p = JsonSerializer.Deserialize<Profile>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web){RespectRequiredConstructorParameters=true,RespectNullableAnnotations=true});
        if (p is not { Version:1, Columns: >=1 and <=6, Signals.Length: >=1 and <=256 }
            || p.Signals.Any(s => s == null || s.Offset is <0 or >6 || s.Type is not ("u16le" or "i16le") || !double.IsFinite(s.Scale * 65536)))
            throw new InvalidDataException("请检查版本、列数、信号类型、比例及偏移");
        return p;
    }

    public double[] Decode(byte[] frame) => Signals.Select(s =>
        (s.Type=="i16le" ? (int)BinaryPrimitives.ReadInt16LittleEndian(frame.AsSpan(s.Offset))
                         : BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(s.Offset))) * s.Scale).ToArray();
}

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool bench = args.Contains("--bench");
        using var form = new Form {Text="多协议上位机 · 离线预览", Width=1080, Height=680, Opacity=bench?0:1, ShowInTaskbar=!bench};
        using var view = new WebView2 {Dock=DockStyle.Fill};
        form.Controls.Add(view);
        using var timer = new System.Windows.Forms.Timer {Interval=bench?40:100};
        form.Shown += async (_,_) =>
        {
            try
            {
                const string home="https://studio.local/index.html";
                var root=AppContext.BaseDirectory;
                var profile=Profile.Load(Path.Combine(root,"profiles","battery.json"));
                if (bench) profile=profile with { Signals=Enumerable.Repeat(profile.Signals,50).SelectMany(x=>x).ToArray() };
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BusStudio","Browser"));
                await view.EnsureCoreWebView2Async(env);
                var web=view.CoreWebView2;
                web.SetVirtualHostNameToFolderMapping("studio.local",Path.Combine(root,"web"),CoreWebView2HostResourceAccessKind.Deny);
                web.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!=home;
                web.NewWindowRequested+=(_,e)=>e.Handled=true;
                void Send(object data)=>web.PostWebMessageAsJson(JsonSerializer.Serialize(data));
                var times=new List<double>();
                var clock=new Stopwatch();
                var total=new Stopwatch();
                int count=0, skipped=0;
                web.WebMessageReceived+=(_,e)=>{
                    if(e.Source!=home)return;
                    switch(e.TryGetWebMessageAsString()){
                        case "ready": Send(profile); timer.Start(); break;
                        case "open" when !bench:
                            using(var dlg=new OpenFileDialog{Filter="设备描述|*.json",InitialDirectory=Path.Combine(root,"profiles")}){
                                if(dlg.ShowDialog(form)==DialogResult.OK){
                                    try { profile=Profile.Load(dlg.FileName); Send(profile); }
                                    catch(Exception ex){ MessageBox.Show(form,ex.Message,"描述文件加载失败"); }
                                }
                            }
                            break;
                        case "ack" when bench && clock.IsRunning:
                            clock.Stop();
                            if(count==10) total.Start();
                            if(count>10) times.Add(clock.Elapsed.TotalMilliseconds);
                            if(times.Count==200){
                                timer.Stop(); total.Stop(); times.Sort();
                                File.WriteAllText(Path.Combine(root,"bench.log"),$"200 signals x 200 batches: {200/total.Elapsed.TotalSeconds:F2} Hz, median {times[99]:F2} ms, p95 {times[189]:F2} ms, skipped {skipped}");
                                form.Close();
                            }
                            break;
                    }
                };
                timer.Tick+=(_,_)=>{
                    if(bench && clock.IsRunning){skipped++;return;}
                    if(bench) clock.Restart();
                    count++;
                    byte[] frame=[(byte)(count%100),19,(byte)(150+count%80),255,(byte)(40+count%50),1,86,0];
                    Send(new {values=profile.Decode(frame),hex=Convert.ToHexString(frame),bench});
                };
                web.Navigate(home);
            }
            catch(Exception ex){
                if(bench) File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"bench.log"),ex.ToString());
                else MessageBox.Show(ex.Message,"启动失败");
                form.Close();
            }
        };
        Application.Run(form);
    }
}