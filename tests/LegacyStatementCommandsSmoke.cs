using AxShockwaveFlashObjects;
using Grimoire.Botting;
using Grimoire.Botting.Commands.Misc;
using Grimoire.Botting.Commands.Misc.Statements;
using Grimoire.Clients;
using Grimoire.Game;
using Grimoire.Game.Data;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class LegacyStatementCommandsSmoke
{
    [STAThread]
    private static int Main()
    {
        try
        {
            CheckSerialization();
            foreach (GameEngineKind kind in new[] { GameEngineKind.FlashActiveX, GameEngineKind.Ruffle }) CheckExecution(kind);
            Console.WriteLine("PASS: legacy statement metadata, round trips, comparison boundaries, fallbacks, variable expressions and client isolation on both engines.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error.GetBaseException().Message); return 1; }
    }

    private static void Assert(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

    private static void CheckSerialization()
    {
        Type[] types = { typeof(CmdMonstersLessThan), typeof(CmdPlayerAuraLessThan), typeof(CmdTargetAuraLessThan),
            typeof(CmdTargetAuraGreaterThan), typeof(CmdTargetHealthLessThan), typeof(CmdVarEqualVar) };
        foreach (Type type in types)
        {
            JObject fixture = new JObject(new JProperty("$type", type.FullName + ", Grimoire, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null"),
                new JProperty("Tag", "Synthetic tag"), new JProperty("Text", "Synthetic label"),
                new JProperty("Value1", "[synthetic]"), new JProperty("Value2", "false"));
            IBotCommand loaded = JsonConvert.DeserializeObject<IBotCommand>(fixture.ToString(), BotJson.CreateSettings());
            var statement = (StatementCommand)loaded;
            Assert(loaded.GetType() == type && statement.Tag == "Synthetic tag" && statement.Text == "Synthetic label"
                && statement.Value1 == "[synthetic]" && statement.Value2 == "false", "Legacy statement fields or type changed while loading.");
            IBotCommand reloaded = JsonConvert.DeserializeObject<IBotCommand>(JsonConvert.SerializeObject(loaded, BotJson.CreateSettings()), BotJson.CreateSettings());
            Assert(reloaded.GetType() == type && ((StatementCommand)reloaded).Value1 == statement.Value1
                && ((StatementCommand)reloaded).Value2 == statement.Value2, "A legacy statement changed during a round trip.");
        }
        Assert(new CmdTargetHealthLessThan().Value2 == "false", "An omitted no-target option did not keep its safe default.");
        try
        {
            JsonConvert.DeserializeObject<IBotCommand>("{'$type':'System.Diagnostics.Process, System'}", BotJson.CreateSettings());
            throw new InvalidOperationException("The bot binder accepted an unrelated framework type.");
        }
        catch (JsonSerializationException) { }
    }

    private static void CheckExecution(GameEngineKind kind)
    {
        var bridge = new StatementBridge { EngineValue = kind };
        var otherBridge = new StatementBridge { EngineValue = kind };
        using (var manager = new ClientSessionManager(2, true))
        {
            var session = new ClientSession("Synthetic statement client", bridge, new Bot());
            var other = new ClientSession("Synthetic independent client", otherBridge, new Bot());
            manager.Add(session); manager.Add(other);
            manager.SetActive(other);
            using (ClientSessionContext.Push(other)) Configuration.Tempvariable["owner"] = "other";
            using (ClientSessionContext.Push(session))
            {
                IBotEngine engine = session.BotEngine;
                engine.Configuration = new Configuration();
                for (int i = 0; i < 4; i++) engine.Configuration.Commands.Add(new CmdBlank());
                Configuration.Tempvariable["limit"] = "3";
                Configuration.Tempvariable["aura"] = "Synthetic Aura";
                Configuration.Tempvariable["owner"] = "first";

                bridge.Visible.Add(new Monster()); bridge.Visible.Add(new Monster());
                Check(engine, new CmdMonstersLessThan { Value1 = "[limit]" }, true);
                bridge.Visible.Add(new Monster());
                Check(engine, new CmdMonstersLessThan { Value1 = "3" }, false);
                bridge.Visible.Add(new Monster());
                Check(engine, new CmdMonstersLessThan { Value1 = "3" }, false);
                Assert(bridge.VisibleReads == 3, "The legacy monster statement did not use the live visible-monster collection.");

                Check(engine, new CmdPlayerAuraLessThan { Value1 = "[aura]", Value2 = "[limit]" }, true);
                bridge.SelfAuras = Auras(2.1);
                Check(engine, new CmdPlayerAuraLessThan { Value1 = "syntheticaura", Value2 = "3" }, false);
                bridge.SelfAuras = Auras(1.2);
                Check(engine, new CmdPlayerAuraLessThan { Value1 = "Synthetic Aura", Value2 = "3" }, true);
                bridge.SelfAuras = Auras(null);
                Check(engine, new CmdPlayerAuraLessThan { Value1 = "Synthetic Aura", Value2 = "1" }, false);
                Check(engine, new CmdPlayerAuraLessThan { Value1 = "Absent aura", Value2 = "1" }, true);

                bridge.TargetAuras = Auras(2.1);
                Check(engine, new CmdTargetAuraLessThan { Value1 = "[aura]", Value2 = "3" }, false);
                Check(engine, new CmdTargetAuraGreaterThan { Value1 = "[aura]", Value2 = "2" }, true);
                Check(engine, new CmdTargetAuraGreaterThan { Value1 = "[aura]", Value2 = "3" }, false);
                bridge.HasTarget = false;
                int before = bridge.TargetAuraReads;
                Check(engine, new CmdTargetAuraLessThan { Value1 = "[aura]", Value2 = "1" }, true);
                Check(engine, new CmdTargetAuraGreaterThan { Value1 = "[aura]", Value2 = "-1" }, true);
                Assert(bridge.TargetAuraReads == before, "A missing target still requested its aura collection.");

                var health = new CmdTargetHealthLessThan { Value1 = "100", Value2 = "FALSE" };
                Check(engine, health, false);
                health.Value2 = "true"; Check(engine, health, true);
                Assert(bridge.HealthReads == 0, "The no-target fallback requested target health.");
                bridge.HasTarget = true; bridge.TargetHealth = 100;
                Check(engine, health, true);
                bridge.TargetHealth = 101; Check(engine, health, false);
                bridge.TargetHealth = 99; Check(engine, health, true);
                health.Value1 = "[limit]"; bridge.TargetHealth = 4; Check(engine, health, false);

                Check(engine, new CmdVarEqualVar { Value1 = "[owner]", Value2 = "first" }, true);
                Check(engine, new CmdVarEqualVar { Value1 = "[owner]", Value2 = "First" }, false);
                Configuration.Tempvariable["nested"] = "[owner]";
                Check(engine, new CmdVarEqualVar { Value1 = "[nested]-suffix", Value2 = "first-suffix" }, true);
                Configuration.Tempvalues["integer"] = 4;
                Check(engine, new CmdVarEqualVar { Value1 = "[integer]*2+1", Value2 = "9" }, true);
                Check(engine, new CmdVarEqualVar { Value1 = "001", Value2 = "1" }, true);
                Check(engine, new CmdVarEqualVar { Value1 = "1+", Value2 = "1+" }, true);
                Check(engine, new CmdVarEqualVar { Value1 = "[unresolved]", Value2 = "literal" }, false);
                Configuration.Tempvariable["large"] = new string('x', 32769);
                Check(engine, new CmdVarEqualVar { Value1 = "[large]", Value2 = "[large]" }, true);
                string deep = new string('(', 100) + "1" + new string(')', 100);
                Check(engine, new CmdVarEqualVar { Value1 = deep, Value2 = "1" }, false);

                CultureInfo previous = CultureInfo.CurrentCulture;
                try
                {
                    System.Threading.Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
                    bridge.SelfAuras = Auras(2.1);
                    Check(engine, new CmdPlayerAuraLessThan { Value1 = "Synthetic Aura", Value2 = "3" }, false);
                }
                finally { System.Threading.Thread.CurrentThread.CurrentCulture = previous; }
                Assert(otherBridge.VisibleReads == 0 && otherBridge.HealthReads == 0 && otherBridge.TargetAuraReads == 0,
                    "Legacy statements read a newly selected client's state.");
            }
        }
    }

    private static JArray Auras(object value)
    {
        var aura = new JObject(new JProperty("nam", "Synthetic Aura"));
        if (value != null) aura["val"] = JToken.FromObject(value);
        return new JArray(aura);
    }

    private static void Check(IBotEngine engine, IBotCommand command, bool passes)
    {
        engine.Index = 1;
        command.Execute(engine).GetAwaiter().GetResult();
        Assert(engine.Index == (passes ? 1 : 2), "Unexpected legacy statement branch: " + command.GetType().Name);
    }

    private sealed class StatementBridge : IFlashBridge
    {
        internal GameEngineKind EngineValue;
        internal List<Monster> Visible = new List<Monster>();
        internal JArray SelfAuras = new JArray(), TargetAuras = new JArray();
        internal bool HasTarget = true;
        internal int TargetHealth = 100, VisibleReads, HealthReads, TargetAuraReads;
        public T Call<T>(string function, params object[] args)
        {
            if (function == "getGameObject") return GetGameObject<T>((string)args[0]);
            object value = null;
            if (function == "GetVisibleMonstersInCell") { VisibleReads++; value = Visible; }
            if (function == "HasTarget") value = HasTarget;
            return value == null ? default(T) : (T)value;
        }
        public T GetGameObject<T>(string path, T fallback = default(T))
        {
            object value = null;
            if (path == "world.myAvatar.dataLeaf.auras") value = SelfAuras;
            if (path == "world.myAvatar.target.dataLeaf.auras") { TargetAuraReads++; value = TargetAuras; }
            if (path == "world.myAvatar.target.dataLeaf.intHP") { HealthReads++; value = TargetHealth; }
            return value == null ? fallback : (T)value;
        }
        public GameEngineKind Engine { get { return EngineValue; } }
        public AxShockwaveFlash Control { get { return null; } }
        public Control HostControl { get { return null; } }
        public event Action<int> SwfLoadProgress;
        public event FlashBridgeCallHandler FlashCall;
        public event FlashBridgeErrorHandler FlashError;
        public T CallWithStringArguments<T>(string function, params string[] args) { return Call<T>(function, args); }
        public object Call(string function, Type type, params object[] args) { return null; }
        public string CallString(string function, params object[] args) { return Call<string>(function, args); }
        public string CallGameFunction(string path, params object[] args) { return null; }
        public string GetGameObject(string path) { return null; }
        public string GetGameObjectStatic(string path) { return null; }
        public void SetGameObject(string path, object value) { }
        public void LoadMovie(byte[] swf) { }
        public void Dispose() { SwfLoadProgress = null; FlashCall = null; FlashError = null; }
    }
}
