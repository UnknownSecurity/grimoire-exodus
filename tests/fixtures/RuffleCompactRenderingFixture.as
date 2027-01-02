package
{
    import flash.display.MovieClip;
    import flash.display.StageAlign;
    import flash.display.StageScaleMode;
    import flash.events.Event;
    import flash.events.MouseEvent;
    import flash.text.TextField;
    import flash.text.TextFormat;
    import grimoire.HostBridge;

    /** Synthetic text, thin vectors and input only. No game or account access. */
    public class RuffleCompactRenderingFixture extends MovieClip
    {
        private var lastClick:Object = {};
        public function RuffleCompactRenderingFixture()
        {
            stage.align = StageAlign.TOP_LEFT;
            stage.scaleMode = StageScaleMode.SHOW_ALL;
            HostBridge.addCallback("FixtureTheme", draw);
            HostBridge.addCallback("FixtureLastClick", function():String { return JSON.stringify(lastClick); });
            stage.addEventListener(MouseEvent.CLICK, function(event:MouseEvent):void {
                lastClick = {x:event.stageX, y:event.stageY};
            });
            draw(false);
            addEventListener(Event.ENTER_FRAME, ready);
        }
        private function ready(event:Event):void
        {
            removeEventListener(Event.ENTER_FRAME, ready);
            HostBridge.call("progress", 100);
            HostBridge.call("gameReady", JSON.stringify({protocol:1,ready:true,ruffle:true,byteLoaded:true,
                frameRate:stage.frameRate,assetBase:"https://game.aq.com/game/gamefiles/"}));
        }
        private function draw(light:Boolean):void
        {
            while (numChildren) removeChildAt(0);
            graphics.clear();
            graphics.beginFill(light ? 0xf4f4f4 : 0x20242c);
            graphics.drawRect(0, 0, 960, 550);
            graphics.endFill();
            for (var row:int = 0; row < 5; row++)
            {
                var text:TextField = new TextField();
                text.defaultTextFormat = new TextFormat("Arial", 12 + row * 3, light ? 0x20242c : 0xf4f4f4);
                text.text = "Synthetic UI text 0123456789 — Inventory / Quests / Skills";
                text.x = 30; text.y = 25 + row * 38; text.width = 900; text.height = 38;
                text.selectable = false; addChild(text);
            }
            graphics.lineStyle(1, 0x639ddd);
            for (var i:int = 0; i < 40; i++)
            {
                graphics.moveTo(40 + i * 20, 350);
                graphics.lineTo(50 + i * 20, 470);
            }
            graphics.lineStyle(1, 0x60c090);
            graphics.drawRect(440, 245, 80, 60);
            graphics.moveTo(470, 275); graphics.lineTo(490, 275);
            graphics.moveTo(480, 265); graphics.lineTo(480, 285);
        }
    }
}
