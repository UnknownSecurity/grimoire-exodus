using Grimoire.SkuaIntegration;
using Grimoire.SkuaScripting;
using Skua.Core.Backends;
using Skua.Core.Interfaces;
using Skua.Core.Models;
using Skua.Core.Models.Items;
using Skua.Core.Options;
using Skua.Core.Scripts;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// Host ici smoke testi: gercek oyun istemcisi/Flash olmadan GrimoireSkuaBackend +
// ScriptLoader + SkuaScriptRunner + SkuaScriptHost akisini dogrular.
// Mevcut smoke testleri gibi eski csc (/langversion:5) ile derlenebilecek sekilde yazilmistir.
internal static class SkuaHostSmoke
{
    private static int Main(string[] arguments)
    {
        string tempRoot = arguments.Length > 0 ? arguments[0] : Path.Combine(Path.GetTempPath(), "skua-host-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        string scriptsRoot = Path.Combine(tempRoot, "Scripts");
        string dataRoot = Path.Combine(tempRoot, "Data");
        Directory.CreateDirectory(scriptsRoot);
        Directory.CreateDirectory(dataRoot);

        try
        {
            VerifyBackendHeadless();
            VerifyFlashLimitation();
            VerifyHostFlow(scriptsRoot, dataRoot);
            VerifyCompileErrors(scriptsRoot, dataRoot);
            Console.WriteLine("SkuaHostSmoke: OK");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("SkuaHostSmoke FAILED: " + ex);
            return 1;
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    private static void VerifyBackendHeadless()
    {
        GrimoireSkuaBackend backend = new GrimoireSkuaBackend();
        Assert(backend.Player.State != null, "Player.State null olmamali.");
        Assert(backend.Player.State.Username != null, "Player.State.Username null olmamali.");
        Assert(backend.Map.State != null && backend.Map.State.Cells != null && backend.Map.State.Players != null, "Map.State guvenli varsayilan donmeli.");
        Assert(backend.Inventory.GetItems(InventoryKind.Inventory) != null, "Envanter listesi null olmamali.");
        Assert(backend.Inventory.GetItems(InventoryKind.Inventory).Count == 0, "Istemcisiz envanter bos olmali.");
        Assert(backend.Inventory.GetSlots(InventoryKind.Inventory) == 0, "Istemcisiz slot sayisi 0 olmali.");
        Assert(backend.Quests.GetTree() != null && backend.Quests.GetTree().Count == 0, "Istemcisiz quest agaci bos olmali.");
        Assert(backend.Monsters.GetMapMonsters() != null, "Canavar listesi null olmamali.");
        Assert(backend.Auras.GetAuras(true) != null, "Aura listesi null olmamali.");
        Assert(backend.Factions.GetFactions() != null, "Fraksiyon listesi null olmamali.");
        Assert(backend.Servers.CachedServers != null, "Sunucu listesi null olmamali.");
        Assert(backend.Accounts.GetAllAccounts() != null, "Hesap listesi null olmamali.");
        Assert(!backend.Combat.CounterAttackEnabled, "Provoke varsayilan kapali olmali.");
        Assert(backend.Skills.GetSkillCooldownRemaining(1) == 0, "Beceri bekleme suresi varsayilan 0 olmali.");
        Assert(!backend.Client.IsConnected, "Istemci yokken bagli sayilmamali.");

        // Istemcisiz komut cagrilari exception firlatmamali.
        backend.Client.SendPacket("%xt%smoke%", "String");
        backend.Client.SendClientPacket("%xt%smoke%", "str");
        backend.Client.SendMessage("smoke", "host", false);
        backend.Player.WalkTo(1, 2, 8);
        backend.Map.Jump("Enter", "Spawn", true, false);
        backend.Inventory.EquipItem(1);
        backend.Combat.CancelTarget();
        backend.Drops.Pickup("x");
        backend.Shops.Load(1);
        Assert(true, "Istemcisiz komutlar guvenli.");
    }

    private static void VerifyFlashLimitation()
    {
        ScriptInterface bot = new ScriptInterface(new GrimoireSkuaBackend());
        bool threw = false;
        try
        {
            bot.Flash.Call("GetGameObject");
        }
        catch (NotSupportedException)
        {
            threw = true;
        }
        Assert(threw, "Bot.Flash.Call bilincli NotSupportedException firlatmali.");
    }

    private static void VerifyHostFlow(string scriptsRoot, string dataRoot)
    {
        string marker = Path.Combine(dataRoot, "initializer-ran.txt");
        string helperPath = Path.Combine(scriptsRoot, "CoreHelper.cs");
        File.WriteAllText(helperPath, "public static class CoreHelper { public static string Tag() { return \"helper\"; } }");

        string scriptPath = Path.Combine(scriptsRoot, "SmokeScript.cs");
        string source = @"/*
name: Smoke Script
description: Host smoke testi
tags: smoke, host
*/
//cs_include Scripts/CoreHelper.cs
using System.IO;
using Skua.Core.Interfaces;
public class SmokeScript
{
    public static int InitializerRuns = RunInitializer();
    public static int RunInitializer()
    {
        File.WriteAllText(@""" + marker.Replace("\"", "\"\"") + @""", ""ran"");
        return 1;
    }
    public static Option<int> Qty = new Option<int>(""qty"", ""Miktar"", ""Kac adet"", 5);
    public IScriptInterface Bot => IScriptInterface.Instance;
    public void ScriptMain(IScriptInterface bot)
    {
        Bot.Log(""hello "" + CoreHelper.Tag() + "" "" + Bot.Config.Get<int>(""qty"") + "" cell="" + (Bot.Player.Cell ?? """") + "" init="" + InitializerRuns);
        Bot.Stop();
    }
}";
        File.WriteAllText(scriptPath, source);

        SkuaScriptHost host = new SkuaScriptHost(scriptsRoot, dataRoot);
        List<string> logs = new List<string>();
        host.LogReceived += delegate(string line) { lock (logs) { logs.Add(line); } };

        // 1) Meta + option okuma betigi CALISTIRMADAN yapilmali.
        ScriptLoadResult load = host.Prepare(scriptPath);
        Assert(load != null && load.Metadata != null, "Load sonucu/meta null olmamali.");
        Assert(load.Metadata.Name == "Smoke Script", "Meta adi okunmali: " + load.Metadata.Name);
        Assert(load.Metadata.Description == "Host smoke testi", "Meta aciklamasi okunmali.");
        Assert(load.Metadata.Tags.Contains("smoke"), "Meta etiketleri okunmali.");
        Assert(!File.Exists(marker), "Prepare/option okuma betigin statik initializer'ini CALISTIRMAMALI.");
        Assert(host.Config.Get<int>("qty") == 5, "Option varsayilani 5 olmali: " + host.Config.Get<int>("qty"));

        // 2) Secenek degistir + kaydet, yeni host oturumunda kayitli deger korunmali.
        IOption qtyOption = host.Config.Options.First(o => o.Name == "qty");
        host.SetOptionValue(qtyOption, 7);
        host.SaveOptions();
        Assert(host.Config.Get<int>("qty") == 7, "Secenek 7 olarak ayarlanmali.");

        SkuaScriptHost second = new SkuaScriptHost(scriptsRoot, dataRoot);
        second.Prepare(scriptPath);
        Assert(second.Config.Get<int>("qty") == 7, "Kayitli secenek yeni oturumda yuklenmeli: " + second.Config.Get<int>("qty"));
        Assert(!File.Exists(marker), "Ikinci Prepare da betigi calistirmamali.");

        // Ikinci host statik IScriptInterface.Instance ve LogSink'i devraldi; birincil host'u
        // yeniden hazirlayarak aktif oturumu ve kayitli secenegi geri al.
        host.Prepare(scriptPath);
        Assert(host.Config.Get<int>("qty") == 7, "Kayitli secenek birincil oturumda da yuklenmeli.");
        Assert(!File.Exists(marker), "Yeniden Prepare betigi calistirmamali.");

        // 3) Derleme (calistirmadan) ve calistirma.
        SkuaScriptBuildResult build = host.Compile();
        Assert(build.Success, "Betik derlenmeli: " + string.Join("; ", build.Errors));
        Assert(!File.Exists(marker), "Derleme betigi calistirmamali.");

        bool ok = host.RunAsync().GetAwaiter().GetResult();
        Assert(ok && host.LastError == null, "Calistirma basarili olmali: " + host.LastError);
        Assert(File.Exists(marker), "Calistirma statik initializer'i calistirmis olmali.");
        Assert(logs.Count == 1 && logs[0].StartsWith("hello helper 7"), "Log akisi beklenen satiri almali: " + string.Join(" | ", logs));
        Assert(host.Bot.ShouldExit, "Betik Bot.Stop cagirdigi icin ShouldExit true olmali.");
        Assert(!host.IsRunning, "Calistirma bitince IsRunning false olmali.");

        // 4) Durdurulmus oturumdan sonra tekrar calistirma temiz ShouldExit ile yeniden baslamali.
        bool secondOk = host.RunAsync().GetAwaiter().GetResult();
        Assert(secondOk && host.LastError == null, "Ikinci calistirma basarili olmali: " + host.LastError);
        Assert(logs.Count == 2, "Ikinci calistirma da log uretmeli: " + logs.Count);

        // 5) Durdurma isbirlikci: uzun suren betik Stop ile cikar.
        string loopPath = Path.Combine(scriptsRoot, "LoopScript.cs");
        File.WriteAllText(loopPath, @"using Skua.Core.Interfaces;
public class LoopScript
{
    public IScriptInterface Bot => IScriptInterface.Instance;
    public void ScriptMain(IScriptInterface bot)
    {
        int i = 0;
        while (!Bot.ShouldExit && i < 200)
        {
            Bot.Sleep(25);
            i++;
        }
        Bot.Log(""loop exit "" + Bot.ShouldExit);
    }
}");
        host.Prepare(loopPath);
        System.Threading.Tasks.Task<bool> running = host.RunAsync();
        System.Threading.Thread.Sleep(120);
        host.Stop();
        bool loopOk = running.GetAwaiter().GetResult();
        Assert(loopOk && host.LastError == null, "Dongu betigi Stop ile temiz cikmali: " + host.LastError);
        lock (logs)
        {
            Assert(logs.Count == 3 && logs[2] == "loop exit True", "Dongu betigi ShouldExit'i gormeli: " + string.Join(" | ", logs));
        }
    }

    private static void VerifyCompileErrors(string scriptsRoot, string dataRoot)
    {
        string badPath = Path.Combine(scriptsRoot, "BadScript.cs");
        File.WriteAllText(badPath, "public class BadScript { public void ScriptMain(Skua.Core.Interfaces.IScriptInterface bot) { this is not csharp } }");
        SkuaScriptRunner runner = new SkuaScriptRunner();
        SkuaScriptBuildResult build = runner.Compile(badPath, scriptsRoot);
        Assert(!build.Success, "Bozuk betik derlenmemeli.");
        Assert(build.Errors != null && build.Errors.Length > 0, "Derleme hatalari raporlanmali.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new Exception("Assertion failed: " + message);
    }
}
