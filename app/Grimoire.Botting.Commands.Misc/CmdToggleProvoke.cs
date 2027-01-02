using System.Threading.Tasks;
using Grimoire.Clients;
using Grimoire.UI;

namespace Grimoire.Botting.Commands.Misc
{
    public class CmdToggleProvoke : IBotCommand
    {
        public int Type
        {
            get;
            set;
        }

        public Task Execute(IBotEngine instance)
        {
            switch (Type)
            {
                case 0:
                    OptionsManager.ProvokeMonsters = false;
                    break;
                case 1:
                    OptionsManager.ProvokeMonsters = true;
                    break;
                default:
                    OptionsManager.ProvokeMonsters = !OptionsManager.ProvokeMonsters;
                    break;
            }
            instance.Configuration.ProvokeMonsters = OptionsManager.ProvokeMonsters;
            Root.Instance?.RefreshProvokeControls(ClientSessionContext.Resolve());
            return Task.CompletedTask;
        }

        public override string ToString()
        {
            switch (Type)
            {
                case 0:
                    return "Provoke in cell: Off";
                case 1:
                    return "Provoke in cell: On";
                default:
                    return "Provoke in cell: Toggle";
            }
        }
    }
}
