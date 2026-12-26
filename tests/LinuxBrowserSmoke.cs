using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

[ComVisible(true), ClassInterface(ClassInterfaceType.AutoDispatch)]
public sealed class LinuxBrowserSmokeBridge
{
    internal int StateCalls, OpenCalls;
    public string GetState()
    {
        StateCalls++;
        return "{\"success\":true,\"accounts\":[],\"quickBots\":[],\"quickBotsLoading\":false,"
            + "\"gameReady\":true,\"gameLoadProgress\":100,\"clientRunning\":false,"
            + "\"multiClientEnabled\":false,\"clients\":[],\"canAddClient\":false,\"version\":\"smoke\"}";
    }
    public string OpenGame() { OpenCalls++; return GetState(); }
}

internal static class LinuxBrowserSmoke
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 1) { Console.Error.WriteLine("Supply the packaged Home HTML file."); return 1; }
        Application.EnableVisualStyles();
        using (var form = new Form { Text = "Linux browser smoke test", Size = new Size(960, 620) })
        using (var browser = new WebBrowser { Dock = DockStyle.Fill, ScriptErrorsSuppressed = true })
        using (var timer = new Timer { Interval = 100 })
        {
            var home = new Uri(args[0]);
            var host = new LinuxBrowserSmokeBridge();
            var elapsed = new Stopwatch();
            int phase = 0, result = 1;
            browser.ObjectForScripting = host;
            form.Controls.Add(browser);
            browser.Navigating += delegate(object sender, WebBrowserNavigatingEventArgs e)
            {
                if (e.Url.Scheme == "grimoire-exodus")
                {
                    e.Cancel = true;
                    var request = browser.Document.GetElementById("grimoire-bridge-request");
                    var response = browser.Document.GetElementById("grimoire-bridge-response");
                    if (request == null || response == null) return;
                    string json = request.GetAttribute("data-value");
                    if (json.Contains("\"method\":\"GetState\"")) response.SetAttribute("data-value", host.GetState());
                    else if (json.Contains("\"method\":\"OpenGame\"")) response.SetAttribute("data-value", host.OpenGame());
                }
                else if (e.Url.Scheme != "about" && !string.Equals(e.Url.LocalPath, home.LocalPath, StringComparison.OrdinalIgnoreCase))
                    e.Cancel = true;
            };
            timer.Tick += delegate
            {
                try
                {
                    if (elapsed.Elapsed > TimeSpan.FromSeconds(25))
                        throw new InvalidOperationException("Browser phase " + phase + " did not complete.");
                    if (browser.ReadyState != WebBrowserReadyState.Complete || browser.Document == null || browser.Document.Body == null)
                        return;
                    string text = browser.Document.Body.InnerText ?? string.Empty;
                    if (phase == 0 && text.Contains("BROWSER_RENDER_OK"))
                    {
                        phase = 1;
                        browser.Navigate(home);
                    }
                    else if (phase == 1 && text.Contains("Enter AQW") && text.Contains("Account Locker") && host.StateCalls > 0)
                    {
                        phase = 2;
                        browser.Document.InvokeScript("eval", new object[] { "invokeHost('OpenGame'); true;" });
                    }
                    else if (phase == 2 && host.OpenCalls > 0)
                    {
                        result = 0;
                        Console.WriteLine("PASS: plain HTML, packaged Home rendering, and JavaScript/native Home action.");
                        timer.Stop(); form.Close();
                    }
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine("FAIL: browser phase " + phase + ", " + exception.GetType().Name + ", HRESULT " + exception.HResult);
                    timer.Stop(); form.Close();
                }
            };
            form.Shown += delegate
            {
                browser.DocumentText = "<html><body style='background:#172b3a;color:white'><h1>BROWSER_RENDER_OK</h1></body></html>";
                elapsed.Start(); timer.Start();
            };
            Application.Run(form);
            return result;
        }
    }
}
