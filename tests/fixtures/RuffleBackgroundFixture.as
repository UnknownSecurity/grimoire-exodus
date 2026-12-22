package
{
    import flash.display.MovieClip;
    import flash.events.Event;
    import flash.events.TimerEvent;
    import flash.events.ProgressEvent;
    import flash.events.IOErrorEvent;
    import flash.events.SecurityErrorEvent;
    import flash.net.Socket;
    import flash.utils.Timer;
    import grimoire.HostBridge;

    public class RuffleBackgroundFixture extends MovieClip
    {
        private var frames:int = 0;
        private var ticks:int = 0;
        private var sent:int = 0;
        private var received:int = 0;
        private var failures:int = 0;
        private var pending:String = "";
        private var socket:Socket = new Socket();
        private var clock:Timer = new Timer(100);
        public function RuffleBackgroundFixture()
        {
            HostBridge.addCallback("GetBridgeStatus", status);
            HostBridge.addCallback("SetFrameRate", function(value:int):String { stage.frameRate = value; return status(); });
            HostBridge.addCallback("FixtureState", function():String {
                return JSON.stringify({frames:frames,ticks:ticks,sent:sent,received:received,failures:failures,connected:socket.connected});
            });
            HostBridge.addCallback("FixtureConnect", function():void { socket.connect("127.0.0.1",41000); });
            HostBridge.addCallback("FixtureBurst", function(count:int):void { for(var i:int=0;i<count;i++) HostBridge.call("debug",i); });
            socket.addEventListener(IOErrorEvent.IO_ERROR, function(event:Event):void { failures++; });
            socket.addEventListener(SecurityErrorEvent.SECURITY_ERROR, function(event:Event):void { failures++; });
            socket.addEventListener(ProgressEvent.SOCKET_DATA, function(event:Event):void {
                pending += socket.readUTFBytes(socket.bytesAvailable);
                var end:int;
                while((end = pending.indexOf("\n")) >= 0) {
                    if(pending.substring(0,end) != String(received)) failures++;
                    received++; pending = pending.substring(end+1);
                }
            });
            clock.addEventListener(TimerEvent.TIMER, function(event:Event):void {
                ticks++;
                if(socket.connected) { socket.writeUTFBytes(String(sent++)+"\n"); socket.flush(); }
            });
            clock.start();
            addEventListener(Event.ENTER_FRAME, function(event:Event):void {
                frames++;
                if(frames == 1) { HostBridge.call("progress",100); HostBridge.call("gameReady",status()); }
            });
        }
        private function status():String
        {
            return JSON.stringify({protocol:1,ready:true,ruffle:true,byteLoaded:true,frameRate:stage.frameRate,
                assetBase:"https://game.aq.com/game/gamefiles/"});
        }
    }
}
