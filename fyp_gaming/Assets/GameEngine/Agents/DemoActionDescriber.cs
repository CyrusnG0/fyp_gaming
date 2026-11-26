using System;
using System.Globalization;

namespace LuanShi.Engine
{
    /// <summary>
    /// Converts engine commands into plain-language action descriptions and shared label helpers
    /// without touching canonical state or inventing unrecorded values.
    /// </summary>
    public static partial class DemoActionDescriber
    {
        public static string DescribePlain(ActionCommand cmd,
            Func<string, string> seatLabel = null,
            Func<string, string> cityLabel = null,
            Func<string, string> armyLabel = null)
        {
            if (cmd == null || string.IsNullOrEmpty(cmd.Type)) return "Unknown action";
            string targetSeat = FactionText(cmd.TargetId, seatLabel);
            string targetCity = EntityText(cmd.TargetId, cityLabel, "city");
            string targetArmy = EntityText(cmd.TargetId, armyLabel, "army");

            switch (cmd.Type)
            {
                case ActionType.LevyTax: return $"Levied tax in {targetCity}";
                case ActionType.LightenLabor: return $"Lightened labor in {targetCity}";
                case ActionType.Reclaim: return $"Reclaimed farmland in {targetCity}";
                case ActionType.Recruit:
                {
                    string unit = Arg(cmd, "unit_type");
                    string unitWord = string.IsNullOrEmpty(unit) ? "infantry" : unit;
                    return $"Recruited {unitWord} garrison in {targetCity}";
                }
                case ActionType.ConvertGarrison:
                    return cmd.ParamA > 0
                        ? $"Converted {cmd.ParamA} garrison troops into field army at {targetCity}"
                        : $"Converted garrison into field army at {targetCity}";
                case ActionType.GarrisonArmy:
                    return cmd.ParamA > 0
                        ? $"Garrisoned {cmd.ParamA} troops from {targetArmy} into city"
                        : $"Garrisoned {targetArmy} into city";
                case ActionType.Train: return $"Trained garrison in {targetCity}";
                case ActionType.Fortify: return $"Fortified defenses in {targetCity}";
                case ActionType.Relief: return $"Distributed food relief in {targetCity}";
                case ActionType.March:
                    return $"Marched {targetArmy} to ({cmd.ParamA},{cmd.ParamB})";
                case ActionType.AttackArmy:
                    return $"Attacked enemy army at ({cmd.ParamA},{cmd.ParamB}) with {targetArmy}";
                case ActionType.AttackCity:
                    return $"Assaulted city at ({cmd.ParamA},{cmd.ParamB}) with {targetArmy}";
                case ActionType.Research:
                {
                    string line = Arg(cmd, "line");
                    return string.IsNullOrEmpty(line)
                        ? "Conducted research"
                        : $"Researched {ResearchLineLabel(line)}";
                }
                case ActionType.Scout: return $"Sent scout to {targetCity}";
                case ActionType.Rumor: return $"Spread rumors in {targetCity}";
                case ActionType.SowDistrust:
                {
                    string targetB = FactionText(Arg(cmd, "target_b"), seatLabel);
                    return $"Sowed distrust between {targetSeat} and {targetB}";
                }
                case ActionType.SendMessage: return $"Sent diplomatic message to {targetSeat}";
                case ActionType.ProposeTreaty:
                {
                    string treaty = TreatyLabel(Arg(cmd, "treaty_type"));
                    string dur = Arg(cmd, "duration");
                    string durText = string.IsNullOrEmpty(dur) ? "" : $" ({dur} seasons)";
                    return $"Proposed {treaty}{durText} to {targetSeat}";
                }
                case ActionType.RespondTreaty:
                {
                    string resp = Arg(cmd, "response");
                    string verb = resp == "accept" ? "Accepted"
                        : resp == "reject" ? "Rejected"
                        : resp == "counter" ? "Countered"
                        : "Responded to";
                    return $"{verb} treaty proposal from {targetSeat}";
                }
                case ActionType.Gift:
                    return $"Sent gift of {cmd.ParamA} gold to {targetSeat}";
                case ActionType.DeclareWar:
                    return $"Declared war on {targetSeat}";
                case ActionType.BreakTreaty:
                {
                    string treaty = TreatyLabel(Arg(cmd, "treaty_type"));
                    return $"Broke {treaty} with {targetSeat}";
                }
                case "end_turn": return "Ended turn voluntarily";
                default:
                    return string.IsNullOrEmpty(cmd.TargetId) ? cmd.Type : $"{cmd.Type} {cmd.TargetId}";
            }
        }

        internal static string Arg(ActionCommand cmd, string key)
            => cmd.Args != null && cmd.Args.TryGetValue(key, out string v) ? v : null;

        internal static string Val(EventView ev, string key)
            => ev.Payload != null && ev.Payload.TryGetValue(key, out string v) ? v : null;

        internal static bool TryInt(string s, out int v)
            => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);

        internal static string FactionText(string seatId, Func<string, string> seatLabel)
        {
            if (string.IsNullOrEmpty(seatId)) return "unknown faction";
            string resolved = seatLabel != null ? seatLabel(seatId) : null;
            return !string.IsNullOrEmpty(resolved) ? resolved : seatId;
        }

        internal static string EntityText(string id, Func<string, string> resolver, string fallbackKind)
        {
            if (string.IsNullOrEmpty(id)) return fallbackKind;
            string resolved = resolver != null ? resolver(id) : null;
            return !string.IsNullOrEmpty(resolved) ? resolved : id;
        }

        internal static string ResearchLineLabel(string line)
        {
            switch (line)
            {
                case ResearchLine.Agri: return "Agriculture";
                case ResearchLine.Military: return "Military";
                case ResearchLine.Espionage: return "Espionage";
                case ResearchLine.Governance: return "Governance";
                default: return line;
            }
        }

        internal static string TreatyLabel(string type)
        {
            switch (type)
            {
                case TreatyType.Nap: return "Non-aggression pact";
                case TreatyType.Alliance: return "Alliance";
                case TreatyType.Truce: return "Truce";
                default: return string.IsNullOrEmpty(type) ? "treaty" : type;
            }
        }

        internal static string OutcomeLabel(string outcome)
        {
            switch (outcome)
            {
                case "defender_holds": return "Defender holds";
                case "defender_destroyed": return "Defender destroyed";
                case "attacker_destroyed": return "Attacker destroyed";
                case "attacker_routed": return "Attacker routed";
                case "defender_routed": return "Defender routed";
                case "mutual_rout": return "Mutual rout";
                case "mutual_destruction": return "Mutual destruction";
                case "captured": return "City captured";
                case "city_held": return "City held";
                case "assault_failed": return "Assault failed";
                default: return string.IsNullOrEmpty(outcome) ? "resolved" : outcome;
            }
        }
    }
}
