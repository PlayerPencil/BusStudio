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
            await Capture("profile");
            await web.ExecuteScriptAsync("document.documentElement.classList.add('dark')");
            await Capture("profile-dark");
            await Check("!document.querySelector('.device-frame p')");
            Close();return;
        }
        if(!runtime){
            await web.ExecuteScriptAsync("document.documentElement.classList.remove('dark')");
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
            await Dispatch(Wire.Element(new{type="connect",config=new{kind="can"}}));
            if(!active.Connected||active.Config.Str("protocol")!="canopen")throw new Exception("预设未生效");
            await Dispatch(Wire.Element(new{type="disconnect"}));
            await Check("!!document.querySelector('.heading button.primary')");
            await web.ExecuteScriptAsync("document.querySelector('.heading button.primary').click()");
            await Check("document.querySelector('.heading .tag')?.innerText.includes('已连接')");
            if(active.Can==null)throw new Exception("直接连接失败");
            await Dispatch(Wire.Element(new{type="disconnect"}));
            ImportPage(Path.Combine(Root,"examples","environment.json"));
            await Check("document.body.innerText.includes('环境监测')&&document.body.innerText.includes('25.3')");
            ImportPage(Path.Combine(Root,"examples","climate","index.html"));
            await Check("!!document.querySelector('.device-frame iframe')");
            await Task.Delay(400);
            await Reload(active);
            await Check("!!document.querySelector('.device-frame iframe')");
            await Task.Delay(400);
            if(await web.ExecuteScriptAsync("!!document.querySelector('.device-frame p')")=="true")throw new Exception("设备页面加载失败");
            foreach(var id in devices.Keys.ToArray())await Remove(id);
            await Check("document.body.innerText.includes('还没有设备')");
            await web.ExecuteScriptAsync("document.querySelector('.recover').click()");
            await Check("document.querySelectorAll('.open-card').length===3");
        }else{
            try{await Dispatch(Wire.Element(new{type="send",hex="FF"}));throw new Exception("专版越权");}catch(UnauthorizedAccessException){}
        }
        Close();
    }
}
