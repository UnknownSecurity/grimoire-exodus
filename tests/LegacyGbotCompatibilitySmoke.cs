using Grimoire.Botting;
using Grimoire.Botting.Commands.Misc;
using Grimoire.Botting.Commands.Misc.Statements;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Linq;

internal static class LegacyGbotCompatibilitySmoke
{
    private static int Main(string[] args)
    {
        const string legacyBot = @"{
  '$type': 'Grimoire.Botting.Configuration, Grimoire, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null',
  'Commands': {
    '$type': 'System.Collections.Generic.List`1[[Grimoire.Botting.IBotCommand, Grimoire, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null]], mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089',
    '$values': [
      {
        '$type': 'Grimoire.Botting.Commands.Misc.CmdDelay, Grimoire, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null',
        'Delay': 321
      }
    ]
  },
  'Author': 'Legacy bot author',
  'Description': 'Compatibility fixture with older assembly metadata',
  'BotDelay': 1000
}";

        try
        {
            Configuration configuration = JsonConvert.DeserializeObject<Configuration>(
                legacyBot,
                BotJson.CreateSettings(DefaultValueHandling.Include));

            if (configuration == null)
                return Fail("The legacy bot deserialized to null.");
            if (configuration.Commands == null || configuration.Commands.Count != 1)
                return Fail("The legacy command list was not restored.");
            CmdDelay delay = configuration.Commands[0] as CmdDelay;
            if (delay == null || delay.Delay != 321)
                return Fail("The legacy command type or values changed.");
            if (configuration.Skills == null || configuration.Quests == null || configuration.Drops == null)
                return Fail("Fields absent from an older GBot did not keep their safe defaults.");

            string roundTrip = JsonConvert.SerializeObject(configuration, BotJson.CreateSettings());
            Configuration reloaded = JsonConvert.DeserializeObject<Configuration>(
                roundTrip,
                BotJson.CreateSettings());
            if (reloaded == null || reloaded.Commands == null || reloaded.Commands.Count != 1)
                return Fail("A legacy bot did not survive a current-format round trip.");

            const string legacyAura = @"{'$type':'Grimoire.Botting.Commands.Misc.Statements.CmdTargetAuraGreaterThan, Grimoire',
                'Value1':'Synthetic aura','Value2':'3'}";
            IBotCommand aura = JsonConvert.DeserializeObject<IBotCommand>(legacyAura, BotJson.CreateSettings());
            var comparison = aura as CmdTargetAuraGreaterThan;
            if (!(aura is CmdTargetAuraGreaterThan) || comparison.Value1 != "Synthetic aura" || comparison.Value2 != "3")
                return Fail("The legacy aura comparison lost its type or values.");
            if (!(JsonConvert.DeserializeObject<IBotCommand>(JsonConvert.SerializeObject(aura, BotJson.CreateSettings()), BotJson.CreateSettings()) is CmdTargetAuraGreaterThan))
                return Fail("The legacy aura comparison type changed during a round trip.");

            if (args.Length > 0 && (Directory.Exists(args[0]) || File.Exists(args[0])))
            {
                string[] botFiles = File.Exists(args[0]) ? new[] { args[0] }
                    : Directory.GetFiles(args[0], "*.gbot", SearchOption.AllDirectories);
                bool failed = false;
                foreach (string botFile in botFiles)
                {
                    try
                    {
                        if (new FileInfo(botFile).Length > 32L * 1024L * 1024L)
                            throw new InvalidDataException("File exceeds the 32 MB safety limit.");

                        Configuration bot = JsonConvert.DeserializeObject<Configuration>(
                            File.ReadAllText(botFile),
                            BotJson.CreateSettings());
                        if (bot == null || bot.Commands == null)
                            throw new InvalidDataException("File did not contain a valid bot configuration.");
                        if (bot.Commands.Any(command => command == null))
                            throw new InvalidDataException("File contains a null bot command.");
                        if (bot.Skills == null || bot.Quests == null || bot.Boosts == null
                            || bot.Drops == null || bot.Items == null || bot.NotifyUponDrop == null)
                        {
                            throw new InvalidDataException("File contains a null runtime collection.");
                        }

                        new Bot { Configuration = bot }.GetBotQuests().GetAwaiter().GetResult();

                        string serialized = JsonConvert.SerializeObject(bot, BotJson.CreateSettings());
                        Configuration roundTripped = JsonConvert.DeserializeObject<Configuration>(
                            serialized,
                            BotJson.CreateSettings());
                        if (roundTripped == null || roundTripped.Commands == null
                            || roundTripped.Commands.Count != bot.Commands.Count)
                        {
                            throw new InvalidDataException("Command list changed during a current-format round trip.");
                        }
                        for (int commandIndex = 0; commandIndex < bot.Commands.Count; commandIndex++)
                        {
                            IBotCommand roundTrippedCommand = roundTripped.Commands[commandIndex];
                            if (roundTrippedCommand == null
                                || roundTrippedCommand.GetType() != bot.Commands[commandIndex].GetType())
                            {
                                throw new InvalidDataException(
                                    "Command type or order changed at index " + commandIndex + ".");
                            }
                        }
                    }
                    catch (Exception exception)
                    {
                        failed = true;
                        Console.Error.WriteLine("A GBot in the local compatibility corpus failed validation: "
                            + exception.GetBaseException().Message);
                    }
                }

                if (failed)
                    return Fail("The local GBot compatibility corpus did not pass validation.");
                Console.WriteLine("Local GBot compatibility corpus validated.");
            }

            Console.WriteLine("Legacy GBot compatibility passed.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }
}
