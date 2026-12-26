using System.Threading.Tasks;

namespace Grimoire.Botting.Commands.Misc
{
    public class CmdIndex : IBotCommand
    {
        public enum IndexCommand
        {
            Up,
            Down,
            Goto
        }

        public IndexCommand Type
        {
            get;
            set;
        }

        public int Index
        {
            get;
            set;
        }

        public Task Execute(IBotEngine instance)
        {
            long destination;
            switch (Type)
            {
                case IndexCommand.Down:
                    if (Index <= 0)
                        return Task.CompletedTask;
                    destination = (long)instance.Index + Index;
                    break;
                case IndexCommand.Up:
                    if (Index <= 0)
                        return Task.CompletedTask;
                    destination = (long)instance.Index - Index;
                    break;
                case IndexCommand.Goto:
                    destination = Index;
                    break;
                default:
                    return Task.CompletedTask;
            }

            int count = instance.Configuration?.Commands?.Count ?? 0;
            if (destination >= 0 && destination < count)
                instance.Index = (int)destination - 1;
            return Task.CompletedTask;
        }

        public override string ToString()
        {
            switch (Type)
            {
                case IndexCommand.Down:
                    return $"Index down: {Index}";

                case IndexCommand.Up:
                    return $"Index up: {Index}";

                default:
                    return $"Goto index: {Index}";
            }
        }
    }
}
