package grimoire.tools
{
    import flash.display.Stage;
    import flash.events.Event;
    import flash.utils.getTimer;
    import grimoire.HostBridge;

    // Off by default. No display, animation, gameplay or frame-cap mutation.
    public final class PerformanceProbe
    {
        private var game:Object;
        private var stage:Stage;
        private var generation:int;
        private var counts:Array;
        private var sum:Number = 0;
        private var minimum:Number = Number.POSITIVE_INFINITY, maximum:Number = 0;
        private var over:int = 0;
        private var stalls:int = 0;
        private var last:int, flushAt:int, started:int;
        private const bounds:Array = [1,4,8,12,16.667,20,25,33.334,40,50,66.667,100,200,500,1000,Number.POSITIVE_INFINITY];

        public function PerformanceProbe() { }

        public function setEnabled(game:Object, enabled:Boolean, generation:int):String
        {
            if (!enabled)
            {
                if (stage == null || this.generation != generation) return null;
                stage.removeEventListener(Event.ENTER_FRAME, onFrame);
                var result:String = batch();
                stage = null;
                return result;
            }
            if (stage != null) stage.removeEventListener(Event.ENTER_FRAME, onFrame);
            this.game = game; this.stage = game.stage; this.generation = generation;
            reset(); last = 0; started = getTimer(); flushAt = started + 1000;
            stage.addEventListener(Event.ENTER_FRAME, onFrame);
            return JSON.stringify({enabled:true, generation:generation});
        }

        private function reset():void
        {
            counts = [0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0]; sum = 0; over = 0; stalls = 0;
            minimum = Number.POSITIVE_INFINITY; maximum = 0;
        }

        private function onFrame(event:Event):void
        {
            var now:int = getTimer();
            if (last != 0)
            {
                var delta:int = now - last;
                if (delta >= 0)
                {
                    for (var i:int = 0; i < bounds.length; i++) if (delta <= bounds[i]) { counts[i]++; break; }
                    sum += delta;
                    minimum = Math.min(minimum, delta); maximum = Math.max(maximum, delta);
                    // getTimer is millisecond-resolution; allow 1 ms pacing quantization.
                    if (delta > 1000 / stage.frameRate + 1) over++;
                    if (delta > 100) stalls++;
                }
            }
            last = now;
            if (now >= flushAt)
            {
                HostBridge.call("performanceStats", batch());
                reset(); flushAt = now + 1000;
            }
            if (now - started >= 600000)
            {
                stage.removeEventListener(Event.ENTER_FRAME, onFrame); stage = null;
            }
        }

        private function batch():String
        {
            var known:Boolean = false, animations:Boolean = false, visible:Boolean = false;
            var players:int = 0, hidden:int = 0;
            try
            {
                known = game.world != null && typeof(game.world.showAnimations) == "boolean";
                if (known)
                {
                    animations = game.world.showAnimations; visible = game.world.visible;
                    for each (var avatar:Object in game.world.avatars)
                    {
                        if (avatar == null) continue;
                        if (avatar.dataLeaf == null || avatar.dataLeaf.strFrame == null)
                        { known = false; continue; }
                        // Compare cell state transiently; no cell/room identifier is exported.
                        if (String(avatar.dataLeaf.strFrame).toLowerCase() != String(game.world.strFrame).toLowerCase()) continue;
                        players++;
                        if (avatar.pMC == null) known = false;
                        else if (!avatar.isMyAvatar && !avatar.pMC.visible) hidden++;
                    }
                }
            }
            catch (error:Error) { known = false; }
            return JSON.stringify({kind:"stage", generation:generation, counts:counts, sumMs:sum,
                minMs:minimum == Number.POSITIVE_INFINITY ? 0 : minimum, maxMs:maximum,
                cap:stage.frameRate, overBudget:over, stalls:stalls, known:known, animations:animations,
                world:visible, players:players, hidden:hidden,
                quality:stage.quality, gameVersion:game.params.vars.sVersion,
                stageWidth:stage.stageWidth, stageHeight:stage.stageHeight});
        }
    }
}
