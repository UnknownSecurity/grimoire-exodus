package {
    import flash.display.MovieClip;
    import flash.display.Sprite;
    import flash.events.Event;
    import flash.utils.getTimer;
    import grimoire.HostBridge;
    [SWF(width="960", height="550", frameRate="60")]
    public class NativeRuntimeFixture extends MovieClip {
        private var actors:Array = [];
        private var frames:int = 0;
        private var began:int;
        public function NativeRuntimeFixture() {
            HostBridge.addCallback("FixtureDensity", density);
            HostBridge.addCallback("FixtureStats", stats);
            HostBridge.addCallback("FixtureEcho", function(value:Object):Object { return value; });
            addEventListener(Event.ENTER_FRAME, tick);
        }
        private function density(count:int):void {
            while (numChildren > 0) removeChildAt(numChildren - 1);
            actors = [];
            for (var i:int=0; i<count; i++) {
                var actor:Sprite = new Sprite();
                for (var part:int=0; part<12; part++) {
                    actor.graphics.beginFill((i*17131+part*3557)&0xffffff, part<8 ? 1 : 0.35);
                    actor.graphics.drawRoundRect((part%4)*7, int(part/4)*9, 14, 20, 5, 5);
                    actor.graphics.endFill();
                }
                addChild(actor); actors.push(actor);
            }
        }
        private function stats():String { return JSON.stringify({frames:frames,elapsed:getTimer()-began,actors:actors.length}); }
        private function tick(event:Event):void {
            if (frames == 0) {
                began=getTimer(); stage.frameRate=60;
                HostBridge.call("gameReady", JSON.stringify({protocol:1,ready:true,
                    ruffle:String(loaderInfo.parameters.grimoireRuffle)=="1",byteLoaded:true,
                    frameRate:stage.frameRate,assetBase:"https://game.aq.com/game/gamefiles/"}));
            }
            frames++;
            for (var i:int=0; i<actors.length; i++) {
                var actor:Sprite=actors[i];
                actor.x=(i*71+frames*2)%900;
                actor.y=(i*43)%470+Math.sin((frames+i)*0.04)*15;
                actor.rotation=Math.sin((frames+i)*0.015)*10;
                actor.alpha=0.6+0.4*Math.cos((frames+i)*0.01);
            }
        }
    }
}
