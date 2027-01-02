using Grimoire.Botting;
using Grimoire.Game;
using Grimoire.Clients;
using Grimoire.Tools;
using Grimoire.UI;

namespace Grimoire.Networking.Handlers
{
    public class HandlerXtJoin : IXtMessageHandler
    {
        public string[] HandledCommands
        {
            get;
        } = new string[1]
        {
            "server"
        };

        public void Handle(XtMessage message)
        {
            if (!message.RawContent.Contains("You joined "))
                return;
            if (OptionsManager.ChangeChat)
                Flash.Call("ChangeName", "You");
            if (BotManager.Instance.CustomName != null)
                BotManager.Instance.CustomName = BotManager.Instance.CustomName;
            if (BotManager.Instance.CustomGuild != null)
                BotManager.Instance.CustomGuild = BotManager.Instance.CustomGuild;
        }
    }

    public class HandlerXtCellJoin : IXtMessageHandler
    {
        public string[] HandledCommands
        {
            get;
        } = new string[1]
        {
            "moveToCell"
        };

        public void Handle(XtMessage message)
        {
            ClientSession session = ClientSessionContext.Resolve();
            OptionsManager.ReapplyAfterReload(session);
            World.SetSpawnPoint();
            if (OptionsManager.HidePlayers)
            {
                // The owned Ruffle settings worker coalesces reload generations.
                // Avoid a synchronous full-avatar scan for every queued move.
                if (session?.FlashBridge.Engine != GameEngineKind.Ruffle)
                    OptionsManager.DestroyPlayers(true);
            }
            else if (OptionsManager.HideYulgar && string.Equals(Player.Map, "yulgar", System.StringComparison.OrdinalIgnoreCase))
                OptionsManager.DestroyPlayers(true);
            //Player.Cell = message.Arguments[4];
            //Player.Pad = message.Arguments[5];
        }
    }
}
