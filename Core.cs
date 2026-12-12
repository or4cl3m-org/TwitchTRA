using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace TwitchTRA
{
    public class Tokens
    {
        public string ClientId { get; set; }
        public string AccessToken { get; set; }
        public string RefreshToken { get; set; }
    }

    public class Preferences
    {
        public bool HideLiveViewers { get; set; }
    }

    public class SessionExpiredException : Exception
    {
        public SessionExpiredException() : base("Die Twitch-Sitzung ist ungültig. Bitte erneut anmelden.") { }
    }

    public class Sample
    {
        public DateTime AtUtc { get; set; }
        public string GameId { get; set; }
        public string Game { get; set; }
        public int Viewers { get; set; }
    }

    public class Follower
    {
        public string Id { get; set; }
        public string Name { get; set; }
    }

    public class TwitchClip
    {
        public DateTime CreatedAt { get; set; }
        public string Title { get; set; }
        public string Url { get; set; }
    }

    public class LastBroadcast
    {
        public string Title { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public TimeSpan Duration { get; set; }
        public int Views { get; set; }
        public string DurationText
        {
            get
            {
                if (Duration.TotalHours >= 1) return (int)Duration.TotalHours + " h " + Duration.Minutes + " min";
                if (Duration.TotalMinutes >= 1) return Duration.Minutes + " min";
                return Duration.Seconds + " s";
            }
        }
    }

    public class ViewerStatistics
    {
        public int Count { get; private set; }
        public double? Average { get; private set; }
        public int? Peak { get; private set; }

        public ViewerStatistics(List<Sample> samples)
        {
            Count = samples.Count;
            Average = Count == 0 ? (double?)null : samples.Average(x => x.Viewers);
            Peak = Count == 0 ? (int?)null : samples.Max(x => x.Viewers);
        }
    }

    public class ViewerDay : ViewerStatistics
    {
        public DateTime Date { get; private set; }
        public string Games { get; private set; }

        public ViewerDay(DateTime date, List<Sample> samples) : base(samples)
        {
            Date = date;
            Games = String.Join(", ", samples.Select(x => String.IsNullOrEmpty(x.Game) ? "Ohne Kategorie" : x.Game).Distinct().OrderBy(x => x));
        }
    }

    public class ViewerGame : ViewerStatistics
    {
        public string Game { get; private set; }

        public ViewerGame(List<Sample> samples) : base(samples)
        {
            Game = String.IsNullOrEmpty(samples.Last().Game) ? "Ohne Kategorie" : samples.Last().Game;
        }
    }

    public class ThirtyDayStatistics
    {
        public DateTime Start { get; private set; }
        public DateTime End { get; private set; }
        public ViewerStatistics Total { get; private set; }
        public List<ViewerDay> Days { get; private set; }
        public List<ViewerGame> Games { get; private set; }

        public ThirtyDayStatistics(History history, DateTime today)
        {
            Start = today.Date.AddDays(-29);
            End = today.Date.AddDays(1);
            var samples = history.Samples.Where(x => x.AtUtc.ToLocalTime().Date >= Start && x.AtUtc.ToLocalTime().Date < End)
                .OrderBy(x => x.AtUtc).ToList();
            Total = new ViewerStatistics(samples);
            var byDay = samples.GroupBy(x => x.AtUtc.ToLocalTime().Date).ToDictionary(g => g.Key, g => g.ToList());
            Days = Enumerable.Range(0, 30).Select(offset => {
                DateTime date = Start.AddDays(offset);
                List<Sample> daily;
                return new ViewerDay(date, byDay.TryGetValue(date, out daily) ? daily : new List<Sample>());
            }).ToList();
            Games = samples.GroupBy(x => String.IsNullOrEmpty(x.GameId) ? "none" : x.GameId)
                .Select(g => new ViewerGame(g.ToList())).OrderByDescending(g => g.Average).ThenBy(g => g.Game).ToList();
        }
    }

    public class FollowChange
    {
        public DateTime AtUtc { get; set; }
        public string Name { get; set; }
        public string Kind { get; set; }
    }

    public class ModerationAction
    {
        public string MessageId { get; set; }
        public DateTime AtUtc { get; set; }
        public string Moderator { get; set; }
        public string Action { get; set; }
        public string Target { get; set; }
        public string Details { get; set; }
        public string SourceChannel { get; set; }
    }

    public class SupportEvent
    {
        public string MessageId { get; set; }
        public DateTime AtUtc { get; set; }
        public string Kind { get; set; }
        public string User { get; set; }
        public string Tier { get; set; }
        public bool IsGift { get; set; }
        public int Bits { get; set; }
        public string BitsType { get; set; }
    }

    public class TimelineEvent
    {
        public DateTime AtUtc { get; set; }
        public string Category { get; set; }
        public string Action { get; set; }
        public string Person { get; set; }
        public string Moderator { get; set; }
        public string Details { get; set; }
    }

    public static class EventTimeline
    {
        public static DateTime PeriodStart(DateTime date, bool weekly)
        {
            date = date.Date;
            return weekly ? date.AddDays(-((int)date.DayOfWeek + 6) % 7) : new DateTime(date.Year, date.Month, 1);
        }

        public static DateTime NextPeriod(DateTime start, bool weekly)
        {
            return weekly ? start.AddDays(7) : start.AddMonths(1);
        }

        public static List<TimelineEvent> InPeriod(History history, DateTime date, bool weekly)
        {
            DateTime start = PeriodStart(date, weekly);
            DateTime end = NextPeriod(start, weekly);
            var follows = history.Changes.Select(x => new TimelineEvent {
                AtUtc = x.AtUtc, Category = "Follower", Action = x.Kind, Person = x.Name
            });
            var moderation = history.Moderation.Select(x => new TimelineEvent {
                AtUtc = x.AtUtc, Category = "Moderation", Action = x.Action,
                Person = x.Target, Moderator = x.Moderator,
                Details = String.Join(" · ", new[] { x.Details, x.SourceChannel == null || x.SourceChannel.Length == 0 ? "" : "Shared Chat: " + x.SourceChannel }.Where(s => !String.IsNullOrEmpty(s)))
            });
            var support = history.SupportEvents.Select(x => new TimelineEvent {
                AtUtc = x.AtUtc, Category = x.Kind == "Bits" ? "Bits" : "Abo",
                Action = x.Kind, Person = x.User, Details = SupportDetails(x)
            });
            return follows.Concat(moderation).Concat(support)
                .Where(x => x.AtUtc.ToLocalTime().Date >= start && x.AtUtc.ToLocalTime().Date < end)
                .OrderByDescending(x => x.AtUtc).ToList();
        }
        public static string SupportDetails(SupportEvent entry)
        {
            if (entry.Kind == "Bits") return entry.Bits.ToString("N0") + " Bits · " + entry.BitsType;
            return "Tier " + entry.Tier + (entry.IsGift ? " · Geschenk" : "");
        }
    }

    public class History
    {
        public List<Sample> Samples { get; set; }
        public List<Follower> Followers { get; set; }
        public List<FollowChange> Changes { get; set; }
        public List<ModerationAction> Moderation { get; set; }
        public List<SupportEvent> SupportEvents { get; set; }
        public bool HasBaseline { get; set; }
        public History()
        {
            Samples = new List<Sample>();
            Followers = new List<Follower>();
            Changes = new List<FollowChange>();
            Moderation = new List<ModerationAction>();
            SupportEvents = new List<SupportEvent>();
        }

        public void CompareFollowers(List<Follower> next, DateTime now)
        {
            if (HasBaseline)
            {
                var previous = Followers.ToDictionary(f => f.Id);
                var current = next.ToDictionary(f => f.Id);
                foreach (var f in next.Where(f => !previous.ContainsKey(f.Id)))
                    Changes.Add(new FollowChange { AtUtc = now, Name = f.Name, Kind = "Gefolgt" });
                foreach (var f in Followers.Where(f => !current.ContainsKey(f.Id)))
                    Changes.Add(new FollowChange { AtUtc = now, Name = f.Name, Kind = "Entfolgt" });
            }
            Followers = next;
            HasBaseline = true;
        }
    }

    public static class Store
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        public static string DirectoryPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TwitchTRA");
        private static string TokenPath { get { return Path.Combine(DirectoryPath, "session.dat"); } }
        private static string PreferencesPath { get { return Path.Combine(DirectoryPath, "preferences.json"); } }
        private static string HistoryPath(string userId)
        {
            if (String.IsNullOrEmpty(userId) || userId.Any(c => c < '0' || c > '9'))
                throw new InvalidDataException("Ungültige Twitch-Benutzer-ID.");
            return Path.Combine(DirectoryPath, "history-" + userId + ".json");
        }
        private static void Write(string path, byte[] bytes)
        {
            Directory.CreateDirectory(DirectoryPath);
            string temp = path + ".tmp";
            File.WriteAllBytes(temp, bytes);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        public static void SaveTokens(Tokens tokens)
        {
            byte[] raw = Encoding.UTF8.GetBytes(Json.Serialize(tokens));
            Write(TokenPath, ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser));
        }
        public static Tokens LoadTokens()
        {
            if (!File.Exists(TokenPath)) return null;
            byte[] raw = ProtectedData.Unprotect(File.ReadAllBytes(TokenPath), null, DataProtectionScope.CurrentUser);
            return Json.Deserialize<Tokens>(Encoding.UTF8.GetString(raw));
        }
        public static void DeleteTokens() { if (File.Exists(TokenPath)) File.Delete(TokenPath); }
        public static Preferences LoadPreferences()
        {
            return File.Exists(PreferencesPath) ? Json.Deserialize<Preferences>(File.ReadAllText(PreferencesPath, Encoding.UTF8)) : new Preferences();
        }
        public static void SavePreferences(Preferences preferences)
        {
            Write(PreferencesPath, Encoding.UTF8.GetBytes(Json.Serialize(preferences)));
        }
        public static History LoadHistory(string userId)
        {
            string path = HistoryPath(userId);
            return File.Exists(path) ? Json.Deserialize<History>(File.ReadAllText(path, Encoding.UTF8)) : new History();
        }
        public static void SaveHistory(string userId, History history)
        {
            Write(HistoryPath(userId), Encoding.UTF8.GetBytes(Json.Serialize(history)));
        }
    }

    public class TwitchApi
    {
        public static readonly string[] RequiredScopes = {
            "moderator:read:followers", "moderator:read:blocked_terms",
            "moderator:read:chat_settings", "moderator:read:unban_requests",
            "moderator:read:banned_users", "moderator:read:chat_messages",
            "moderator:read:warnings", "moderator:read:moderators", "moderator:read:vips",
            "channel:read:subscriptions", "bits:read"
        };
        private readonly HttpClient http;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        public Tokens Tokens;
        public string UserId;
        public string Login;
        public TwitchApi(Tokens tokens) : this(tokens, new HttpClient { Timeout = TimeSpan.FromSeconds(30) }) { }
        internal TwitchApi(Tokens tokens, HttpClient http) { Tokens = tokens; this.http = http; }
        private async Task<Dictionary<string, object>> Read(HttpResponseMessage response)
        {
            string body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException("Twitch HTTP " + (int)response.StatusCode + ": " + body);
            return json.Deserialize<Dictionary<string, object>>(body);
        }
        private async Task<Dictionary<string, object>> PostToken(Dictionary<string, string> fields, bool refreshing = false)
        {
            using (var response = await http.PostAsync("https://id.twitch.tv/oauth2/token", new FormUrlEncodedContent(fields)))
            {
                if (refreshing && (response.StatusCode == HttpStatusCode.BadRequest || response.StatusCode == HttpStatusCode.Unauthorized))
                    throw new SessionExpiredException();
                return await Read(response);
            }
        }
        public async Task Exchange(string code, string verifier, string redirect)
        {
            var result = await PostToken(new Dictionary<string, string> {
                { "client_id", Tokens.ClientId }, { "grant_type", "authorization_code" },
                { "code", code }, { "code_verifier", verifier }, { "redirect_uri", redirect }
            });
            SetTokens(result);
        }
        private void SetTokens(Dictionary<string, object> result)
        {
            Tokens.AccessToken = (string)result["access_token"];
            Tokens.RefreshToken = (string)result["refresh_token"];
        }
        public async Task Validate()
        {
            await Validate(false);
        }
        private async Task Validate(bool refreshed)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, "https://id.twitch.tv/oauth2/validate"))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("OAuth", Tokens.AccessToken);
                using (var response = await http.SendAsync(request))
                {
                    if (response.StatusCode == HttpStatusCode.Unauthorized)
                    {
                        if (refreshed || String.IsNullOrEmpty(Tokens.RefreshToken)) throw new SessionExpiredException();
                        var result = await PostToken(new Dictionary<string, string> {
                            { "client_id", Tokens.ClientId }, { "grant_type", "refresh_token" },
                            { "refresh_token", Tokens.RefreshToken }
                        }, true);
                        SetTokens(result);
                        Store.SaveTokens(Tokens);
                        await Validate(true);
                        return;
                    }
                    var validated = await Read(response);
                    if ((string)validated["client_id"] != Tokens.ClientId ||
                        RequiredScopes.Except(((IList)validated["scopes"]).Cast<string>()).Any())
                        throw new SessionExpiredException();
                    string userId = (string)validated["user_id"];
                    if (String.IsNullOrEmpty(userId)) throw new InvalidOperationException("Kein Twitch-Benutzer im Token.");
                    if (UserId != null && UserId != userId) throw new InvalidOperationException("Das Twitch-Konto hat sich unerwartet geändert.");
                    UserId = userId;
                    Login = (string)validated["login"];
                }
            }
        }
        public async Task SubscribeEvent(string sessionId, string type, string version)
        {
            var condition = new Dictionary<string, string> { { "broadcaster_user_id", UserId } };
            if (type == "channel.moderate") condition.Add("moderator_user_id", UserId);
            var body = new Dictionary<string, object> {
                { "type", type }, { "version", version },
                { "condition", condition },
                { "transport", new Dictionary<string, string> { { "method", "websocket" }, { "session_id", sessionId } } }
            };
            using (var request = new HttpRequestMessage(HttpMethod.Post, "https://api.twitch.tv/helix/eventsub/subscriptions"))
            {
                request.Headers.Add("Client-Id", Tokens.ClientId);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Tokens.AccessToken);
                request.Content = new StringContent(json.Serialize(body), Encoding.UTF8, "application/json");
                using (var response = await http.SendAsync(request)) await Read(response);
            }
        }
        public async Task<int> GetSubscriptionCount()
        {
            var result = await Get("subscriptions?broadcaster_id=" + Uri.EscapeDataString(UserId) + "&first=1");
            return Convert.ToInt32(result["total"]);
        }
        private async Task<Dictionary<string, object>> Get(string path)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, "https://api.twitch.tv/helix/" + path))
            {
                request.Headers.Add("Client-Id", Tokens.ClientId);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Tokens.AccessToken);
                using (var response = await http.SendAsync(request)) return await Read(response);
            }
        }
        public async Task<Sample> GetStream()
        {
            var result = await Get("streams?user_id=" + Uri.EscapeDataString(UserId));
            var data = (IList)result["data"];
            if (data.Count == 0) return null;
            var stream = (Dictionary<string, object>)data[0];
            return new Sample {
                AtUtc = DateTime.UtcNow, GameId = (string)stream["game_id"],
                Game = String.IsNullOrEmpty((string)stream["game_name"]) ? "Ohne Kategorie" : (string)stream["game_name"],
                Viewers = Convert.ToInt32(stream["viewer_count"])
            };
        }
        public async Task<LastBroadcast> GetLastBroadcast()
        {
            var result = await Get("videos?user_id=" + Uri.EscapeDataString(UserId) + "&type=archive&sort=time&first=1");
            var data = (IList)result["data"];
            if (data.Count == 0) return null;
            var video = (Dictionary<string, object>)data[0];
            return new LastBroadcast {
                Title = (string)video["title"],
                CreatedAtUtc = DateTime.Parse((string)video["created_at"], CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal),
                Duration = ParseDuration((string)video["duration"]),
                Views = Convert.ToInt32(video["view_count"])
            };
        }
        public static TimeSpan ParseDuration(string duration)
        {
            if (String.IsNullOrEmpty(duration)) throw new InvalidDataException("Twitch hat eine ungültige Stream-Dauer geliefert.");
            long total = 0, value = 0;
            bool hasDigit = false;
            foreach (char c in duration)
            {
                if (c >= '0' && c <= '9') { value = value * 10 + (c - '0'); hasDigit = true; }
                else
                {
                    long factor = c == 'h' ? 3600 : c == 'm' ? 60 : c == 's' ? 1 : 0;
                    if (factor == 0 || !hasDigit)
                        throw new InvalidDataException("Twitch hat eine ungültige Stream-Dauer geliefert: " + duration);
                    total += value * factor;
                    value = 0;
                    hasDigit = false;
                }
            }
            if (hasDigit) throw new InvalidDataException("Twitch hat eine ungültige Stream-Dauer geliefert: " + duration);
            return TimeSpan.FromSeconds(total);
        }
        public async Task<List<TwitchClip>> GetClips(DateTime nowUtc)
        {
            DateTime end = nowUtc.ToUniversalTime();
            DateTime start = end.AddHours(-24);
            string path = "clips?broadcaster_id=" + Uri.EscapeDataString(UserId)
                + "&started_at=" + Uri.EscapeDataString(start.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture))
                + "&ended_at=" + Uri.EscapeDataString(end.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture))
                + "&first=100";
            var clips = new List<TwitchClip>();
            var ids = new HashSet<string>();
            var cursors = new HashSet<string>();
            string cursor = null;
            do
            {
                var result = await Get(path + (cursor == null ? "" : "&after=" + Uri.EscapeDataString(cursor)));
                foreach (Dictionary<string, object> item in (IList)result["data"])
                {
                    DateTime createdAt = DateTime.Parse((string)item["created_at"], CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
                    if (createdAt < start || createdAt > end) continue;
                    string id = (string)item["id"];
                    if (!ids.Add(id)) throw new InvalidDataException("Twitch-Clip-Liste enthält doppelte Einträge.");
                    Uri url;
                    if (!Uri.TryCreate((string)item["url"], UriKind.Absolute, out url) || url.Scheme != Uri.UriSchemeHttps ||
                        (url.Host != "clips.twitch.tv" && url.Host != "www.twitch.tv" && url.Host != "twitch.tv"))
                        throw new InvalidDataException("Twitch hat einen ungültigen Clip-Link geliefert.");
                    clips.Add(new TwitchClip { CreatedAt = createdAt, Title = (string)item["title"], Url = url.AbsoluteUri });
                }
                var pagination = (Dictionary<string, object>)result["pagination"];
                cursor = pagination.ContainsKey("cursor") ? (string)pagination["cursor"] : null;
                if (!String.IsNullOrEmpty(cursor) && !cursors.Add(cursor))
                    throw new InvalidOperationException("Clip-Paginierung wiederholt sich.");
            } while (!String.IsNullOrEmpty(cursor));
            return clips.OrderByDescending(x => x.CreatedAt).ToList();
        }
        public async Task<List<Follower>> GetFollowers()
        {
            var followers = new List<Follower>();
            var ids = new HashSet<string>();
            var cursors = new HashSet<string>();
            string cursor = null;
            int? total = null;
            do
            {
                string path = "channels/followers?broadcaster_id=" + Uri.EscapeDataString(UserId) + "&first=100";
                if (cursor != null) path += "&after=" + Uri.EscapeDataString(cursor);
                var result = await Get(path);
                int pageTotal = Convert.ToInt32(result["total"]);
                if (total.HasValue && total.Value != pageTotal)
                    throw new InvalidOperationException("Followerliste hat sich während des Abrufs geändert; Vergleich ausgelassen.");
                total = pageTotal;
                foreach (Dictionary<string, object> item in (IList)result["data"])
                {
                    var f = new Follower { Id = (string)item["user_id"], Name = (string)item["user_name"] };
                    if (!ids.Add(f.Id)) throw new InvalidOperationException("Followerliste enthält doppelte Einträge; Vergleich ausgelassen.");
                    followers.Add(f);
                }
                var pagination = (Dictionary<string, object>)result["pagination"];
                cursor = pagination.ContainsKey("cursor") ? (string)pagination["cursor"] : null;
                if (!String.IsNullOrEmpty(cursor) && !cursors.Add(cursor))
                    throw new InvalidOperationException("Follower-Paginierung wiederholt sich; Vergleich ausgelassen.");
            } while (!String.IsNullOrEmpty(cursor));
            if (followers.Count != total)
                throw new InvalidOperationException("Followerliste unvollständig; Vergleich ausgelassen.");
            return followers;
        }
        public static string RandomString()
        {
            byte[] bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            return Base64Url(bytes);
        }
        public static string Challenge(string verifier)
        {
            using (var sha = SHA256.Create()) return Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
        }
        private static string Base64Url(byte[] bytes)
        {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
    }
}
