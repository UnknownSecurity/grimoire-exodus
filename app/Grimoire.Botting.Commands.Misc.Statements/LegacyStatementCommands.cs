using Grimoire.Game;
using Grimoire.Tools;
using Newtonsoft.Json.Linq;
using System;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Grimoire.Botting.Commands.Misc.Statements
{
    // These serialized names have distinct legacy contracts. In particular,
    // aura absence and target-health equality differ from the newer statements.
    public class CmdMonstersLessThan : StatementCommand, IBotCommand
    {
        public CmdMonstersLessThan() { Tag = "Monster"; Text = "Count is less than"; }
        public Task Execute(IBotEngine instance)
        {
            if (World.VisibleMonsters.Count >= int.Parse(instance.Value(Value1))) instance.Index++;
            return Task.CompletedTask;
        }
        public override string ToString() => "Monster count is less than: " + Value1;
    }

    public class CmdPlayerAuraLessThan : StatementCommand, IBotCommand
    {
        public CmdPlayerAuraLessThan() { Tag = "Aura"; Text = "Player aura value less than"; }
        public Task Execute(IBotEngine instance)
        {
            int threshold = LegacyStatementValues.Integer(instance.Value(Value2));
            if (LegacyStatementValues.Aura(true, instance.Value(Value1)) >= threshold) instance.Index++;
            return Task.CompletedTask;
        }
        public override string ToString() => $"Player aura less than: {Value1}, {Value2}";
    }

    public class CmdTargetAuraLessThan : StatementCommand, IBotCommand
    {
        public CmdTargetAuraLessThan() { Tag = "Aura"; Text = "Target aura value less than"; }
        public Task Execute(IBotEngine instance)
        {
            int threshold = LegacyStatementValues.Integer(instance.Value(Value2));
            if (LegacyStatementValues.Aura(false, instance.Value(Value1)) >= threshold) instance.Index++;
            return Task.CompletedTask;
        }
        public override string ToString() => $"Target aura less than: {Value1}, {Value2}";
    }

    public class CmdTargetAuraGreaterThan : StatementCommand, IBotCommand
    {
        public CmdTargetAuraGreaterThan() { Tag = "Aura"; Text = "Target aura value greater than"; }
        public Task Execute(IBotEngine instance)
        {
            int threshold = LegacyStatementValues.Integer(instance.Value(Value2));
            if (LegacyStatementValues.Aura(false, instance.Value(Value1)) <= threshold) instance.Index++;
            return Task.CompletedTask;
        }
        public override string ToString() => $"Target aura greater than: {Value1}, {Value2}";
    }

    public class CmdTargetHealthLessThan : StatementCommand, IBotCommand
    {
        public CmdTargetHealthLessThan() { Tag = "This player"; Text = "Target health less than"; Value2 = "false"; }
        public Task Execute(IBotEngine instance)
        {
            if (!Player.HasTarget)
            {
                if (string.Equals(instance.Value(Value2), "false", StringComparison.OrdinalIgnoreCase)) instance.Index++;
            }
            else if (Flash.Call<int>("getGameObject", new[] { "world.myAvatar.target.dataLeaf.intHP" })
                > LegacyStatementValues.Integer(instance.Value(Value1))) instance.Index++;
            return Task.CompletedTask;
        }
        public override string ToString() => "Target health less than: " + Value1;
    }

    public class CmdVarEqualVar : StatementCommand, IBotCommand
    {
        public CmdVarEqualVar() { Tag = "Misc"; Text = "Var is equal to Var"; }
        public Task Execute(IBotEngine instance)
        {
            if (!string.Equals(LegacyStatementValues.Comparison(Value1), LegacyStatementValues.Comparison(Value2),
                StringComparison.Ordinal)) instance.Index++;
            return Task.CompletedTask;
        }
        public override string ToString() => $"{Value1} == {Value2} [Var]";
    }

    internal static class LegacyStatementValues
    {
        private static readonly Regex Variables = new Regex(@"\[(.*?)\]", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        private static readonly Regex Arithmetic = new Regex(@"\A[0-9+\-*/%.()\s]+\z", RegexOptions.CultureInvariant);
        private static readonly Regex NumericPrefix = new Regex(@"\A\s*[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?", RegexOptions.CultureInvariant);

        internal static int Integer(string value) { int result; return int.TryParse(value, out result) ? result : 0; }

        internal static int Aura(bool self, string name)
        {
            if (!self && !Player.HasTarget) return 0;
            // getGameObject already returns serialized JSON. Read its declared
            // type once rather than trying to deserialize an array as a string.
            JArray auras = Flash.Call<JArray>("getGameObject", new[] { self
                ? "world.myAvatar.dataLeaf.auras" : "world.myAvatar.target.dataLeaf.auras" });
            if (auras == null) return 0;
            int result = 0;
            foreach (JObject aura in auras.OfType<JObject>())
            {
                if (aura["nam"]?.Type != JTokenType.String || name == null) continue;
                if (!string.Equals(AuraName(aura.Value<string>("nam")), AuraName(name), StringComparison.OrdinalIgnoreCase)) continue;
                JValue scalar = aura["val"] as JValue;
                Match prefix = NumericPrefix.Match(Convert.ToString(scalar?.Value, CultureInfo.InvariantCulture) ?? string.Empty);
                double value;
                result = prefix.Success && double.TryParse(prefix.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                    && !double.IsInfinity(value) && value > 0 ? (int)Math.Min(int.MaxValue, Math.Ceiling(value)) : 1;
            }
            return result;
        }

        private static string AuraName(string value)
        {
            if (value == null) return null;
            int space = value.IndexOf(' ');
            return space < 0 ? value : value.Remove(space, 1);
        }

        internal static string Comparison(string value)
        {
            string result = value ?? string.Empty;
            if (result.Contains("{PLAYERNAME}")) result = result.Replace("{PLAYERNAME}", Player.Username ?? string.Empty);
            // Preserve the legacy five-pass variable expansion, including integer
            // variables and numeric expressions, without changing Bot.Value.
            for (int depth = 0; depth < 5 && result.Length <= 32768; depth++)
            {
                string expanded;
                int available = 32768 - result.Length;
                try
                {
                    expanded = Variables.Replace(result, match => {
                        string text;
                        int number;
                        string key = match.Groups[1].Value;
                        if (!Configuration.Tempvariable.TryGetValue(key, out text))
                            text = Configuration.Tempvalues.TryGetValue(key, out number) ? number.ToString(CultureInfo.CurrentCulture) : match.Value;
                        text = text ?? string.Empty;
                        if (text.Length - match.Length > available) return match.Value;
                        available -= text.Length - match.Length;
                        return text;
                    });
                }
                catch (RegexMatchTimeoutException) { return result; }
                if (expanded == result) break;
                result = expanded;
            }
            if (result.Length <= 4096 && Arithmetic.IsMatch(result) && HasBoundedNesting(result))
            {
                try
                {
                    using (var table = new DataTable())
                        return Convert.ToString(table.Compute(result, string.Empty), CultureInfo.CurrentCulture);
                }
                catch (Exception error) when (error is EvaluateException || error is SyntaxErrorException
                    || error is OverflowException || error is DivideByZeroException || error is FormatException)
                { /* Invalid arithmetic remains literal text, as in the legacy resolver. */ }
            }
            return result;
        }

        private static bool HasBoundedNesting(string value)
        {
            int depth = 0;
            foreach (char character in value)
            {
                if (character == '(' && ++depth > 64) return false;
                if (character == ')') depth--;
            }
            return true;
        }
    }
}
