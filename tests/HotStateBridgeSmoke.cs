using Grimoire.Clients;
using Grimoire.Game;
using Grimoire.Botting;
using Grimoire.Botting.Commands.Misc;
using Grimoire.Botting.Commands.Misc.Statements;
using Grimoire.Tools;
using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

internal static class HotStateBridgeSmoke
{
    private static void Assert(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            foreach (bool ruffle in new[] {args[1] != "Flash"})
                using (Form host = new Form { ShowInTaskbar=false, Left=-32000, Top=-32000, Width=960, Height=620, StartPosition=FormStartPosition.Manual })
                {
                    IFlashBridge bridge;
                    if (args[1] == "Native") bridge = new NativeRuffleFlashBridge();
                    else if (ruffle) bridge = new RuffleFlashBridge();
                    else
                    {
                        var control = new AxShockwaveFlashObjects.AxShockwaveFlash { Dock=DockStyle.Fill };
                        ((System.ComponentModel.ISupportInitialize)control).BeginInit(); host.Controls.Add(control); ((System.ComponentModel.ISupportInitialize)control).EndInit();
                        bridge = new ActiveXFlashBridge(control);
                    }
                    if (ruffle) host.Controls.Add(bridge.HostControl);
                    using (ClientSession session = new ClientSession("Synthetic scalar fixture",bridge))
                    using (ClientSessionContext.Push(session))
                    {
                        session.MarkInitializing();
                        Exception failure = null;
                        host.Shown += delegate { host.BeginInvoke(new Action(delegate {
                        try {
                        bridge.LoadMovie(File.ReadAllBytes(args[0]));
                        Stopwatch wait = Stopwatch.StartNew();
                        while (!session.IsReady && wait.ElapsedMilliseconds < 15000) { Application.DoEvents(); System.Threading.Thread.Sleep(1); }
                        Assert(session.IsReady && session.BootstrapStatus.HotStateProtocol == 1,"The scalar fixture did not acknowledge capability/readiness.");
                        session.GameState.IsLoggedIn=true;
                        var snapshot = JObject.Parse(bridge.Call<string>("GetHotState"));
                        Assert(snapshot.Value<bool>("ready") && snapshot.Value<int>("health")==70 && snapshot.Value<int>("walkSpeed")==8,"The compiled snapshot returned incorrect scalar values.");
                        var coordinator = typeof(ClientSession).Assembly.GetType("Grimoire.Clients.HotStateCoordinator");
                        session.Performance.Begin();
                        using ((IDisposable)coordinator.GetMethod("Begin",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null))
                            Assert(Player.Health==70 && Player.HealthMax==100,"The compiled snapshot did not preserve facade reads.");
                        long fetches=session.Performance.Snapshot()["metrics"]["HotStateFetches"].Value<long>("count");
                        Assert(fetches==(ruffle?1:0),"The fixture did not batch only the Ruffle scalar reads.");
                        long calls=session.Performance.Snapshot()["metrics"]["BridgeRoundTripMs"].Value<long>("count");
                        Assert(calls==(ruffle?1:2),"The two-field decision did not reduce Ruffle transport calls while preserving Flash.");
                        bridge.Call<object>("FixtureHealth",5);
                        Assert(Player.Health==5,"An unscoped read was stale after mutation.");
                        var applied=JObject.Parse(bridge.Call<string>("ApplyHotOption","animations",true));
                        var duplicate=JObject.Parse(bridge.Call<string>("ApplyHotOption","animations",true));
                        Assert(applied.Value<bool>("changed") && !duplicate.Value<bool>("changed"),"Animation writes did not follow actual transitions.");
                        bridge.Call<string>("ApplyHotOption","walkSpeed",12); bridge.Call<string>("ApplyHotOption","walkSpeed",12);
                        var stats=JObject.Parse(bridge.Call<string>("FixtureStats"));
                        Assert(stats.Value<int>("animations")==1 && stats.Value<int>("speed")==1,"A duplicate option mutated the compiled game twice.");
                        applied=JObject.Parse(bridge.Call<string>("ApplyHotOption","supportWorldVisible",false));
                        Assert(applied.Value<bool>("applied") && !bridge.CallWithStringArguments<bool>("FixtureWorldVisible"),"Silent support rendering did not hide the world.");
                        Assert(bridge.CallWithStringArguments<int>("FixtureModalCalls")==0,"Support rendering opened a blocking game modal.");
                        bridge.Call<string>("ApplyHotOption","supportWorldVisible",true);
                        bridge.Call<object>("FixtureHideWorld");
                        applied=JObject.Parse(bridge.Call<string>("ApplyHotOption","worldVisible",true));
                        duplicate=JObject.Parse(bridge.Call<string>("ApplyHotOption","worldVisible",true));
                        Assert(applied.Value<bool>("changed") && !duplicate.Value<bool>("changed"),"World visibility did not reconcile only on a transition.");
                        Assert(string.IsNullOrEmpty(bridge.Call<string>("ApplyHotOption","unlisted",true)),"The scalar option allowlist accepted an unknown field.");
                        bridge.Call<string>("ApplyHotOption","supportWorldVisible",false);
                        bridge.Call<object>("FixtureTarget", "17");
                        Assert(bridge.CallWithStringArguments<string>("GetSupportTarget") == "17", "Master target instance was not captured.");
                        Assert(bridge.CallWithStringArguments<bool>("AttackSupportTarget", "18") && bridge.CallWithStringArguments<string>("GetSupportTarget") == "18", "Support selected the wrong duplicate-name monster or failed to switch.");
                        Assert(bridge.CallWithStringArguments<int>("UseSupportSkills", "1") == 4, "Support did not skip locked and unaffordable skills.");
                        Assert(bridge.CallWithStringArguments<string>("FixtureSkillCalls") == "3,0", "Support did not cast a class skill before auto attack.");
                        Assert(bridge.CallWithStringArguments<int>("UseSupportSkills", "4") == 1, "Support did not rotate through available class skills.");
                        Assert(bridge.CallWithStringArguments<string>("FixtureSkillCalls") == "3,0,4", "Support reset auto attack or failed to cast the next class skill.");
                        Assert(!bridge.CallWithStringArguments<bool>("FixtureWorldVisible") && bridge.CallWithStringArguments<int>("FixtureModalCalls")==0,"Hidden support combat opened a modal or restored rendering.");
                        bridge.Call<object>("FixtureSkillCooldown");
                        bridge.CallWithStringArguments<int>("UseSupportSkills", "1");
                        Assert(bridge.CallWithStringArguments<string>("FixtureSkillCalls") == "3,0,4", "Support bypassed the global cooldown.");
                        CheckLegacyStatements();
                        bridge.Call<object>("FixtureTargetDead");
                        Assert(string.IsNullOrEmpty(bridge.CallWithStringArguments<string>("GetSupportTarget")) && !bridge.CallWithStringArguments<bool>("AttackSupportTarget", "18"), "Support accepted a defeated target.");
                        bridge.CallWithStringArguments<int>("UseSupportSkills", "1");
                        Assert(bridge.CallWithStringArguments<string>("FixtureSkillCalls") == "3,0,4", "Support cast skills on a defeated target.");
                        Assert(!bridge.CallWithStringArguments<bool>("AttackSupportTarget", "99"), "Support accepted a monster missing from the cell.");
                        bridge.Call<object>("FixtureTarget", "");
                        Assert(string.IsNullOrEmpty(bridge.CallWithStringArguments<string>("GetSupportTarget")), "Clearing the master target retained a combat request.");
                        bridge.Call<object>("FixtureLoading",true);
                        Assert(!JObject.Parse(bridge.Call<string>("GetHotState")).Value<bool>("ready"),"Map loading admitted a snapshot.");
                        bridge.Call<object>("FixtureLoading",false); bridge.Call<object>("FixtureConnected",false);
                        Assert(!JObject.Parse(bridge.Call<string>("GetHotState")).Value<bool>("ready"),"Disconnection admitted a snapshot.");
                        session.Performance.End();
                        Console.WriteLine("PASS: compiled scalar snapshot and transition-only writes on "+(ruffle?"Ruffle":"Flash")+".");
                        } catch (Exception exception) { failure = exception; }
                        finally { host.Close(); }
                        })); };
                        Application.Run(host);
                        if (failure != null) throw failure;
                    }
                }
            return 0;
        }
        catch(Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    private static void CheckLegacyStatements()
    {
        JArray selfAuras = Flash.Call<JArray>("getGameObject", new[] { "world.myAvatar.dataLeaf.auras" });
        Assert(selfAuras != null && selfAuras.Count == 1, "The compiled bridge did not return the synthetic self-aura array.");
        Assert(selfAuras[0].Value<double>("val") == 2.1, "The compiled bridge changed a fractional aura value.");
        var engine = new Bot { Configuration = new Configuration() };
        for (int i = 0; i < 4; i++) engine.Configuration.Commands.Add(new CmdBlank());
        CheckStatement(engine, new CmdMonstersLessThan { Value1 = "3" }, true);
        CheckStatement(engine, new CmdMonstersLessThan { Value1 = "2" }, false);
        CheckStatement(engine, new CmdPlayerAuraLessThan { Value1 = "Synthetic Aura", Value2 = "3" }, false);
        CheckStatement(engine, new CmdTargetAuraLessThan { Value1 = "Absent aura", Value2 = "1" }, true);
        CheckStatement(engine, new CmdTargetAuraGreaterThan { Value1 = "Synthetic Aura", Value2 = "2" }, true);
        CheckStatement(engine, new CmdTargetHealthLessThan { Value1 = "100", Value2 = "false" }, true);
        CheckStatement(engine, new CmdTargetHealthLessThan { Value1 = "99", Value2 = "false" }, false);
    }

    private static void CheckStatement(Bot engine, IBotCommand command, bool passes)
    {
        engine.Index = 1;
        command.Execute(engine).GetAwaiter().GetResult();
        Assert(engine.Index == (passes ? 1 : 2), "The compiled bridge changed legacy statement behavior: " + command.GetType().Name);
    }
}
