package
{
    import flash.display.MovieClip;
    import flash.events.Event;
    import grimoire.Root;
    import grimoire.HostBridge;
    import grimoire.game.Player;
    import grimoire.tools.HotState;

    public class HotStateFixture extends MovieClip
    {
        private var game:FixtureGame;
        public function HotStateFixture()
        {
            game = new FixtureGame(); Root.Game = game; Root.isLoggedIn = true; addChild(game);
            HostBridge.addCallback("GetHotState", HotState.snapshot);
            HostBridge.addCallback("ApplyHotOption", HotState.applyOption);
            HostBridge.addCallback("Health", Player.health);
            HostBridge.addCallback("HealthMax", Player.maxHealth);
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
    public function FixtureGame() { addChild(world); addChild(mcExtSWF); }
}
dynamic class FixtureWorld extends MovieClip
{
    public function FixtureWorld() { }
    public var myAvatar:Object = {dataLeaf:{intHP:70,intHPMax:100,intMP:50,intMPMax:60,intState:1},target:null};
    public var mapLoadInProgress:Boolean = false;
    public var animationWrites:int = 0, speedWrites:int = 0;
    private var animations:Boolean = true;
    private var speed:int = 8;
    public function get showAnimations():Boolean { return animations; }
    public function set showAnimations(value:Boolean):void { animations = value; animationWrites++; }
    public function get WALKSPEED():int { return speed; }
    public function set WALKSPEED(value:int):void { speed = value; speedWrites++; }
}
