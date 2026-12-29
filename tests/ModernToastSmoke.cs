using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Grimoire.UI.Modern;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Newtonsoft.Json.Linq;
internal static class ModernToastSmoke
{
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern int GetWindowRgn(IntPtr window, IntPtr region);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int left,int top,int right,int bottom);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr value);
    private static Region NativeOutline(Form popup)
    {
        IntPtr handle=CreateRectRgn(0,0,0,0);
        try { Check(GetWindowRgn(popup.Handle,handle)!=0,"Native window has no clipping outline.");return Region.FromHrgn(handle); }
        finally { DeleteObject(handle); }
    }
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private static async Task Wait(Func<bool> condition,string stage,int timeout=8000)
    {
        var elapsed=Stopwatch.StartNew();
        while(!condition()&&elapsed.ElapsedMilliseconds<timeout) await Task.Delay(20);
        Check(condition(),"Notification verification timed out: " + stage);
    }
    private static async Task WaitAsync(Func<Task<bool>> condition,string stage)
    {
        var elapsed=Stopwatch.StartNew();
        while(!await condition())
        {
            Check(elapsed.ElapsedMilliseconds<8000,"Notification verification timed out: " + stage);
            await Task.Delay(20);
        }
    }
    private static async Task Verify(Form owner,WebView2 host,Panel game,Button focus,string preview)
    {
        var environment=await CoreWebView2Environment.CreateAsync(null,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"toast-smoke-profile-"+Guid.NewGuid().ToString("N")));
        await host.EnsureCoreWebView2Async(environment);
        owner.ActiveControl=focus;
        Rectangle before=game.Bounds;IntPtr handle=game.Handle;
        var type=typeof(ModernUiProtocol).Assembly.GetType("Grimoire.UI.Modern.ModernToastPresenter",true);
        bool active=true;
        Func<Form,bool> ownerActive=form=>active&&form==owner;
        using(var presenter=(IDisposable)Activator.CreateInstance(type,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,new object[]{host,ownerActive},null))
        {
            JArray notices;ModernGameViewport bounds;
            var input=JObject.Parse("{'notices':[{'id':'error-1','title':'Synthetic overlay notification','description':'The game keeps its original bounds.','error':true,'duration':0}],'x':580,'y':70,'width':368,'height':320,'viewportWidth':960,'viewportHeight':620}");
            Check(ModernUiProtocol.TryParseNotifications(input,out notices,out bounds),"Notification fixture rejected.");
            var sync=type.GetMethod("SyncAsync");string closed=null;
            Action<string> close=id=>{closed=id;sync.Invoke(presenter,new object[]{new JArray(),bounds});};
            type.GetEvent("Closed").AddEventHandler(presenter,close);
            bool accepted=await (Task<bool>)sync.Invoke(presenter,new object[]{notices,bounds});
            if(!accepted)
            {
                var initialization=(Task)type.GetField("initialization",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(presenter);
                if(initialization.Exception!=null)throw initialization.Exception.GetBaseException();
            }
            Check(accepted,"Native notification surface did not initialize.");
            await Wait(()=>owner.OwnedForms.Any(f=>f.Visible),"popup visibility",Environment.GetEnvironmentVariable("GRIMOIRE_TOAST_VISUAL_PREVIEW")=="1"?180000:8000);
            Form popup=owner.OwnedForms.Single();var browser=popup.Controls.OfType<WebView2>().Single();
            await Wait(()=>popup.Region!=null&&popup.Region.IsVisible(popup.ClientSize.Width/2,popup.ClientSize.Height/2),"first card native outline",Environment.GetEnvironmentVariable("GRIMOIRE_TOAST_VISUAL_PREVIEW")=="1"?180000:8000);
            using(var outline=NativeOutline(popup))
                Check(!outline.IsVisible(1,1)&&!outline.IsVisible(popup.ClientSize.Width-1,popup.ClientSize.Height-1),"Native popup paints outside the rounded toast border.");
            string body=await browser.CoreWebView2.ExecuteScriptAsync("document.body.textContent");
            Check(body.Contains("Synthetic overlay notification"),"SwipeToast did not render in the native popup.");
            Check(game.Bounds==before&&game.Handle==handle,"Showing a toast changed the native game surface.");
            Check(Form.ActiveForm!=popup&&owner.ActiveControl==focus&&(GetWindowLong(popup.Handle,-20)&0x08000000)!=0,"Notification stole activation or changed the owner's focused control.");
            active=false;
            Check(await (Task<bool>)sync.Invoke(presenter,new object[]{notices,bounds}),"Inactive notifications not accepted.");
            Check(!popup.Visible,"Notification remained visible for an inactive owner.");
            active=true;
            Check(await (Task<bool>)sync.Invoke(presenter,new object[]{notices,bounds}),"Reactivation not accepted.");
            Check(popup.Visible,"Notification was not restored for an active owner.");
            host.Visible=false;
            Check(!popup.Visible,"Notification remained visible when the host was hidden.");
            host.Visible=true;
            Check(popup.Visible,"Notification was not restored with the host.");
            using(var image=File.Create(preview))await browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,image);
            if(Environment.GetEnvironmentVariable("GRIMOIRE_TOAST_VISUAL_PREVIEW")=="1")
            {
                DateTime until=DateTime.UtcNow.AddMinutes(3);
                while(File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"native-toast-visual-hold"))&&DateTime.UtcNow<until) await Task.Delay(200);
            }
            await browser.CoreWebView2.ExecuteScriptAsync("document.querySelector('button[aria-label=\"Close notification\"]').click()");
            await Wait(()=>closed=="error-1"&&!popup.Visible,"explicit dismissal");
            Check(game.Bounds==before&&game.Handle==handle,"Dismissing a toast changed the native game surface.");
            var second=(JObject)input["notices"][0].DeepClone();second["id"]="stacked-2";second["title"]="Second synthetic notification";
            ((JArray)input["notices"]).Add(second);
            Check(ModernUiProtocol.TryParseNotifications(input,out notices,out bounds),"Stacked notification fixture rejected.");
            Check(await (Task<bool>)sync.Invoke(presenter,new object[]{notices,bounds}),"Stacked notifications not accepted.");
            await WaitAsync(async () => {
                string settled=await browser.CoreWebView2.ExecuteScriptAsync("document.querySelectorAll('.st-card').length===2 && document.getAnimations().every(a=>a.playState!=='running')");
                return settled=="true"&&((JArray)type.GetField("cards",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(presenter)).Count==2;
            },"stacked card layout and animation completion");
            var layout=JObject.Parse(await browser.CoreWebView2.ExecuteScriptAsync("({width:innerWidth,cards:Array.from(document.querySelectorAll('.st-card'),card=>{const r=card.getBoundingClientRect();return {x:r.x,y:r.y,width:r.width,height:r.height};})})"));
            var rectangles=(JArray)layout["cards"];Check(rectangles.Count==2,"Stacked notification content missing.");
            float scale=popup.ClientSize.Width/layout.Value<float>("width");
            using(var outline=NativeOutline(popup))
            {
            foreach(JObject rect in rectangles)
            {
                Check(outline.IsVisible((rect.Value<float>("x")+rect.Value<float>("width")/2)*scale,(rect.Value<float>("y")+rect.Value<float>("height")/2)*scale),"Toast body was clipped away.");
                Check(!outline.IsVisible((rect.Value<float>("x")+1)*scale,(rect.Value<float>("y")+1)*scale),"Rounded card corner still paints the popup background.");
            }
            float gap=(rectangles[0].Value<float>("y")+rectangles[0].Value<float>("height")+rectangles[1].Value<float>("y"))/2;
            Check(!outline.IsVisible(popup.ClientSize.Width/2,gap*scale),"The gap between notifications paints an opaque rectangle.");
            }
            Check(game.Bounds==before&&game.Handle==handle,"Stacking notifications changed the native game surface.");
            ((JArray)input["notices"]).RemoveAt(1);
            input["notices"][0]["id"]="action-2";input["notices"][0]["error"]=false;input["notices"][0]["duration"]=4000;
            Check(ModernUiProtocol.TryParseNotifications(input,out notices,out bounds),"Timed notification fixture rejected.");
            Check(await (Task<bool>)sync.Invoke(presenter,new object[]{notices,bounds}),"Timed notification not accepted.");
            await Wait(()=>closed=="action-2"&&!popup.Visible,"timer expiry");
            Check(game.Bounds==before&&game.Handle==handle,"Expiring a toast changed the native game surface.");
        }
        // Exercise the production constructor as well as the controllable activity
        // policy. Windows may deny foreground activation to an unattended process.
        using(var presenter=(IDisposable)Activator.CreateInstance(type,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,new object[]{host},null))
        {
            JArray notices;ModernGameViewport bounds;
            Check(ModernUiProtocol.TryParseNotifications(JObject.Parse("{'notices':[{'id':'default-policy','title':'Synthetic activity policy','description':'','error':true,'duration':0}],'x':580,'y':70,'width':368,'height':320,'viewportWidth':960,'viewportHeight':620}"),out notices,out bounds),"Default-policy fixture rejected.");
            Check(await (Task<bool>)type.GetMethod("SyncAsync").Invoke(presenter,new object[]{notices,bounds}),"Default activity policy did not initialize.");
            type.GetMethod("Position",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(presenter,null);
            var popup=(Form)type.GetField("window",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(presenter);
            Check(popup.Visible==(Form.ActiveForm==owner),"Production visibility no longer follows actual owner activation.");
        }
    }
    [STAThread] private static int Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            using(var owner=new Form { Text="Synthetic notification verification",ClientSize=new Size(960,620),StartPosition=FormStartPosition.Manual,Location=new Point(100,100) })
            using(var host=new WebView2 { Dock=DockStyle.Fill })
            using(var game=new Panel { Bounds=new Rectangle(80,60,860,500),BackColor=Color.RoyalBlue })
            using(var focus=new Button { Text="Synthetic native surface",Bounds=new Rectangle(20,20,220,32) })
            {
                owner.Controls.Add(host);owner.Controls.Add(game);game.Controls.Add(focus);game.BringToFront();
                Exception failure=null;
                owner.Shown += async delegate
                {
                    try { await Verify(owner,host,game,focus,args[0]); }
                    catch(Exception error) { failure=error; }
                    finally { owner.Close(); }
                };
                Application.Run(owner);
                if(failure!=null)throw failure;
            }
            Console.WriteLine("PASS: native SwipeToast rendering, clipped corners/stack gaps, close/expiry, popup ownership, activation and unchanged native game bounds.");return 0;
        }
        catch(Exception error){Console.Error.WriteLine("FAIL: "+error.GetBaseException());return 1;}
    }
}
