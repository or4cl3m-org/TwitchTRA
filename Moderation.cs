using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace TwitchTRA
{
    public class ModerationListener
    {
        private readonly TwitchApi api;
        private readonly Action<ModerationAction> onAction;
        private readonly Action<SupportEvent> onSupport;
        private readonly Action<string> onStatus;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private const string Endpoint = "wss://eventsub.wss.twitch.tv/ws";

        public ModerationListener(TwitchApi api, Action<ModerationAction> onAction, Action<SupportEvent> onSupport, Action<string> onStatus)
        {
            this.api = api;
            this.onAction = onAction;
            this.onSupport = onSupport;
            this.onStatus = onStatus;
        }

        public async Task Run(CancellationToken cancel)
        {
            while (!cancel.IsCancellationRequested)
            {
                try { await Connected(cancel); }
                catch (OperationCanceledException) { if (cancel.IsCancellationRequested) return; onStatus("EventSub: Zeitüberschreitung; erneuter Verbindungsversuch."); }
                catch (Exception ex) { if (cancel.IsCancellationRequested) return; onStatus("EventSub getrennt: " + ex.Message + " Erneuter Versuch in 10 Sekunden."); }
                try { await Task.Delay(TimeSpan.FromSeconds(10), cancel); }
                catch (OperationCanceledException) { return; }
            }
        }

        private async Task Connected(CancellationToken cancel)
        {
            ClientWebSocket socket = null;
            try
            {
                socket = await Connect(Endpoint, cancel);
                var welcome = await Receive(socket, TimeSpan.FromSeconds(10), cancel);
                var session = GetSession(welcome, "session_welcome");
                int timeout = Convert.ToInt32(session["keepalive_timeout_seconds"]);
                string sessionId = (string)session["id"];
                var errors = new List<string>();
                int subscribed = 0;
                foreach (string eventType in new[] { "channel.moderate", "channel.subscribe", "channel.subscription.end", "channel.bits.use" })
                {
                    try
                    {
                        await api.SubscribeEvent(sessionId, eventType, eventType == "channel.moderate" ? "2" : "1");
                        subscribed++;
                    }
                    catch (HttpRequestException ex) { errors.Add(eventType + ": " + ex.Message); }
                    catch (TaskCanceledException ex) { if (cancel.IsCancellationRequested) throw; errors.Add(eventType + ": " + ex.Message); }
                }
                if (subscribed == 0) throw new IOException("Keine EventSub-Anmeldung erfolgreich: " + String.Join("; ", errors));
                string liveStatus = errors.Count == 0 ? "EventSub: live verbunden" : "EventSub teilweise verbunden; Fehler: " + String.Join("; ", errors);
                onStatus(liveStatus);
                while (!cancel.IsCancellationRequested)
                {
                    var message = await Receive(socket, TimeSpan.FromSeconds(timeout + 5), cancel);
                    var metadata = Object(message, "metadata");
                    string type = (string)metadata["message_type"];
                    if (type == "notification")
                    {
                        var payload = Object(message, "payload");
                        string eventType = (string)Object(payload, "subscription")["type"];
                        if (eventType == "channel.moderate") onAction(ParseAction(metadata, Object(payload, "event")));
                        else if (eventType == "channel.subscribe" || eventType == "channel.subscription.end" || eventType == "channel.bits.use")
                            onSupport(ParseSupportEvent(eventType, metadata, Object(payload, "event")));
                    }
                    else if (type == "session_reconnect")
                    {
                        string address = (string)GetSession(message, type)["reconnect_url"];
                        var uri = new Uri(address);
                        if (uri.Scheme != "wss" || uri.Host != "eventsub.wss.twitch.tv")
                            throw new InvalidDataException("Ungültige EventSub-Reconnect-Adresse.");
                        ClientWebSocket replacement = await Connect(address, cancel);
                        try
                        {
                            var nextWelcome = await Receive(replacement, TimeSpan.FromSeconds(10), cancel);
                            var nextSession = GetSession(nextWelcome, "session_welcome");
                            timeout = Convert.ToInt32(nextSession["keepalive_timeout_seconds"]);
                        }
                        catch { replacement.Dispose(); throw; }
                        socket.Dispose();
                        socket = replacement;
                        onStatus(liveStatus);
                    }
                    else if (type == "revocation")
                    {
                        var subscription = Object(Object(message, "payload"), "subscription");
                        liveStatus = "EventSub: " + (string)subscription["type"] + " widerrufen (" + (string)subscription["status"] + "). Andere Ereignisse bleiben verbunden; bitte Twitch-Verbindung prüfen.";
                        onStatus(liveStatus);
                    }
                }
            }
            finally { if (socket != null) socket.Dispose(); }
        }
        private static async Task<ClientWebSocket> Connect(string url, CancellationToken cancel)
        {
            var socket = new ClientWebSocket();
            try
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(20));
                    await socket.ConnectAsync(new Uri(url), timeout.Token);
                }
                return socket;
            }
            catch { socket.Dispose(); throw; }
        }
        private async Task<Dictionary<string, object>> Receive(ClientWebSocket socket, TimeSpan timeout, CancellationToken cancel)
        {
            using (var source = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            using (var data = new MemoryStream())
            {
                source.CancelAfter(timeout);
                var buffer = new byte[8192];
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), source.Token);
                    if (result.MessageType == WebSocketMessageType.Close) throw new IOException("EventSub-Verbindung geschlossen.");
                    if (result.MessageType != WebSocketMessageType.Text) throw new InvalidDataException("Unerwartetes EventSub-Nachrichtenformat.");
                    data.Write(buffer, 0, result.Count);
                    if (data.Length > 1024 * 1024) throw new InvalidDataException("EventSub-Nachricht ist zu groß.");
                } while (!result.EndOfMessage);
                return json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(data.ToArray()));
            }
        }
        private static Dictionary<string, object> Object(Dictionary<string, object> parent, string key)
        {
            return (Dictionary<string, object>)parent[key];
        }
        private static Dictionary<string, object> GetSession(Dictionary<string, object> message, string expected)
        {
            if ((string)Object(message, "metadata")["message_type"] != expected)
                throw new InvalidDataException("Unerwartete EventSub-Sitzungsnachricht.");
            return Object(Object(message, "payload"), "session");
        }
        private static string Text(Dictionary<string, object> value, string key)
        {
            object result;
            return value.TryGetValue(key, out result) && result != null ? Convert.ToString(result) : "";
        }
        public static ModerationAction ParseAction(Dictionary<string, object> metadata, Dictionary<string, object> evt)
        {
            string action = Text(evt, "action");
            object raw;
            Dictionary<string, object> details = null;
            string key = action;
            if (action == "approve_unban_request" || action == "deny_unban_request") key = "unban_request";
            if (action.Contains("blocked_term") || action.Contains("permitted_term")) key = "automod_terms";
            if (evt.TryGetValue(key, out raw)) details = raw as Dictionary<string, object>;
            return new ModerationAction {
                MessageId = Text(metadata, "message_id"),
                AtUtc = DateTime.UtcNow,
                Moderator = Text(evt, "moderator_user_name"),
                Action = action,
                Target = details == null ? "" : Text(details, "user_name"),
                Details = details == null ? "" : Text(details, "reason"),
                SourceChannel = Text(evt, "source_broadcaster_user_name")
            };
        }
        public static SupportEvent ParseSupportEvent(string type, Dictionary<string, object> metadata, Dictionary<string, object> evt)
        {
            var entry = new SupportEvent {
                MessageId = Text(metadata, "message_id"), AtUtc = DateTime.UtcNow,
                User = Text(evt, "user_name")
            };
            if (String.IsNullOrEmpty(entry.User)) entry.User = "Anonym";
            if (type == "channel.bits.use")
            {
                entry.Kind = "Bits";
                entry.Bits = Convert.ToInt32(evt["bits"]);
                if (entry.Bits <= 0) throw new InvalidDataException("Ungültige Bits-Anzahl.");
                entry.BitsType = (string)evt["type"];
            }
            else if (type == "channel.subscribe" || type == "channel.subscription.end")
            {
                entry.Kind = type == "channel.subscribe" ? "Abo eingegangen" : "Abo beendet";
                string tier = (string)evt["tier"];
                if (tier == "1000") entry.Tier = "1";
                else if (tier == "2000") entry.Tier = "2";
                else if (tier == "3000") entry.Tier = "3";
                else throw new InvalidDataException("Unbekannte Abo-Stufe: " + tier);
                entry.IsGift = (bool)evt["is_gift"];
            }
            else throw new InvalidDataException("Unbekannter EventSub-Ereignistyp: " + type);
            return entry;
        }
    }
}
