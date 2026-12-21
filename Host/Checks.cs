using Microsoft.Web.WebView2.Core;
using System.Text.Json;
using System.Diagnostics;

static class Checks
{
    public static int Run()
    {
        var root=Studio.Root;
        var product=Product.Read(root);
        var p=product?.Profile??Profile.Load(Path.Combine(root,"profiles","battery.json"));
        if(product==null){
            if(p.Decode([0,19,150,255,40,1,86,0]) is not [48.64, -10.6 or -10.600000000000001,29.6,86])throw new Exception("解码失败");
            if(Profile.Load(Path.Combine(root,"examples","environment.json")).Decode([0,253,2,105])[0]!=25.3)throw new Exception("环境示例解码失败");
            var serialOnly=p with{Connections=[Wire.Element(new{kind="serial",serialPort="COM7",baud=57600})]};
            if(serialOnly.Allows("can")||!serialOnly.Allows("serial"))throw new Exception("串口白名单失败");
            if(p.Decode([0])[0]!=null)throw new Exception("短帧");
            foreach(var file in Directory.GetFiles(Path.Combine(root,"profiles"),"*.json"))Profile.Load(file);
            if(new Signal("test",0,"u16be",1,"").Decode([0x12,0x34])!=4660)throw new Exception("字节序");
            var src=JsonSerializer.Serialize(p with {Signals=[p.Signals[0],p.Signals[0]]},Wire.Json);
            try{Profile.Parse(src,"test");throw new Exception("重复信号未拒绝");}catch(InvalidDataException){}
            RunBus(p).GetAwaiter().GetResult();
            RunTerminal().GetAwaiter().GetResult();
            CheckInfy().GetAwaiter().GetResult();
            var parent=Environment.GetEnvironmentVariable("BUSSTUDIO_TEST_EXPORT");
            if(!string.IsNullOrEmpty(parent)){
                Product.Export(root,parent,"电池监控",p,Studio.DefaultConfig);
                var (climate,page)=DevicePage.Open(Path.Combine(root,"examples","climate","index.html"));
                Product.Export(root,parent,"环境监控",climate,Studio.DefaultConfig,page);
            }
        }
        if(!File.Exists(Path.Combine(root,"web","studio","app.js")))throw new FileNotFoundException("前端缺失");
        return 0;
    }
    public static async Task InfyFixture(Session s){
        await s.Open(Wire.Element(new{kind="can",backend="virtual",bitrate=125000,channel=55,protocol="raw"}));
        var bus=s.Infy!;
        bus.Start();
        for(uint i=0;i<3;i++){
            await s.Can!.SendAsync(0x0284F000+i,[0,0,2,0,(byte)(22+i),0,64,0],s.Life.Token);
            await s.Can.SendAsync(0x0289F000+i,InfyBus.Encode(i==0?749500:750000,15000),s.Life.Token);
            await s.Can.SendAsync(0x028AF000+i,Convert.FromHexString("02EE0064010005DC"),s.Life.Token);
            await s.Can.SendAsync(0x028CF000+i,Convert.FromHexString("1D4C00C800000000"),s.Life.Token);
        }
        for(int i=0;i<100&&bus.Snapshot().GetProperty("modules").GetArrayLength()<3;i++)await Task.Delay(15);
    }
    static async Task CheckInfy(){
        var p=Profile.Load(Path.Combine(Studio.Root,"examples","infypower-v108","device.json"));
        await using var s=new Session(p,Studio.DefaultConfig);
        await InfyFixture(s);
        var bus=s.Infy!;
        for(int i=0;i<120&&bus.Snapshot().GetProperty("scanning").GetBoolean();i++)await Task.Delay(60);
        var nodes=bus.Snapshot().GetProperty("modules");
        if(nodes.GetArrayLength()!=3||nodes[0].GetProperty("voltage").GetDouble()!=749.5||
            nodes[0].GetProperty("maxA").GetDouble()!=25.6||nodes[1].GetProperty("temperature").GetInt32()!=23)
            throw new Exception("英飞源读数不匹配");
        foreach(var pair in new[]{(750001,1000),(200000,26000),(750000,22000),(200000,0)}){
            try{bus.Set([0],pair.Item1,pair.Item2,false);throw new Exception("未拦截越界设定");}catch(IOException){}
        }
        bus.Receive(0x0284F001,[0,0,2,0,255,2,0,0]);
        try{bus.Set([0,1],200000,5000,true);throw new Exception("未拦截地址重复");}catch(IOException){}
        bus.Set([0,2],200000,5000,true);
        for(int i=0;i<100&&!s.Recent().Any(f=>f.Dir=="TX"&&f.Id.StartsWith("0x29C02F0"));i++)await Task.Delay(10);
        var sent=s.Recent().Where(f=>f.Dir=="TX"&&f.Id.StartsWith("0x29C")).ToArray();
        if(sent.Length!=2||sent[0].Hex!="00030D4000001388"||!sent[0].Id.StartsWith("0x29C00F0"))throw new Exception("模块设定帧错误");
        bus.Receive(0x029CF000,Convert.FromHexString("00030D3100001388"));
        bus.Receive(0x029CF002,Convert.FromHexString("00030D4000001388"));
        nodes=bus.Snapshot().GetProperty("modules");
        if(nodes[0].GetProperty("setV").GetDouble()!=199.985||nodes[1].GetProperty("temperature").GetInt32()!=-1||
           nodes[2].GetProperty("result").GetString()!="设定值已确认")throw new Exception("模块回报不匹配");
    }
    static async Task RunTerminal()
    {
        using var peer=new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback,0));
        int port=((System.Net.IPEndPoint)peer.Client.LocalEndPoint!).Port;
        var cfg=Wire.Element(new{kind="udp",host="127.0.0.1",port,localIp="127.0.0.1",localPort=0});
        await using var s=new Session(new Profile(2,"网口调试助手",[],"tool-network"),cfg);
        await s.Open(cfg);
        using var limit=new CancellationTokenSource(4000);
        s.Schedule(Wire.Element(new{items=new[]{new{hex="AB"},new{hex="CD"}},count=2,interval=15}));
        foreach(var expected in new byte[]{0xab,0xcd,0xab,0xcd}){
            var packet=await peer.ReceiveAsync(limit.Token);
            if(packet.Buffer.Length!=1||packet.Buffer[0]!=expected)throw new Exception("批量发送顺序错误");
            await peer.SendAsync(packet.Buffer,packet.RemoteEndPoint,limit.Token);
        }
        while(s.Recent().Count(f=>f.Dir=="RX")<4||Wire.Element(s.InstrumentState()).GetProperty("scheduled").GetBoolean())
            await Task.Delay(10,limit.Token);
        s.Schedule(Wire.Element(new{items=new[]{new{hex="01"}},count=0,interval=100}));
        await peer.ReceiveAsync(limit.Token);
        s.CancelSequence();
        await Task.Delay(220,limit.Token);
        if(peer.Available!=0||Wire.Element(s.InstrumentState()).GetProperty("scheduled").GetBoolean())throw new Exception("循环未停止");
    }
    static async Task RunBus(Profile p)
    {
        await using var s=new Session(p,Studio.DefaultConfig);
        await s.Open(Wire.Element(new{kind="can",backend="virtual",protocol="raw"}));
        await s.Send(0x181,[0,19,150,255,40,1,86,0]);
        for(int i=0;i<100&&s.Latest==null;i++)await Task.Delay(10);
        if(s.Latest?.Values[3]!=86)throw new Exception("虚拟 CAN 回环失败");
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".csv");
        try{
            s.Recording=new(path);s.TickDemo();await s.FinishRecord();
            await s.Replay(path);
            if(s.Latest?.Values[3]!=86)throw new Exception("CSV 回放失败");
        }finally{File.Delete(path);}
    }
}

sealed partial class Studio
{
    async Task Smoke(CoreWebView2 web)
    {
        async Task Check(string expression){
            for(int i=0;i<60;i++){
                await Task.Delay(100);
                if(await web.ExecuteScriptAsync(expression)=="true")return;
            }
            throw new Exception("页面验证失败 "+expression+" "+await web.ExecuteScriptAsync("document.body.innerText.slice(0,500)"));
        }
        await Check("!!document.querySelector('.shell')");
        if(!previewMode)await Check(runtime?"!document.querySelector('.tabs')":"!!document.querySelector('.library')");
        var output=Environment.GetEnvironmentVariable("BUSSTUDIO_CAPTURE");
        async Task Capture(string name){
            if(string.IsNullOrEmpty(output))return;
            await Task.Delay(name is "studio" or "profile" or "runtime"?1800:400);
            using var file=File.Create(Path.Combine(output,name+".png"));
            await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
        }
        if(previewMode){
            if(active.Page!=null)await Check("!!document.querySelector('.device-frame iframe')");
            await web.ExecuteScriptAsync("document.documentElement.classList.remove('dark')");
            if(active.Profile.Driver==InfyBus.Key){
                await Capture("infy-empty");
                await Checks.InfyFixture(active);
                Init();
                await Task.Delay(550);
            }
            await Capture("profile");
            await web.ExecuteScriptAsync("document.documentElement.classList.add('dark')");
            await Capture("profile-dark");
            await Check("!document.querySelector('.device-frame p')");
            Close();return;
        }
        if(!runtime){
            await web.ExecuteScriptAsync("document.documentElement.classList.remove('dark')");
            await Check("document.querySelectorAll('.tool-row button').length===5 && document.querySelectorAll('.open-card').length===3");
            await Capture("home");
            await web.ExecuteScriptAsync("document.documentElement.classList.add('dark')");
            await Capture("home-dark");
            await web.ExecuteScriptAsync("document.documentElement.classList.remove('dark')");
            await web.ExecuteScriptAsync("document.querySelector('.library-head button').click()");
            await Check("document.querySelector('dialog[open] select')?.options.length===3");
            await web.ExecuteScriptAsync("document.querySelector('dialog .modalhead button').click()");
            await web.ExecuteScriptAsync("document.querySelector('.battery .open-card').click()");
            await Check("!!document.querySelector('.dashboard')");
        }
        await Capture(runtime?"runtime":"studio");
        await web.ExecuteScriptAsync("document.querySelector('[title=切换明暗主题]').click()");
        await Capture(runtime?"runtime2":"studio2");
        if(!runtime){
            await Check("document.body.innerText.includes('电池管理系统')");
            await Dispatch(Wire.Element(new{type="select",id="motor"}));
            await Check("!!document.querySelector('.tabs .open-tab.active')");

            await Check("!!document.querySelector('.motor-page')");
            await Capture("motor");
            await web.ExecuteScriptAsync("document.querySelector('.source').click()");
            await Check("document.querySelector('.fields select')?.options.length===2");
            await web.ExecuteScriptAsync("const field=document.querySelector('.fields select');field.value='can';field.dispatchEvent(new Event('change'))");
            await Check("document.querySelectorAll('.fields select')[1]?.value==='canopen' && Array.from(document.querySelectorAll('.fields input')).some(e=>e.value==='500000')");
            await Capture("settings");
            await web.ExecuteScriptAsync("document.querySelector('dialog .modalhead button').click()");
            try{await Dispatch(Wire.Element(new{type="connect",config=new{kind="udp"}}));throw new Exception("接口限制无效");}catch(InvalidDataException){}catch(IOException){}
            foreach(var key in new[]{"tool-can","tool-serial","tool-network","tool-master","tool-slave"}){
                await Dispatch(Wire.Element(new{type="select",id=key}));
                await Check("document.querySelector('.heading h1')?.innerText.includes("+System.Text.Json.JsonSerializer.Serialize(active.Profile.Title)+")");
                await Check(key is "tool-master" or "tool-slave"?"!!document.querySelector('.rtu')":"!!document.querySelector('.terminal')");
                await Check("!document.body.innerText.includes('虚拟 CAN')");
                await Check("document.querySelector('header .exit').getBoundingClientRect().right<=innerWidth+1 && document.querySelector('.brand').getBoundingClientRect().left>=0");
                await Check("document.querySelector('.tabs').scrollWidth<=document.querySelector('.tabs').clientWidth+1");
                if(key is "tool-can" or "tool-serial" or "tool-network"){
                    await Check("document.querySelector('.settings-pane').offsetWidth===0 && document.querySelector('.terminal textarea').offsetHeight>=75");
                    await web.ExecuteScriptAsync("document.querySelector('nav button:nth-child(2)').click()");
                    await Check("document.querySelector('.settings-pane').offsetWidth>0 && !document.querySelector('.terminal').offsetWidth");
                    await Capture(key+"-settings");
                    if(key=="tool-can")await web.ExecuteScriptAsync("document.querySelector('nav button').click()");
                }
                if(key=="tool-serial"){
                    await Check("!!document.querySelector('.port-picker select') && !!document.querySelector('[aria-label=刷新串口]')");
                    await web.ExecuteScriptAsync("document.querySelector('[aria-label=刷新串口]').click()");
                    await Check("Array.from(document.querySelectorAll('.port-picker option')).every(o=>o.disabled||o.text.includes(' — '))");
                    await Check("document.querySelector('.toast')?.innerText.includes('串口已刷新')");
                    await web.ExecuteScriptAsync("document.querySelector('.toast').click();document.querySelector('nav button').click()");
                }
                if(key=="tool-master"){
                    await web.ExecuteScriptAsync("document.querySelector('.tool-connect').click()");
                    await Check("!!document.querySelector('dialog[open] .port-picker select')");
                    await Capture("serial-settings");
                    await web.ExecuteScriptAsync("document.querySelector('dialog .modalhead button').click()");
                }
                if(key=="tool-can"){
                    await Check("!!document.querySelector('.summary') && document.querySelector('.id-box b').innerText==='0x'");
                    await web.ExecuteScriptAsync("document.querySelector('.split').dispatchEvent(new MouseEvent('dblclick'))");
                    await web.ExecuteScriptAsync("document.querySelector('.split').dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowUp'}))");
                    await Check("document.querySelector('.split').getAttribute('aria-valuenow')==='49'");
                    await web.ExecuteScriptAsync("document.querySelector('.split').dispatchEvent(new MouseEvent('dblclick'))");
                    await Check("document.querySelector('.split').getAttribute('aria-valuenow')==='46'");
                    await web.ExecuteScriptAsync("(()=>{let e=document.querySelector('.canid');e.value='0x7ab';e.dispatchEvent(new Event('input'));document.querySelector('nav button:nth-child(2)').click()})()");
                    await Check("document.querySelector('.settings-pane').offsetWidth>0");
                    await web.ExecuteScriptAsync("document.querySelector('nav button').click()");
                    await Check("document.querySelector('.canid').value==='7AB' && document.querySelector('.queue').innerText.includes('0x7AB')");
                    active.Log(new("23:59:59.990","RX","0x181 CAN STD","0102"));
                    active.Log(new("00:00:00.010","RX","0x181 CAN STD","0304"));
                    await Check("document.querySelector('.summary tbody')?.rows.length===1 && document.querySelector('.summary tbody tr')?.cells[5].innerText==='20' && document.querySelector('.summary tbody tr')?.cells[6].innerText==='2'");
                    await web.ExecuteScriptAsync("document.querySelector('.monitor [title^=清空]').click()");
                    await web.ExecuteScriptAsync("document.querySelector('.switch button:last-child').click()");
                    await Check("!document.querySelector('.summary')");
                    await web.ExecuteScriptAsync("document.querySelector('.switch button').click()");
                }
                if(key=="tool-network"){
                    await Check("document.querySelectorAll('.modes button').length===4");
                    await web.ExecuteScriptAsync("document.querySelector('.modes button:nth-child(2)').click()");
                    await Check("document.querySelector('.settings-pane').innerText.includes('监听端口')");
                    using var peer=new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback,0));
                    int port=((System.Net.IPEndPoint)peer.Client.LocalEndPoint!).Port;
                    await web.ExecuteScriptAsync("document.querySelector('.modes button:nth-child(3)').click()");
                    await Check("document.querySelectorAll('#terminal-config input').length===4");
                    await web.ExecuteScriptAsync("(()=>{let a=document.querySelectorAll('#terminal-config input');['127.0.0.1','"+port+"','127.0.0.1','0'].forEach((v,i)=>{a[i].value=v;a[i].dispatchEvent(new Event('input'))});document.querySelector('button[form=terminal-config]').click()})()");
                    await Check("!!document.querySelector('.terminal .primary:enabled')");
                    await web.ExecuteScriptAsync("(()=>{let e=document.querySelector('.terminal textarea');e.value='1234';e.dispatchEvent(new Event('input'));document.querySelector('.terminal .primary').click()})()");
                    using var limit=new CancellationTokenSource(3000);
                    var packet=await peer.ReceiveAsync(limit.Token);
                    if(packet.Buffer is not ([0x12,0x34] or [49,50,51,52]))throw new Exception("网口发送内容异常");
                    await peer.SendAsync(packet.Buffer,packet.RemoteEndPoint,limit.Token);
                    await Check("document.querySelector('.terminal').innerText.includes('RX 1')");
                    await Check("document.querySelector('.bound strong')?.innerText.startsWith('127.0.0.1:')");
                    await Capture(key);
                    await Dispatch(Wire.Element(new{type="disconnect"}));
                }else{
                    if(key=="tool-slave"){
                        await Check("document.querySelectorAll('.rtu tbody td').length===100 && document.querySelector('.rtu td').innerText==='0'");
                        await web.ExecuteScriptAsync("document.querySelector('.rtu td').dispatchEvent(new MouseEvent('dblclick'))");
                        await Check("!!document.querySelector('.rtu dialog[open]')");
                        await web.ExecuteScriptAsync("(()=>{let e=document.querySelector('.rtu textarea');e.value=Array.from({length:16},(_,i)=>i+100).join(' ');e.dispatchEvent(new Event('input'))})()");
                        await Check("!!document.querySelector('.rtu dialog button.primary:enabled')");
                        await web.ExecuteScriptAsync("document.querySelector('.rtu dialog button.primary').click()");
                        await Check("document.querySelector('.rtu td').innerText==='100' && document.querySelectorAll('.rtu td')[15].innerText==='115'");
                        await web.ExecuteScriptAsync("document.querySelectorAll('.rtu td')[1].dispatchEvent(new MouseEvent('dblclick'))");
                        await Check("document.querySelector('.rtu dialog[open] textarea')?.value==='101'");
                        await web.ExecuteScriptAsync("(()=>{let e=document.querySelector('.rtu textarea');e.value='321';e.dispatchEvent(new Event('input'));document.querySelector('.rtu dialog button.primary').click()})()");
                        await Check("Array.from(document.querySelectorAll('.rtu td')).slice(0,3).map(x=>x.innerText).join(',')==='100,321,102'");
                        await Check("document.querySelector('.tabs').innerText.includes('主机') && document.querySelector('.tabs').innerText.includes('从机')");
                    }
                    await Capture(key);
                }
            }
            ImportPage(Path.Combine(Root,"examples","infypower-v108","index.html"));
            await Check("!!document.querySelector('.device-frame iframe') && document.body.innerText.includes('125 kbps')");
            if(active.Profile.Driver!=InfyBus.Key||active.Connected)throw new Exception("设备导入配置有误");
            await Task.Delay(300);
            await Check("!document.querySelector('.device-frame p')");
            await Remove(active.Profile.Id);
            ImportPage(Path.Combine(Root,"examples","environment.json"));
            await Check("document.body.innerText.includes('环境监测')&&document.body.innerText.includes('25.3')");
            ImportPage(Path.Combine(Root,"examples","climate","index.html"));
            await Check("!!document.querySelector('.device-frame iframe')");
            await Task.Delay(400);
            await Reload(active);
            await Check("!!document.querySelector('.device-frame iframe')");
            await Task.Delay(400);
            if(await web.ExecuteScriptAsync("!!document.querySelector('.device-frame p')")=="true")throw new Exception("设备页面加载失败");
            foreach(var id in devices.Keys.Where(k=>!k.StartsWith("tool-")).ToArray())await Remove(id);
            await Check("!!document.querySelector('.recover')&&!document.querySelector('.open-card')");
            await web.ExecuteScriptAsync("document.querySelector('.recover').click()");
            await Check("document.querySelectorAll('.open-card').length===3");
        }else{
            try{await Dispatch(Wire.Element(new{type="send",hex="FF"}));throw new Exception("专版越权");}catch(UnauthorizedAccessException){}
        }
        Close();
    }
}
