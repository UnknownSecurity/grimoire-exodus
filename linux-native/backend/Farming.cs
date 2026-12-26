using Newtonsoft.Json.Linq;

namespace Grimoire.Native;

public sealed partial class BotEngine
{
    private readonly object dropLock=new();
    private readonly Dictionary<int,(string name,bool ac)> knownDrops=new();
    public void ReceiveDrops(string session,JArray drops){
        if(drops==null||drops.Count>128)throw new InvalidOperationException("Invalid drop batch.");
        lock(dropLock){if(!IsSessionActive(session))return;var run=current;
            foreach(var item in drops){int id=Integer(item["id"]);string name=item["name"]?.ToString()??"";if(id<=0||name.Length>256)throw new InvalidOperationException("Invalid drop metadata.");
                if(Boolean(item["removed"])){string received=knownDrops.TryGetValue(id,out var previous)?previous.name:name;if(run!=null&&!run.Finished&&!run.Cancellation.IsCancellationRequested&&run.Config.NotifyItemOnPickup&&run.Config.Items.Any(candidate=>Same(candidate,received)))Notice("A configured item was picked up.");knownDrops.Remove(id);run?.Drops.Remove(id);run?.Retries.TryRemove("pickup-"+id,out _);run?.Retries.TryRemove("notice-"+id,out _);continue;}
                if(knownDrops.Count>=512&&!knownDrops.ContainsKey(id)){if(run!=null){run.Failure="Drop tracking exceeded its bounded capacity.";run.Cancellation.Cancel();}throw new InvalidOperationException("Drop tracking overflow.");}
                knownDrops[id]=(name,Boolean(item["ac"]));if(run!=null&&run.Session==session&&!run.Finished&&!run.Drops.ContainsKey(id))run.Drops[id]=(name,Boolean(item["ac"]),run.Clock.ElapsedMilliseconds,-10000);
            }
        }
    }
    private bool HasServices(Grimoire.Botting.Configuration config)=>config.Quests.Count>0||config.Drops.Count>0||config.Boosts.Count>0||config.NotifyUponDrop.Count>0||config.EnablePickup||config.EnablePickupAll||config.EnablePickupAcTagged||config.EnableRejection||config.RestIfHp||config.RestIfMp||config.ProvokeMonsters||config.ProvokeAllMonster||config.AFK||config.AutoSaveState||config.EnemyMagnet||config.Untarget||config.SkipCutscenes||config.LagKiller||config.InfiniteAttackRange||config.DisableAnimations||config.HidePlayers||config.WalkSpeed>0||config.UnbankOnStart||config.BankOnStop||config.AutoRelogin;
    private async Task InitializeFarm(Run run){
        lock(dropLock)foreach(var item in knownDrops)run.Drops[item.Key]=(item.Value.name,item.Value.ac,0,-10000);
        if(!HasServices(run.Config)&&!run.Config.Commands.Any(NeedsGame))return;
        run.UsedGame=true;run.Server=Field(Record(run.Config.Server),"sName","Name");
        if(Truth(await Call(run,"IsLoggedIn"))&&string.IsNullOrWhiteSpace(run.Server))run.Server=(await Call(run,"GetServerName"))?.ToString()??"";
        await Connected(run);if(run.Config.UnbankOnStart)await BankList(run,false);
        run.BotCell=(await Call(run,"Cell")).ToString();run.BotPad=(await Call(run,"Pad")).ToString();
        if(run.Config.Commands.Any(command=>command.GetType().Name=="CmdBuyBack"))await Call(run,"native.buybackReady");
    }
    private async Task Connected(Run run){
        if(!run.RelogRequested&&Truth(await Call(run,"IsLoggedIn"))){if(Integer(await Call(run,"State"))==0){await Call(run,"SetSpawnPoint");await Until(run,async()=>Integer(await Call(run,"State"))>0);if(run.Config.RestartUponDeath){run.Index=0;run.RecoveryEpoch++;}}return;}
        if(!run.Config.AutoRelogin&&!run.RelogRequested)throw new InvalidOperationException("The captured client disconnected.");
        string configured=Field(Record(run.Config.Server),"sName","Name");if(!string.IsNullOrWhiteSpace(configured))run.Server=configured;
        if(string.IsNullOrWhiteSpace(run.Server))throw new InvalidOperationException("Configure a server before native relogin.");
        run.Recovering=true;
        try{
            do{
                if(run.RelogRequested&&Truth(await Call(run,"IsLoggedIn")))await Call(run,"Logout");
                await Delay(run,run.Config.RelogDelay);
                if(!await WaitFor(run,async()=>Truth(await Call(run,"LoginLabel")),15000))throw new TimeoutException();
                await Call(run,"Login"); // Reuses credentials already captured inside the SWF; no password readback.
                if(!await WaitFor(run,async()=>Truth(await Call(run,"AreServersLoaded")),15000)){if(!run.Config.RelogRetryUponFailure)throw new TimeoutException();continue;}
                await Call(run,"Connect",run.Server);
                if(await WaitFor(run,async()=>Truth(await Call(run,"IsLoggedIn")),15000)){run.RelogRequested=false;run.Index=0;run.Epoch++;run.RecoveryEpoch++;return;}
                if(!run.Config.RelogRetryUponFailure)throw new TimeoutException();
            }while(!run.Cancellation.IsCancellationRequested);
        }finally{run.Recovering=false;}
    }
    private async Task Rest(Run run,bool full){var token=Token(run);await run.RestLock.WaitAsync(token);try{await run.Effects.WaitAsync(token);try{run.RestGate=new(TaskCreationOptions.RunContinuationsAsynchronously);run.Resting=true;}finally{run.Effects.Release();}restContext.Value=true;await ActionReady(run,"rest");if(run.Config.ExitCombatBeforeRest)await MoveOut(run);await Call(run,"Rest");if(full)await Until(run,async()=>Numeric(await Call(run,"Health"))>=Numeric(await Call(run,"HealthMax"))&&Numeric(await Call(run,"Mana"))>=Numeric(await Call(run,"ManaMax")));}finally{restContext.Value=false;run.Resting=false;run.RestGate.TrySetResult();run.RestLock.Release();}}
    private async Task BankList(Run run,bool toBank){
        foreach(string name in run.Config.Items){var item=(await Items(run)).FirstOrDefault(item=>Same(ItemName(item),name));if(toBank&&(item==null||Boolean(FieldToken(item,"bEquip","IsEquipped"))||Field(item,"sType","Category")=="Class"||ItemName(item)=="Treasure Potion"))continue;if(!toBank&&item!=null)continue;await Bank(run,name,!toBank);await Delay(run,70);}
    }
    private async Task GetDrop(Run run,string name){int id;lock(dropLock)id=run.Drops.FirstOrDefault(item=>Same(item.Value.name,name)).Key;if(id==0||!Truth(await Call(run,"HasDrop",name)))return;await Call(run,"AcceptDrop",id);await Until(run,async()=>!Truth(await Call(run,"HasDrop",name)));lock(dropLock){run.Drops.Remove(id);knownDrops.Remove(id);}}
    private async Task ApplyOptions(Run run){
        var config=run.Config;
        foreach(var option in new[]{("SetInfiniteRange",config.InfiniteAttackRange),("DisableAnimations",config.DisableAnimations),("DestroyPlayers",config.HidePlayers),("SetLagKiller",!config.LagKiller)}){
            if(run.Applied.TryGetValue(option.Item1,out var previous)&&Equals(previous,option.Item2))continue;
            if(!run.Applied.ContainsKey(option.Item1)&&option.Item2==(option.Item1=="SetLagKiller"))continue;
            await Call(run,option.Item1,option.Item2);run.Applied[option.Item1]=option.Item2;
        }
        if(config.WalkSpeed>0&&(!run.Applied.TryGetValue("SetWalkSpeed",out var speed)||!Equals(speed,config.WalkSpeed))){await Call(run,"SetWalkSpeed",config.WalkSpeed);run.Applied["SetWalkSpeed"]=config.WalkSpeed;}
    }
    private async Task MaintainFarm(Run run){
        try{while(!run.ServiceCancellation.IsCancellationRequested){
            serviceEpoch.Value=run.Epoch;
            try{
                if(!HasServices(run.Config)&&!run.PacketSpam){await Delay(run,250);continue;}
                if(run.Recovering||run.RelogRequested||!Truth(await Call(run,"IsLoggedIn"))){await Delay(run,250);continue;}
                await ApplyOptions(run);var config=run.Config;
                if(config.RestIfHp&&Numeric(await Call(run,"Health"))/Math.Max(1,Numeric(await Call(run,"HealthMax")))*100<=config.RestHp||config.RestIfMp&&Numeric(await Call(run,"Mana"))/Math.Max(1,Numeric(await Call(run,"ManaMax")))*100<=config.RestMp)await Rest(run,true);
                foreach(var boost in config.Boosts)await Boost(run,Record(boost));
                foreach(var quest in config.Quests){string id=Field(Record(quest),"QuestID","Id");try{await LoadQuest(run,id);if(Truth(await Call(run,"CanComplete",id)))await CompleteQuest(run,id,Field(Record(quest),"ItemId","ItemID"));if(!Truth(await Call(run,"IsInProgress",id)))await AcceptQuest(run,id);}catch(TimeoutException){if(config.RelogUponQuestFailure){run.RelogRequested=true;break;}throw;}}
                KeyValuePair<int,(string name,bool ac,long seen,long attempted)>[] drops;lock(dropLock)drops=run.Drops.ToArray();
                int admittedPickups=0;
                foreach(var drop in drops){
                    if(!Truth(await Call(run,"HasDrop",drop.Value.name))){lock(dropLock){run.Drops.Remove(drop.Key);knownDrops.Remove(drop.Key);run.Retries.TryRemove("pickup-"+drop.Key,out _);run.Retries.TryRemove("notice-"+drop.Key,out _);}continue;}
                    if(config.NotifyUponDrop.Any(name=>Same(name,drop.Value.name))&&run.Retries.TryAdd("notice-"+drop.Key,1))Notice("A configured notification drop is available.");
                    bool pickup=config.EnablePickupAll||config.EnablePickup&&config.Drops.Any(name=>Same(name,drop.Value.name))||config.EnablePickupAcTagged&&drop.Value.ac;
                    long now=run.Clock.ElapsedMilliseconds;if(!pickup||admittedPickups>=4||now-drop.Value.seen<config.DropDelay||now-drop.Value.attempted<2000)continue;
                    if(run.Retries.GetValueOrDefault("pickup-"+drop.Key)>=5)continue;
                    admittedPickups++;await Call(run,"AcceptDrop",drop.Key);int attempts=0;lock(dropLock){if(run.Drops.TryGetValue(drop.Key,out var current)){run.Drops[drop.Key]=(current.name,current.ac,current.seen,now);attempts=run.Retries.AddOrUpdate("pickup-"+drop.Key,1,(_,count)=>count+1);}}if(attempts==5)Notice("A pickup was not confirmed after bounded retries. Review inventory capacity.");
                }
                if(config.EnableRejection)await Call(run,"RejectDrop",string.Join(',',config.Drops).ToLowerInvariant());
                if(config.ProvokeMonsters)await Call(run,"SetProvokeMonsters");
                if(config.ProvokeAllMonster){string packet=run.ProvokePacket;if(packet.Length==0||packet.Contains("MonMapID")){var monsters=Rows(await Call(run,"MonstersInMap"));packet="%xt%zm%aggroMon%"+(await Call(run,"RoomId"))+"%"+string.Join('%',monsters.Take(128).Select(monster=>Field(monster,"MonMapID","id")))+"%";}await Call(run,"native.sendServerPacket",await Packet(run,packet));}
                if(config.EnemyMagnet)await Call(run,"SetEnemyMagnet");if(config.Untarget)await Call(run,"CancelTargetSelf");
                if(config.SkipCutscenes)await Call(run,"SetSkipCutscenes",run.BotCell,run.BotPad);
                if(config.AFK&&config.AutoRelogin&&Truth(await Call(run,"IsAfk"))){run.RelogRequested=true;continue;}
                if(config.AutoSaveState&&run.Clock.ElapsedMilliseconds-run.LastSave>=300000){string username=(await Call(run,"Username")).ToString();await Call(run,"native.sendServerPacket","%xt%zm%whisper%1%Save State%"+username+"%");run.LastSave=run.Clock.ElapsedMilliseconds;}
                if(run.PacketSpam&&run.Clock.ElapsedMilliseconds-run.LastPacket>=Math.Max(100,run.SpamDelay)){await Call(run,"native.sendServerPacket",await Packet(run,run.SpamPacket));run.LastPacket=run.Clock.ElapsedMilliseconds;}
            }catch(ServiceChangedException){}catch(OperationCanceledException)when(run.ServiceCancellation.IsCancellationRequested){return;}catch(Exception)when(run.Config.AutoRelogin&&!run.Cancellation.IsCancellationRequested){run.RelogRequested=true;}
            await Delay(run,250);
        }}catch(OperationCanceledException)when(run.Cancellation.IsCancellationRequested||run.ServiceCancellation.IsCancellationRequested){}
        catch{run.Failure="A farming service stopped after a game or transaction failure.";run.Cancellation.Cancel();run.Gate.TrySetCanceled();}
        finally{serviceEpoch.Value=null;}
    }
    private async Task CleanupFarm(Run run){
        if(!run.UsedGame)return;
        using var timeout=new CancellationTokenSource(5000);var cleanup=new Run{Session=run.Session,Config=run.Config,Cancellation=timeout};cleanup.Gate.TrySetResult();
        try{foreach(var option in run.Applied.Where(item=>item.Key!="SetWalkSpeed"))await Call(cleanup,option.Key,option.Key=="SetLagKiller");if(run.Config.BankOnStop&&Truth(await Call(cleanup,"IsLoggedIn")))await BankList(cleanup,true);}catch{Notice("Farming cleanup could not fully complete before its deadline.");}finally{cleanup.Effects.Dispose();}
    }
}
