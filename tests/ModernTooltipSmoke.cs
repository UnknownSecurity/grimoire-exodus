using Grimoire.UI.Modern;
using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class ModernTooltipSmoke
{
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);

    [STAThread]
    private static int Main(string[] arguments)
    {
        try
        {
            Application.EnableVisualStyles();
            using (var owner = new Form { ClientSize = new Size(960, 620), Text = "Tooltip overlay verification", StartPosition = FormStartPosition.Manual, Location = new Point(120, 120) })
            using (var host = new Panel { Dock = DockStyle.Fill })
            using (var game = new Panel { Bounds = new Rectangle(100, 50, 800, 500), BackColor = Color.RoyalBlue })
            using (var input = new Button { Text = "Synthetic native game control", Bounds = new Rectangle(20, 20, 240, 32) })
            {
                owner.Controls.Add(host); host.Controls.Add(game); game.Controls.Add(input);
                owner.Show(); owner.Activate(); input.Focus(); Application.DoEvents();
                var activation = Stopwatch.StartNew();
                while (Form.ActiveForm != owner && activation.ElapsedMilliseconds < 5000)
                {
                    owner.Activate(); Application.DoEvents(); System.Threading.Thread.Sleep(20);
                }
                Assert(Form.ActiveForm == owner, "The verification owner could not become active.");
                Rectangle gameBounds = game.Bounds;
                IntPtr gameHandle = game.Handle;
                Control focused = owner.ActiveControl;
                var type = typeof(ModernUiProtocol).Assembly.GetType("Grimoire.UI.Modern.ModernTooltipPresenter", true);
                using (var presenter = (IDisposable)Activator.CreateInstance(type, new object[] { host }))
                {
                    ModernTooltipRequest request;
                    Assert(ModernUiProtocol.TryParseTooltip(JObject.Parse("{'text':'Tooltip over native game','shortcut':'F5','fontSize':12.5,'x':140,'y':90,'width':240,'height':34,'viewportWidth':960,'viewportHeight':620}"), out request), "Valid tooltip request rejected.");
                    Assert((bool)type.GetMethod("Show").Invoke(presenter, new object[] { request }), "Native tooltip was not shown.");
                    Application.DoEvents();
                    Form popup = owner.OwnedForms.Single();
                    Assert(popup.Visible, "Native popup is hidden.");
                    Assert(GetWindow(popup.Handle, 4) == owner.Handle, "Tooltip is not an owned top-level overlay.");
                    Assert(popup.TopLevel && !popup.TopMost, "Tooltip must be above its owner without being globally topmost.");
                    int styles = GetWindowLong(popup.Handle, -20);
                    Assert((styles & 0x08000000) != 0 && (styles & 0x00000020) != 0, "Tooltip may take activation or pointer input.");
                    Assert(Form.ActiveForm == owner && owner.ActiveControl == focused, "Tooltip took keyboard focus from the game.");
                    Assert(game.Visible && game.Bounds == gameBounds && game.Handle == gameHandle, "Game control was hidden, moved or recreated.");
                    using (var bitmap = new Bitmap(popup.Width, popup.Height))
                    {
                        popup.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                        Assert(bitmap.GetPixel(bitmap.Width / 2, bitmap.Height - 3).ToArgb() == Color.FromArgb(24, 27, 32).ToArgb(), "Tooltip does not use the dark surface color.");
                        bitmap.Save(arguments[0], System.Drawing.Imaging.ImageFormat.Png);
                    }
                    owner.Location = new Point(owner.Left + 10, owner.Top); Application.DoEvents();
                    Assert(!popup.Visible, "Tooltip lingered after the owner moved.");
                    Assert((bool)type.GetMethod("Show").Invoke(presenter, new object[] { request }), "Tooltip could not be shown again.");
                    type.GetMethod("Hide").Invoke(presenter, null);
                    Assert(!popup.Visible, "Explicit hide failed.");
                    type.GetMethod("Show").Invoke(presenter, new object[] { request });
                    owner.Hide(); Application.DoEvents();
                    Assert(!popup.Visible, "Tooltip lingered after its owner was hidden.");
                }
            }
            Console.WriteLine("Native tooltip ownership, focus, input transparency, dark theme, lifecycle and unchanged game HWND: PASS");
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception.GetBaseException().Message); return 1; }
    }

    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
}
