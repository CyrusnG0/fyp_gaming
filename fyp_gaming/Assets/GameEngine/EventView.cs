using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;

namespace LuanShi.Engine
{
    /// <summary>
    /// A detached, read-only snapshot of one event as a seat's observation carries it (LS-003).
    ///
    /// The canonical <see cref="EventRecord"/> keeps the full payload, its audience and the frozen
    /// projection rules; a seat receives this copy instead. Payload and args are copied dictionaries
    /// exposed only through <see cref="IReadOnlyDictionary{TKey,TValue}"/>, so mutating a retained
    /// observation cannot reach the canonical log, another seat's snapshot or a previously emitted view.
    /// </summary>
    public sealed class EventView
    {
        public readonly int Seq;
        public readonly string GameId;
        public readonly int Season;
        public readonly string Phase;
        public readonly string ActorSeatId;
        public readonly string ControllerType;
        public readonly string EventType;
        public readonly string Visibility;
        public readonly IReadOnlyDictionary<string, string> Payload;
        public readonly string SourceActionId;
        public readonly IReadOnlyDictionary<string, string> Args;   // null when the action carried none
        public readonly string Text;                                // null when the action carried none

        internal EventView(EventRecord rec, Dictionary<string, string> payload,
            Dictionary<string, string> args, string text)
        {
            Seq = rec.Seq;
            GameId = rec.GameId;
            Season = rec.Season;
            Phase = rec.Phase;
            ActorSeatId = rec.ActorSeatId;
            ControllerType = rec.ControllerType;
            EventType = rec.EventType;
            Visibility = rec.Visibility;
            Payload = new ReadOnlyDictionary<string, string>(
                payload ?? new Dictionary<string, string>());
            SourceActionId = rec.SourceActionId;
            Args = args == null ? null : new ReadOnlyDictionary<string, string>(args);
            Text = text;
        }

        private EventView(EventView source, Dictionary<string, string> payload, string text)
        {
            Seq = source.Seq;
            GameId = source.GameId;
            Season = source.Season;
            Phase = source.Phase;
            ActorSeatId = source.ActorSeatId;
            ControllerType = source.ControllerType;
            EventType = source.EventType;
            Visibility = source.Visibility;
            Payload = new ReadOnlyDictionary<string, string>(
                payload ?? new Dictionary<string, string>());
            SourceActionId = source.SourceActionId;
            Args = source.Args;
            Text = text;
        }

        /// <summary>
        /// Internal prompt projection used only by the opt-in diplomacy prompt: a copy of this view
        /// with one payload key and the event's free text removed, so a player-written message or
        /// proposal note cannot reach a prompt in a second, unsanitized copy. The canonical record
        /// and every other seat-facing view are unchanged.
        /// </summary>
        internal EventView WithoutText(string payloadKey)
        {
            var payload = new Dictionary<string, string>(Payload);
            if (!string.IsNullOrEmpty(payloadKey)) payload.Remove(payloadKey);
            return new EventView(this, payload, null);
        }

        /// <summary>Canonical record shape — byte-identical to <see cref="EventRecord.ToJson"/>.</summary>
        public string ToJson()
        {
            var sb = new StringBuilder(256);
            sb.Append('{');
            sb.Append("\"seq\":").Append(MiniJson.Num(Seq));
            sb.Append(",\"game_id\":").Append(MiniJson.Str(GameId));
            sb.Append(",\"season\":").Append(MiniJson.Num(Season));
            sb.Append(",\"phase\":").Append(MiniJson.Str(Phase));
            sb.Append(",\"actor_seat_id\":").Append(MiniJson.Str(ActorSeatId));
            sb.Append(",\"controller_type\":").Append(MiniJson.Str(ControllerType));
            sb.Append(",\"event_type\":").Append(MiniJson.Str(EventType));
            sb.Append(",\"visibility\":").Append(MiniJson.Str(Visibility));
            sb.Append(",\"payload\":").Append(MiniJson.Dict(Payload));
            sb.Append(",\"source_action_id\":").Append(MiniJson.Str(SourceActionId));
            if (Args != null) sb.Append(",\"args\":").Append(MiniJson.Dict(Args));
            if (Text != null) sb.Append(",\"text\":").Append(MiniJson.Str(Text));
            sb.Append('}');
            return sb.ToString();
        }

        /// <summary>
        /// Prompt-only compact shape. The per-event <c>game_id</c> is omitted because it is identical
        /// to the observation's top-level <c>game_id</c>, and null-valued optional fields are omitted
        /// (a missing field means null). Every non-null field keeps its canonical name and value, so
        /// the information is unchanged; only repeated/absent fields are removed.
        /// </summary>
        internal string ToPromptJson()
        {
            var sb = new StringBuilder(192);
            sb.Append('{');
            sb.Append("\"seq\":").Append(MiniJson.Num(Seq));
            sb.Append(",\"season\":").Append(MiniJson.Num(Season));
            if (Phase != null) sb.Append(",\"phase\":").Append(MiniJson.Str(Phase));
            if (ActorSeatId != null) sb.Append(",\"actor_seat_id\":").Append(MiniJson.Str(ActorSeatId));
            if (ControllerType != null)
                sb.Append(",\"controller_type\":").Append(MiniJson.Str(ControllerType));
            if (EventType != null) sb.Append(",\"event_type\":").Append(MiniJson.Str(EventType));
            if (Visibility != null) sb.Append(",\"visibility\":").Append(MiniJson.Str(Visibility));
            sb.Append(",\"payload\":").Append(MiniJson.Dict(Payload));
            if (SourceActionId != null)
                sb.Append(",\"source_action_id\":").Append(MiniJson.Str(SourceActionId));
            if (Args != null) sb.Append(",\"args\":").Append(MiniJson.Dict(Args));
            if (Text != null) sb.Append(",\"text\":").Append(MiniJson.Str(Text));
            sb.Append('}');
            return sb.ToString();
        }
    }
}
