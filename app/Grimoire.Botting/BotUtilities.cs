using AxShockwaveFlashObjects;
using Grimoire.Botting.Commands.Combat;
using Grimoire.Botting.Commands.Misc;
using Grimoire.Botting.Commands.Misc.Statements;
using Grimoire.Botting.Commands.Quest;
using Grimoire.Game;
using Grimoire.UI;
using Grimoire.Game.Data;
using Grimoire.Clients;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Reflection;
using System.Threading.Tasks;

namespace Grimoire.Botting
{
    public static class BotUtilities
    {

        public static AxShockwaveFlash flash;

        public static bool ActiveBot
        {
            get { return GameSessionState.Current.ActiveBot; }
            set { GameSessionState.Current.ActiveBot = value; }
        }

        public static bool BusyClient
        {
            get { return GameSessionState.Current.BusyClient; }
            set { GameSessionState.Current.BusyClient = value; }
        }

        public static bool HasLoadedQuests
        {
            get { return GameSessionState.Current.HasLoadedQuests; }
            set { GameSessionState.Current.HasLoadedQuests = value; }
        }
        public static bool ShouldUseSkill
        {
            get { return GameSessionState.Current.ShouldUseSkill; }
            set { GameSessionState.Current.ShouldUseSkill = value; }
        }

        public static async Task WaitUntil(this IBotEngine instance, Func<bool> condition, Func<bool> prerequisite = null, int timeout = 15, int delay = 1000, int finalDelay = 0)
        {
            CancellationToken token = GameBridgeOperationContext.ForSession(ClientSessionContext.Resolve());
            int iterations = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                bool wait;
                using (HotStateCoordinator.Begin())
                    wait = (prerequisite ?? (() => instance.IsRunning && Player.IsLoggedIn && Player.IsAlive))() && !condition() && (iterations < timeout || timeout == -1);
                token.ThrowIfCancellationRequested();
                if (!wait) break;
                await Task.Delay(delay, token);
                iterations++;
            }
            await Task.Delay(finalDelay, token);
        }

        public static bool RequiresDelay(this IBotCommand cmd)
        {
            if (cmd is StatementCommand || cmd is CmdIndex || cmd is CmdLabel || cmd is CmdGotoLabel || cmd is CmdBlank || cmd is CmdSkillSet)
                return false;
            return true;
        }

        public static bool ShouldLog(this IBotCommand cmd)
        {
            if (cmd is CmdBlank || cmd is CmdBlank2 || cmd is CmdBlank3)
                return false;
            return true;
        }

        public static string LogSpecificCmd(this IBotCommand cmd)
        {
            if (cmd is CmdLabel)
                return "On label ";
            else if (cmd is StatementCommand && !cmd.ToString().StartsWith("Set") && !cmd.ToString().StartsWith("Get") && !cmd.ToString().StartsWith("Update"))
                return "On statement - ";
            return null;
        }

        public static Task GetBotQuests(this IBotEngine instance)
        {
            var quests = new List<int>();
            foreach (IBotCommand command in instance.Configuration.Commands)
            {
                if (command == null || !command.GetType().Name.Contains("Quest")) continue;
                PropertyInfo property = command.GetType().GetProperty("Quest")
                    ?? command.GetType().GetProperty("QuestID") ?? command.GetType().GetProperty("Value1");
                object value = property?.GetValue(command);
                // Older commands store a Quest model; newer ones store an ID or
                // a variable resolved by a preceding command during execution.
                int id;
                Quest quest = value as Quest;
                if (quest != null) id = quest.Id;
                else if (!int.TryParse(value?.ToString(), out id)) continue;
                if (id > 0) quests.Add(id);
            }
            quests.AddRange(instance.Configuration.Quests.Where(q => q != null && q.Id > 0).Select(q => q.Id));
            BotData.BotQuests = quests.Distinct().ToList();
            return Task.CompletedTask;
        }

        public async static Task LoadBotQuests(this IBotEngine instance)
        {
            if (!HasLoadedQuests)
            {
                Configuration configuration = instance.Configuration;
                CancellationToken token = GameBridgeOperationContext.ForSession(ClientSessionContext.Resolve());
                token.ThrowIfCancellationRequested();
                await GetBotQuests(instance);
                List<List<int>> botQuestsList = BotData.BotQuests.Where(id => !Player.Quests.LoadedQuests.Any(q => q.Id == id))
                                                    .Select((x, i) => new { Index = i, Value = x })
                                                    .GroupBy(x => x.Index / 30)
                                                    .Select(x => x.Select(v => v.Value).ToList())
                                                    .ToList();
                List<int> unacceptedQuests = BotData.BotQuests?.Where(id => Player.Quests.LoadedQuests.Any(q => q.Id == id) && instance.Configuration.Quests.Any(q => q.Id == id && !q.IsInProgress)).ToList();
                if (unacceptedQuests.Count > 0)
                {
                    foreach (int id in unacceptedQuests)
                    {
                        await instance.WaitUntil(() => World.IsActionAvailable(LockActions.AcceptQuest), () => instance.IsRunning, 10, 500);
                        Player.Quests.Accept(id);
                    }
                }
                foreach (List<int> botQuests in botQuestsList)
                {
                    if (!ReferenceEquals(instance.Configuration, configuration)) return;
                    token.ThrowIfCancellationRequested();
                    if (!ReferenceEquals(botQuests, botQuestsList[0]))
                    {
                        await Task.Delay(1500, token);
                    }
                    Player.Quests.Get(botQuests);
                    await instance.WaitUntil(() => Player.Quests.LoadedQuests.Any(q => q.Id == botQuests[0]), () => instance.IsRunning, 10, 500);
                }
                token.ThrowIfCancellationRequested();
                if (ReferenceEquals(instance.Configuration, configuration)) HasLoadedQuests = true;
            }
        }

        public static void AddConfigSkills(Configuration config)
        {
            if (config?.Skills != null && config.Skills.Count > 0)
            {
                for (int i = 0; i < config.Skills.Count; i++)
                {
                    if (config.Skills[i].Type == Skill.SkillType.Label)
                    {
                        string key = (config.Skills[i].Text ?? string.Empty).ToUpperInvariant();
                        BotData.SkillSet[key] = i;
                    }
                }
            }
        }

        public static void MoveToSelfCell()
        {
            Player.MoveToCell(Player.Cell, Player.Pad);
        }

        public async static void MoveToBotCell()
        {
            if (BotData.BotCell != null && !Player.Cell.Equals(BotData.BotCell, StringComparison.OrdinalIgnoreCase))
            {
                Player.MoveToCell(BotData.BotCell, BotData.BotPad);
            }
        }

        public async static Task MoveOutOfCombat()
        {
            if (Player.CurrentState == Player.State.InCombat)
            {
                Player.MoveToCell(Player.Cell, Player.Pad);
                await Bot.Instance.WaitUntil(() => Player.CurrentState != Player.State.InCombat, null, 10, 500);
            }
        }

    }
}
