package grimoire.tools
{
    import grimoire.Root;
    import grimoire.game.World;
    import grimoire.game.Setting;

    // On-demand scalar reads only. No timer, packet retention or player identifiers.
    public final class HotState
    {
        public static function snapshot():String
        {
            try
            {
                var game:Object = Root.Game;
                if (!Root.isLoggedIn || game == null || game.sfc == null || !game.sfc.isConnected || game.world == null || game.world.myAvatar == null
                    || game.world.myAvatar.dataLeaf == null || game.world.mapLoadInProgress)
                    return JSON.stringify({protocol:1, ready:false});
                var world:Object = game.world;
                var data:Object = world.myAvatar.dataLeaf;
                for each (var key:String in ["intHP", "intHPMax", "intMP", "intMPMax", "intState"])
                    if (data[key] == null || !isFinite(Number(data[key]))) return JSON.stringify({protocol:1, ready:false});
                var target:Object = world.myAvatar.target;
                return JSON.stringify({protocol:1, ready:true,
                    health:int(data.intHP), healthMax:int(data.intHPMax), mana:int(data.intMP), manaMax:int(data.intMPMax),
                    state:int(data.intState), hasTarget:target != null && target.dataLeaf != null && target.dataLeaf.intHP > 0,
                    targetSelf:target != null && Boolean(target.isMyAvatar), walkSpeed:int(world.WALKSPEED),
                    cutscenes:int(game.mcExtSWF.numChildren), mapLoaded:World.mapLoadComplete() == Root.trueString});
            }
            catch (error:Error) { return JSON.stringify({protocol:1, ready:false}); }
            return JSON.stringify({protocol:1, ready:false});
        }

        public static function applyOption(name:String, value:*):String
        {
            try
            {
                var game:Object = Root.Game;
                if (!Root.isLoggedIn || game == null || game.sfc == null || !game.sfc.isConnected || game.world == null || game.world.mapLoadInProgress) return null;
                var changed:Boolean;
                switch (name)
                {
                    case "animations":
                        if (typeof(value) != "boolean" || typeof(game.world.showAnimations) != "boolean") return null;
                        changed = game.world.showAnimations != !value;
                        if (changed) Setting.disableAnimations(value);
                        if (game.world.showAnimations != !value) return null;
                        break;
                    case "worldVisible":
                        if (typeof(value) != "boolean") return null;
                        changed = game.world.visible != value || Setting._visibility != value;
                        if (changed) Setting.toggleLagKiller(value);
                        if (game.world.visible != value || Setting._visibility != value) return null;
                        break;
                    case "supportWorldVisible":
                        if (typeof(value) != "boolean") return null;
                        changed = game.world.visible != value || Setting._visibility != value;
                        // Support clients are locked. A greedy Lag Killer warning
                        // in their ModalStack cannot be dismissed by the operator.
                        Setting._visibility = value;
                        game.world.visible = value;
                        break;
                    case "walkSpeed":
                        if (typeof(value) != "number" || !isFinite(Number(value)) || Number(value) != int(value)) return null;
                        changed = game.world.WALKSPEED != value;
                        if (changed) Setting.setWalkSpeed(int(value));
                        if (game.world.WALKSPEED != value) return null;
                        break;
                    default: return null;
                }
                return JSON.stringify({protocol:1, applied:true, option:name, value:value, changed:changed});
            }
            catch (error:Error) { return null; }
            return null;
        }
    }
}
