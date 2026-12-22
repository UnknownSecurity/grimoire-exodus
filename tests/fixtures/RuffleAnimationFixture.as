package
{
    import flash.display.MovieClip;
    import flash.display.Sprite;
    import flash.display.Shape;
    import flash.display.BlendMode;
    import flash.events.Event;
    import flash.filters.GlowFilter;
    import flash.filters.BlurFilter;
    import flash.utils.getTimer;
    import grimoire.HostBridge;

    /** Synthetic vectors only; no game assets, accounts or network requests. */
    public class RuffleAnimationFixture extends MovieClip
    {
        private var actors:Array = [], effects:Array = [];
        private var histogram:Vector.<int> = new Vector.<int>(1002, true);
        private var phase:int = 0, samples:int = 0, last:int = 0, started:int = 0;
        private var recording:Boolean = false;
        private var frozen:Boolean = false;
        private var avatarCount:int = 0, skillCount:int = 0;
        private var profileMode:String = "full";
        private var diagnostics:Boolean = false;
        private var scriptMs:int = 0, scriptMaxMs:int = 0, updates:int = 0, allocated:int = 0;
        private var allocationBudget:int = 0;
        private var retained:Array = new Array(16);
        public function RuffleAnimationFixture()
        {
            HostBridge.addCallback("GetBridgeStatus", status);
            HostBridge.addCallback("SetFrameRate", function(value:int):String { stage.frameRate = value; return status(); });
            HostBridge.addCallback("FixtureConfigure", configure);
            HostBridge.addCallback("FixtureSetProfileMode", setProfileMode);
            HostBridge.addCallback("FixtureBegin", function():void {
                for(var i:int=0;i<histogram.length;i++) histogram[i]=0;
                samples=0; phase=0; last=0; scriptMs=0; scriptMaxMs=0; updates=0; allocated=0;
                started=getTimer(); recording=true; frozen=false;
            });
            HostBridge.addCallback("FixtureFreeze", function():void { recording=false; frozen=true; phase=30; updateScene(); });
            HostBridge.addCallback("FixtureEnd", function():String {
                recording=false;
                var bins:Array=[];
                for(var i:int=0;i<histogram.length;i++) bins[i]=histogram[i];
                return JSON.stringify({protocol:1,scenario:"synthetic-vector-skills-v1",avatars:avatarCount,skills:skillCount,
                    animationsOn:profileMode!="static-render",playersVisible:profileMode!="script-only",stageCap:stage.frameRate,stageQuality:stage.quality,
                    profileMode:profileMode,diagnosticsEnabled:diagnostics,scriptWorkMs:scriptMs,scriptWorkMaxMs:scriptMaxMs,
                    scriptUpdates:updates,allocationObjects:allocated,allocationObjectsPerUpdate:allocationBudget,
                    elapsedMs:getTimer()-started,samples:samples,histogram:bins});
            });
            addEventListener(Event.ENTER_FRAME, tick);
            addEventListener(Event.ENTER_FRAME, ready);
        }
        private function ready(event:Event):void
        {
            removeEventListener(Event.ENTER_FRAME,ready);
            HostBridge.call("progress",100); HostBridge.call("gameReady",status());
        }
        private function status():String
        {
            var ruffle:Boolean = String(loaderInfo.parameters.grimoireRuffle) == "1";
            return JSON.stringify({protocol:1,ready:true,ruffle:ruffle,byteLoaded:ruffle,frameRate:stage.frameRate,
                assetBase:"https://game.aq.com/game/gamefiles/"});
        }
        private function configure(avatars:int, skills:int):void
        {
            if(avatars<1 || avatars>100 || skills<1 || skills>200) throw new ArgumentError("Bounded scene required.");
            while(numChildren) removeChildAt(0);
            actors=[]; effects=[]; avatarCount=avatars; skillCount=skills; phase=0;
            stage.quality="high";
            for(var i:int=0;i<avatars;i++) {
                var actor:Sprite=new Sprite();
                actor.graphics.beginFill(0x497fc4); actor.graphics.drawRoundRect(-11,-30,22,40,8); actor.graphics.endFill();
                actor.graphics.beginFill(0xe5bca0); actor.graphics.drawCircle(0,-38,11); actor.graphics.endFill();
                actor.graphics.lineStyle(3,0xddddff); actor.graphics.moveTo(14,-24); actor.graphics.lineTo(25,-57);
                actor.x=35+(i%12)*76; actor.y=95+int(i/12)*85; addChild(actor); actors.push(actor);
            }
            for(i=0;i<skills;i++) {
                var effect:Sprite=new Sprite(), clip:Shape=new Shape(), mask:Shape=new Shape();
                clip.graphics.lineStyle(3,0xc58aff,.7); clip.graphics.drawCircle(0,0,23);
                clip.graphics.beginFill(0x59d9ff,.3); clip.graphics.drawEllipse(-30,-9,60,18); clip.graphics.endFill();
                effect.addChild(clip);
                if(i%4==0) { mask.graphics.beginFill(0xffffff); mask.graphics.drawRect(-25,-25,42,50); mask.graphics.endFill(); effect.addChild(mask); clip.mask=mask; }
                if(i%3==0) effect.filters=[new GlowFilter(0x9c52ff,.7,8,8,2)];
                else if(i%5==0) effect.filters=[new BlurFilter(3,3,1)];
                effect.blendMode=i%2==0?BlendMode.ADD:BlendMode.NORMAL;
                effect.x=45+(i%12)*76; effect.y=100+int((i%72)/12)*70;
                addChild(effect); effects.push(effect);
            }
        }
        private function tick(event:Event):void
        {
            var now:int=getTimer();
            if(frozen) return;
            if(recording && last!=0) { histogram[Math.min(1001,Math.max(0,now-last))]++; samples++; }
            last=now; phase++;
            var before:int=diagnostics?getTimer():0;
            if(profileMode!="static-render") updateScene();
            if(profileMode=="allocation-pressure") {
                var batch:Array=[];
                for(var j:int=0;j<allocationBudget;j++) batch[j]={index:j,phase:phase,payload:[j,phase,j+phase,phase-j]};
                retained[phase%16]=batch;
                if(recording) allocated+=allocationBudget;
            }
            if(recording && diagnostics) {
                var elapsed:int=getTimer()-before; scriptMs+=elapsed; scriptMaxMs=Math.max(scriptMaxMs,elapsed); updates++;
            }
        }
        private function setProfileMode(mode:String, objects:int, enabled:Boolean):void
        {
            if(mode!="full" && mode!="script-only" && mode!="static-render" && mode!="no-filters" && mode!="no-masks"
                && mode!="normal-blend" && mode!="allocation-pressure") throw new ArgumentError("Unknown profiling mode.");
            if(objects<0 || objects>512 || (mode=="allocation-pressure" && objects==0)) throw new ArgumentError("Bounded allocation budget required.");
            profileMode=mode; diagnostics=enabled; allocationBudget=mode=="allocation-pressure"?objects:0;
            for(var i:int=0;i<actors.length;i++) actors[i].visible=mode!="script-only";
            for(i=0;i<effects.length;i++) {
                var effect:Sprite=effects[i]; effect.visible=mode!="script-only";
                if(mode=="no-filters") effect.filters=[];
                if(mode=="normal-blend") effect.blendMode=BlendMode.NORMAL;
                if(mode=="no-masks" && effect.numChildren>1) {
                    effect.getChildAt(0).mask=null; effect.getChildAt(1).visible=false;
                }
            }
            if(mode=="static-render") { phase=30; updateScene(); }
        }
        private function updateScene():void
        {
            for(var i:int=0;i<actors.length;i++) actors[i].rotation=Math.sin((phase+i)*.055)*5;
            for(i=0;i<effects.length;i++) {
                effects[i].rotation=(phase*4+i*13)%360;
                effects[i].scaleX=effects[i].scaleY=.65+.4*(1+Math.sin((phase+i)*.07));
                effects[i].alpha=.5+.5*Math.abs(Math.sin((phase+i)*.04));
            }
        }
    }
}
