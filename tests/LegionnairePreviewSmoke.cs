using System;
using System.Drawing;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Grimoire.UI;

// Opt-in network smoke test. Uses an official public staff character only.
internal static class LegionnairePreviewSmoke
{
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [STAThread]
    private static int Main(string[] args)
    {
        System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;
        int result = 1;
        bool wide = Array.IndexOf(args, "--wide") >= 0;
        Size previewSize = wide ? new Size(400, 250) : new Size(194, 250);
        var type = typeof(Root).Assembly.GetType("Grimoire.UI.LegionnaireCharacterPreview");
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        bool allowVisibility = args.Length < 2 || args[1] != "--start-paused";
        object preview = null;
        Panel panel = null;
        Action layout = () => {
            if (panel == null) return;
            panel.Visible = allowVisibility && (bool)type.GetProperty("IsPrepared", hidden).GetValue(preview, null)
                && (string)type.GetField("Status", hidden).GetValue(preview) != "UNAVAILABLE";
            if (panel.Visible) panel.BringToFront();
        };
        preview = Activator.CreateInstance(type, hidden, null, new object[] { "synthetic-preview", layout }, null);
        panel = (Panel)type.GetField("Host", hidden).GetValue(preview);
        using (var form = new Form { ClientSize = previewSize, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-2000, -2000) })
        {
            panel.Bounds = new Rectangle(Point.Empty, previewSize); panel.Visible = false; form.Controls.Add(panel);
            form.Shown += async delegate
            {
                string testStage = "load";
                try
                {
                    await (Task)type.GetMethod("LoadAsync", hidden).Invoke(preview, new object[] { "Artix" });
                    if (!allowVisibility)
                    {
                        testStage = "paused";
                        if (type.GetField("flash", hidden).GetValue(preview) != null || panel.Visible)
                            throw new Exception("Flash was created while the preview host was paused.");
                        await Task.Delay(300);
                        allowVisibility = true; layout();
                    }
                    testStage = "ready";
                    var started = DateTime.UtcNow;
                    string status;
                    do
                    {
                        await Task.Delay(250);
                        status = (string)type.GetField("Status", hidden).GetValue(preview);
                    } while (status == "LOADING" && DateTime.UtcNow - started < TimeSpan.FromSeconds(40));
                    if (status != "READY") throw new Exception("Official character preview did not become ready.");
                    testStage = "variables";
                    var movie = (AxShockwaveFlashObjects.AxShockwaveFlash)type.GetField("flash", hidden).GetValue(preview);
                    if (movie.FlashVars == null || !movie.FlashVars.Contains("strName=Artix")) throw new Exception("Character variables were not retained.");
                    await Task.Delay(8000);
                    testStage = "resume";
                    allowVisibility = false; layout(); await Task.Delay(300);
                    allowVisibility = true; layout(); await Task.Delay(300);
                    var flash = (Control)type.GetField("flash", hidden).GetValue(preview);
                    if (flash.Left > 0 || flash.Top > 0 || flash.Right < panel.Width || flash.Bottom < panel.Height)
                        throw new Exception("The Flash viewer did not occupy the entire character viewport.");
                    testStage = "scroll clipping";
                    Rectangle original = flash.Bounds;
                    type.GetField("ContentBounds", hidden).SetValue(preview, new Rectangle(0, -50, previewSize.Width, previewSize.Height));
                    panel.Height = previewSize.Height - 50;
                    type.GetMethod("LayoutCharacter", hidden).Invoke(preview, null);
                    if (flash.Size != original.Size || flash.Top != original.Top - 50)
                        throw new Exception("Scrolling resized the movie instead of clipping its original content.");
                    type.GetField("ContentBounds", hidden).SetValue(preview, Rectangle.Empty);
                    panel.Size = previewSize;
                    type.GetMethod("LayoutCharacter", hidden).Invoke(preview, null);
                    testStage = "capture";
                    using (var bitmap = new Bitmap(panel.Width, panel.Height))
                    using (Graphics graphics = Graphics.FromImage(bitmap))
                    {
                        IntPtr dc = graphics.GetHdc();
                        bool captured;
                        try { captured = PrintWindow(panel.Handle, dc, 1); }
                        finally { graphics.ReleaseHdc(dc); }
                        if (!captured) throw new Exception("Native preview could not be captured.");
                        bitmap.Save(args[0], ImageFormat.Png);
                        testStage = "pixels";
                        var colors = new HashSet<int>();
                        for (int y = 0; y < bitmap.Height; y += 4)
                            for (int x = 0; x < bitmap.Width; x += 4) colors.Add(bitmap.GetPixel(x, y).ToArgb());
                        if (colors.Count < 32) throw new Exception("The native preview remained blank after reporting ready.");
                    }
                    Console.WriteLine("PASS: native official character-page Flash preview loaded and rendered."); result = 0;
                }
                catch (Exception exception) { Console.Error.WriteLine("FAIL: official character preview did not render at " + testStage + " (" + exception.GetBaseException().GetType().Name + ", " + type.GetField("FailureStage", hidden).GetValue(preview) + ", " + type.GetField("FailureKind", hidden).GetValue(preview) + ", HTTP " + type.GetField("FailureHttpStatus", hidden).GetValue(preview) + ")."); }
                finally { form.Close(); }
            };
            Application.Run(form);
        }
        ((IDisposable)preview).Dispose(); return result;
    }
}
