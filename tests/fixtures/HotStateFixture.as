package
{
    import flash.display.MovieClip;
    import flash.events.Event;
    import grimoire.Root;
    import grimoire.HostBridge;
    import grimoire.game.Player;
    import grimoire.game.Skill;
    import grimoire.tools.HotState;

    public class HotStateFixture extends MovieClip
    {
        private var game:FixtureGame;
        public function HotStateFixture()
        {
            game = new FixtureGame(); Root.Game = game; Root.isLoggedIn = true; addChild(game);
            HostBridge.addCallback("GetHotState", HotState.snapshot);
            HostBridge.addCallback("ApplyHotOption", HotState.applyOption);
            HostBridge.addCallback("getGameObject", Root.getGameObject);
            HostBridge.addCallback("HasTarget", Player.hasTarget);
            HostBridge.addCallback("GetVisibleMonstersInCell", function():String { return JSON.stringify([{},{}]); });
            game.world.myAvatar.dataLeaf.auras = [{nam:"Synthetic Aura",val:2.1}];
            game.world.monsters[1].dataLeaf.auras = [{nam:"Synthetic Aura",val:2.1}];
            HostBridge.addCallback("Health", Player.health);
            HostBridge.addCallback("HealthMax", Player.maxHealth);
            HostBridge.addCallback("GetSupportTarget", Player.supportTarget);
            HostBridge.addCallback("AttackSupportTarget", Player.attackSupportTarget);
            HostBridge.addCallback("UseSupportSkills", Skill.supportSkills);
            HostBridge.addCallback("FixtureSkillCalls", function():String { return JSON.stringify(game.world.skillCalls.join(",")); });
            HostBridge.addCallback("FixtureSkillCooldown", function():void { game.world.GCD = 600000; game.world.GCDTS = new Date().getTime(); });
            HostBridge.addCallback("FixtureModalCalls", function():int { return game.modalCalls; });
            HostBridge.addCallback("FixtureWorldVisible", function():Boolean { return game.world.visible; });
            HostBridge.addCallback("FixtureTarget", function(id:String):void {
                game.world.myAvatar.dataLeaf.intState = 2;
                game.world.myAvatar.target = id == "17" ? game.world.monsters[0] : id == "18" ? game.world.monsters[1] : null;
            });
            HostBridge.addCallback("FixtureTargetDead", function():void { game.world.monsters[1].dataLeaf.intHP = 0; });
            HostBridge.addCallback("FixtureHealth", function(hp:int):void { game.world.myAvatar.dataLeaf.intHP = hp; });
            HostBridge.addCallback("FixtureLoading", function(value:Boolean):void { game.world.mapLoadInProgress = value; });
            HostBridge.addCallback("FixtureConnected", function(value:Boolean):void { game.sfc.isConnected = value; });
            HostBridge.addCallback("FixtureHideWorld", function():void { game.world.visible = false; });
            HostBridge.addCallback("FixtureStats", function():String { return JSON.stringify({animations:game.world.animationWrites,speed:game.world.speedWrites}); });
            addEventListener(Event.ENTER_FRAME, ready);
        }
        private function ready(event:Event):void
        {
            removeEventListener(Event.ENTER_FRAME, ready);
            HostBridge.call("progress",100);
            HostBridge.call("gameReady",JSON.stringify({protocol:1,ready:true,
                ruffle:String(loaderInfo.parameters.grimoireRuffle) == "1",byteLoaded:true,hotStateProtocol:1,
                frameRate:stage.frameRate,assetBase:"https://game.aq.com/game/gamefiles/"}));
        }
    }
}
import flash.display.MovieClip;
dynamic class FixtureGame extends MovieClip
{
    public var world:FixtureWorld = new FixtureWorld();
    public var sfc:Object = {isConnected:true};
    public var userPreference:Object = {data:{}};
    public var mcExtSWF:MovieClip = new MovieClip();
    public var mcConnDetail:Object = {};
    public var modalCalls:int;
    public function showMessageBox(text:String, callback:Object):void { modalCalls++; }
    public var ui:Object = {mcInterface:{actBar:{getChildByName:function(name:String):Object { return {actObj:{skillLock:false}}; }}}};
    public function FixtureGame() { addChild(world); addChild(mcExtSWF); }
}
dynamic class FixtureWorld extends MovieClip
{
    public function FixtureWorld() { }
    public var myAvatar:Object = {dataLeaf:{intHP:70,intHPMax:100,intMP:50,intMPMax:60,intState:1,sta:{$tha:0}},target:null};
    public var actions:Object = {active:[
        {index:0,auto:true,tgt:"h",mp:0,isOK:true,cd:0,ts:0},
        {index:1,auto:false,tgt:"h",mp:0,isOK:false,cd:0,ts:0},
        {index:2,auto:false,tgt:"h",mp:1000,isOK:true,cd:0,ts:0},
        {index:3,auto:false,tgt:"h",mp:5,isOK:true,cd:600000,OldCD:0,ts:new Date().getTime()},
        {index:4,auto:false,tgt:"h",mp:5,isOK:true,cd:0,ts:0}]};
    public var GCDTS:Number = 0, GCD:Number = 0;
    public var autoActionTimer:Object = {running:false};
    public var skillCalls:Array = [];
    public function testAction(skill:Object):void { skillCalls.push(skill.index); if (skill.auto) autoActionTimer.running = true; }
    public var monsters:Array = [
        {uid:17,objData:{strMonName:"Duplicate"},dataLeaf:{intHP:100,intState:1},pMC:{}},
        {uid:18,objData:{strMonName:"Duplicate"},dataLeaf:{intHP:100,intState:1},pMC:{}}
    ];
    public var strFrame:String = "Arena";
    public function getMonstersByCell(cell:String):Array { return monsters; }
    public function setTarget(target:Object):void { myAvatar.target = target; }
    public function approachTarget():void { }
    public function cancelAutoAttack():void { }
    public var mapLoadInProgress:Boolean = false;
    public var animationWrites:int = 0, speedWrites:int = 0;
    private var animations:Boolean = true;
    private var speed:int = 8;
    public function get showAnimations():Boolean { return animations; }
    public function set showAnimations(value:Boolean):void { animations = value; animationWrites++; }
    public function get WALKSPEED():int { return speed; }
    public function set WALKSPEED(value:int):void { speed = value; speedWrites++; }
}
