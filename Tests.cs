using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using TwitchTRA;

class FakeTwitch : HttpMessageHandler
{
    public string Body;
    public string Url;
    public List<string> Urls = new List<string>();
    public Queue<string> Responses = new Queue<string>();
    public HttpStatusCode Status = HttpStatusCode.Accepted;
    public string Response = "{}";
    public byte[] BinaryResponse;
    public Uri RedirectLocation;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Url = request.RequestUri.ToString();
        Urls.Add(Url);
        Body = request.Content == null ? "" : await request.Content.ReadAsStringAsync();
        string body = Responses.Count > 0 ? Responses.Dequeue() : Response;
        HttpContent content = BinaryResponse == null ? (HttpContent)new StringContent(body, Encoding.UTF8, "application/json") : new ByteArrayContent(BinaryResponse);
        var response = new HttpResponseMessage(Status) { Content = content };
        if (RedirectLocation != null) response.Headers.Location = RedirectLocation;
        return response;
    }
}

class Tests
{
    static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    static void Run(string compiledTestLibrary)
    {
        Check(TwitchApi.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk") == "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", "PKCE test vector");
        var history = new History();
        var now = DateTime.UtcNow;
        history.CompareFollowers(new List<Follower> { new Follower { Id = "1", Name = "A" } }, now);
        Check(history.Changes.Count == 0, "Initial snapshot must not report follows");
        history.CompareFollowers(new List<Follower> { new Follower { Id = "2", Name = "B" } }, now);
        Check(history.Changes.Count == 2 && history.Changes.Exists(c => c.Name == "A" && c.Kind == "Entfolgt") &&
            history.Changes.Exists(c => c.Name == "B" && c.Kind == "Gefolgt"), "Follower diff");
        history.CompareFollowers(new List<Follower> { new Follower { Id = "2", Name = "Renamed" } }, now);
        Check(history.Changes.Count == 2, "Rename is not a follow");
        var metadata = new Dictionary<string, object> { { "message_id", "event-1" } };
        var evt = new Dictionary<string, object> {
            { "action", "timeout" }, { "moderator_user_name", "Mod" },
            { "timeout", new Dictionary<string, object> { { "user_name", "Viewer" }, { "reason", "Spam" } } }
        };
        var action = ModerationListener.ParseAction(metadata, evt);
        Check(action.MessageId == "event-1" && action.Moderator == "Mod" && action.Target == "Viewer" && action.Details == "Spam", "Moderation payload");
        var shared = ModerationListener.ParseAction(metadata, new Dictionary<string, object> {
            { "action", "shared_chat_ban" }, { "moderator_user_name", "Mod" }, { "source_broadcaster_user_name", "Partner" },
            { "shared_chat_ban", new Dictionary<string, object> { { "user_name", "Viewer" }, { "reason", "Spam" } } }
        });
        Check(shared.Target == "Viewer" && shared.SourceChannel == "Partner", "Shared chat payload");
        history.Moderation.Add(action);
        var subscribe = ModerationListener.ParseSupportEvent("channel.subscribe", metadata, new Dictionary<string, object> {
            { "user_name", "Viewer" }, { "tier", "2000" }, { "is_gift", true }
        });
        Check(subscribe.Kind == "Abo eingegangen" && subscribe.Tier == "2" && subscribe.IsGift, "Gift subscription payload");
        var ended = ModerationListener.ParseSupportEvent("channel.subscription.end", metadata, new Dictionary<string, object> {
            { "user_name", "Viewer" }, { "tier", "1000" }, { "is_gift", false }
        });
        Check(ended.Kind == "Abo beendet" && ended.Tier == "1", "Subscription end payload");
        var bits = ModerationListener.ParseSupportEvent("channel.bits.use", metadata, new Dictionary<string, object> {
            { "user_name", null }, { "bits", 100 }, { "type", "cheer" }
        });
        Check(bits.Kind == "Bits" && bits.User == "Anonym" && bits.Bits == 100 && bits.BitsType == "cheer", "Anonymous bits payload");
        var fake = new FakeTwitch();
        var twitch = new TwitchApi(new Tokens { ClientId = "test-client", AccessToken = "test-token" }, new HttpClient(fake));
        twitch.UserId = "123";
        twitch.SubscribeEvent("test-session", "channel.subscribe", "1").GetAwaiter().GetResult();
        var request = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(fake.Body);
        var condition = (Dictionary<string, object>)request["condition"];
        Check((string)request["type"] == "channel.subscribe" && (string)condition["broadcaster_user_id"] == "123" && !condition.ContainsKey("moderator_user_id"), "Subscribe condition");
        twitch.SubscribeEvent("test-session", "channel.moderate", "2").GetAwaiter().GetResult();
        request = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(fake.Body);
        condition = (Dictionary<string, object>)request["condition"];
        Check((string)condition["moderator_user_id"] == "123" && (string)request["version"] == "2", "Moderation condition preserved");
        fake.Status = HttpStatusCode.OK;
        fake.Response = "{\"total\":42,\"data\":[]}";
        Check(twitch.GetSubscriptionCount().GetAwaiter().GetResult() == 42 && fake.Url.Contains("first=1"), "Active subscription total");
        fake.Status = HttpStatusCode.Forbidden;
        bool rejected = false;
        try { twitch.GetSubscriptionCount().GetAwaiter().GetResult(); }
        catch (HttpRequestException) { rejected = true; }
        Check(rejected, "Unavailable subscription count must report an error");
        fake.Status = HttpStatusCode.OK;
        fake.Response = new JavaScriptSerializer().Serialize(new {
            client_id = "test-client", scopes = TwitchApi.RequiredScopes, user_id = "123", login = "streamer"
        });
        twitch.Validate().GetAwaiter().GetResult();
        Check(twitch.UserId == "123" && twitch.Login == "streamer", "Token validation with real JSON arrays");
        fake.Response = "{\"data\":[{\"game_id\":\"42\",\"game_name\":\"Test Game\",\"viewer_count\":17}]}";
        var stream = twitch.GetStream().GetAwaiter().GetResult();
        Check(stream != null && stream.GameId == "42" && stream.Viewers == 17, "Live stream JSON array");
        fake.Response = "{\"data\":[]}";
        Check(twitch.GetStream().GetAwaiter().GetResult() == null, "Offline stream JSON array");
        fake.Response = "{\"data\":[{\"title\":\"Freitagsstream\",\"created_at\":\"2025-01-02T18:00:00Z\",\"duration\":\"3h8m33s\",\"view_count\":1234}],\"pagination\":{}}";
        var broadcast = twitch.GetLastBroadcast().GetAwaiter().GetResult();
        Check(broadcast != null && broadcast.Title == "Freitagsstream" && broadcast.Views == 1234 &&
            broadcast.Duration == new TimeSpan(3, 8, 33) &&
            broadcast.CreatedAtUtc == new DateTime(2025, 1, 2, 18, 0, 0, DateTimeKind.Utc) &&
            fake.Url.Contains("videos?user_id=123") && fake.Url.Contains("type=archive") && fake.Url.Contains("first=1"),
            "Last broadcast numbers pulled from the videos endpoint");
        Check(broadcast.DurationText == "3 h 8 min", "Broadcast duration formatting");
        fake.Response = "{\"data\":[],\"pagination\":{}}";
        Check(twitch.GetLastBroadcast().GetAwaiter().GetResult() == null, "Channel without archive has no last broadcast");
        Check(TwitchApi.ParseDuration("58m20s") == new TimeSpan(0, 58, 20) && TwitchApi.ParseDuration("33s") == TimeSpan.FromSeconds(33), "Twitch duration formats parsed");
        bool badDuration = false;
        try { TwitchApi.ParseDuration("3x8m"); } catch (InvalidDataException) { badDuration = true; }
        Check(badDuration, "Invalid broadcast duration rejected");
        DateTime clipNow = new DateTime(2025, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        DateTime clipStart = clipNow.AddHours(-24);
        var clipJson = new JavaScriptSerializer();
        fake.Responses.Enqueue(clipJson.Serialize(new {
            data = new[] {
                new { id = "old", title = "Old clip", url = "https://clips.twitch.tv/old", created_at = clipStart.AddSeconds(-1).ToString("o") },
                new { id = "start", title = "At start", url = "https://clips.twitch.tv/start", created_at = clipStart.ToString("o") },
                new { id = "end", title = "At end", url = "https://www.twitch.tv/streamer/clip/end", created_at = clipNow.ToString("o") },
                new { id = "future", title = "Future", url = "https://clips.twitch.tv/future", created_at = clipNow.AddSeconds(1).ToString("o") }
            },
            pagination = new { cursor = "next" }
        }));
        fake.Responses.Enqueue(clipJson.Serialize(new {
            data = new[] {
                new { id = "middle", title = "Within range", url = "https://clips.twitch.tv/middle", created_at = clipNow.AddHours(-1).ToString("o") }
            },
            pagination = new { }
        }));
        int firstClipRequest = fake.Urls.Count;
        var clips = twitch.GetClips(clipNow).GetAwaiter().GetResult();
        Check(clips.Count == 3 && clips[0].Url == "https://www.twitch.tv/streamer/clip/end" &&
            clips.Any(x => x.CreatedAt == clipStart) && !clips.Any(x => x.Url.EndsWith("/old") || x.Url.EndsWith("/future")),
            "Clips include only the exact trailing 24-hour window and are sorted newest first");
        Check(fake.Urls.Count == firstClipRequest + 2 && fake.Urls[firstClipRequest].Contains("broadcaster_id=123")
            && Uri.UnescapeDataString(fake.Urls[firstClipRequest]).Contains("started_at=2025-01-01T12:00:00.0000000Z")
            && Uri.UnescapeDataString(fake.Urls[firstClipRequest]).Contains("ended_at=2025-01-02T12:00:00.0000000Z")
            && fake.Urls[firstClipRequest + 1].Contains("after=next"), "Clip query uses 24-hour bounds and follows pagination");
        fake.Response = clipJson.Serialize(new {
            data = new[] {
                new { id = "bad-link", title = "External", url = "https://example.com/clip", created_at = clipNow.ToString("o") }
            },
            pagination = new { }
        });
        bool badClipLink = false;
        try { twitch.GetClips(clipNow).GetAwaiter().GetResult(); }
        catch (InvalidDataException) { badClipLink = true; }
        Check(badClipLink, "Clip list rejects links that do not point to Twitch");
        fake.Responses.Enqueue("{\"total\":2,\"data\":[{\"user_id\":\"1\",\"user_name\":\"A\"}],\"pagination\":{\"cursor\":\"next\"}}");
        fake.Responses.Enqueue("{\"total\":2,\"data\":[{\"user_id\":\"2\",\"user_name\":\"B\"}],\"pagination\":{}}");
        var followers = twitch.GetFollowers().GetAwaiter().GetResult();
        Check(followers.Count == 2 && followers[1].Name == "B" && fake.Urls.Last().Contains("after=next"), "Follower JSON arrays and pagination");
        var updateJson = new JavaScriptSerializer();
        string releaseJson = "{\"tag_name\":\"v1.0.4\",\"draft\":false,\"prerelease\":false,\"assets\":[{\"name\":\"TwitchTRA.exe\",\"state\":\"uploaded\",\"size\":3,\"digest\":\"sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad\",\"browser_download_url\":\"https://github.com/or4cl3m-org/TwitchTRA/releases/download/v1.0.4/TwitchTRA.exe\"}]}";
        var releaseData = updateJson.Deserialize<Dictionary<string, object>>(releaseJson);
        var release = GitHubUpdates.ParseRelease(releaseData);
        Check(release != null && release.Version.ToString() == "1.0.4" && release.Size == 3, "New release parsed");
        releaseData["tag_name"] = "v" + GitHubUpdates.CurrentVersion;
        Check(GitHubUpdates.ParseRelease(releaseData) == null, "Current version not offered as update");
        releaseData = updateJson.Deserialize<Dictionary<string, object>>(releaseJson.Replace("sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", ""));
        bool badDigest = false;
        try { GitHubUpdates.ParseRelease(releaseData); } catch (InvalidDataException) { badDigest = true; }
        Check(badDigest, "Release without digest rejected");
        releaseData = updateJson.Deserialize<Dictionary<string, object>>(releaseJson.Replace("github.com/or4cl3m-org", "example.com/or4cl3m-org"));
        bool badSource = false;
        try { GitHubUpdates.ParseRelease(releaseData); } catch (InvalidDataException) { badSource = true; }
        Check(badSource, "Untrusted release URL rejected");
        var updateFake = new FakeTwitch { Status = HttpStatusCode.OK, Response = releaseJson };
        var updater = new GitHubUpdates(new HttpClient(updateFake));
        Check(updater.Check().GetAwaiter().GetResult().Version.ToString() == "1.0.4", "GitHub release request parsed");
        updateFake.Status = HttpStatusCode.NotFound;
        bool noRelease = false;
        try { updater.Check().GetAwaiter().GetResult(); } catch (InvalidOperationException) { noRelease = true; }
        Check(noRelease, "Missing public release reported");
        updateFake.Status = HttpStatusCode.OK;
        history.SupportEvents.Add(subscribe);
        var timeline = new History();
        timeline.Changes.Add(new FollowChange { AtUtc = new DateTime(2024, 12, 30, 0, 0, 0, DateTimeKind.Local).ToUniversalTime(), Kind = "Gefolgt", Name = "First" });
        timeline.Changes.Add(new FollowChange { AtUtc = new DateTime(2025, 1, 6, 0, 0, 0, DateTimeKind.Local).ToUniversalTime(), Kind = "Entfolgt", Name = "Next" });
        timeline.Moderation.Add(new ModerationAction { AtUtc = new DateTime(2025, 1, 5, 23, 59, 0, DateTimeKind.Local).ToUniversalTime(), Action = "ban", Moderator = "Mod", Target = "Viewer", Details = "Spam" });
        timeline.SupportEvents.Add(new SupportEvent { AtUtc = new DateTime(2025, 1, 2, 12, 0, 0, DateTimeKind.Local).ToUniversalTime(), Kind = "Bits", Bits = 50, BitsType = "cheer", User = "Viewer" });
        var weekEvents = EventTimeline.InPeriod(timeline, new DateTime(2025, 1, 5), true);
        Check(EventTimeline.PeriodStart(new DateTime(2025, 1, 5), true) == new DateTime(2024, 12, 30), "Week begins Monday across years");
        Check(weekEvents.Count == 3 && weekEvents[0].Category == "Moderation" && weekEvents[1].Category == "Bits" && weekEvents[2].Person == "First", "Week boundaries and event order");
        var monthEvents = EventTimeline.InPeriod(timeline, new DateTime(2025, 1, 31), false);
        Check(monthEvents.Count == 3 && monthEvents.Any(x => x.Person == "Next") && !monthEvents.Any(x => x.Person == "First"), "Month boundaries");
        Check(EventTimeline.NextPeriod(EventTimeline.PeriodStart(new DateTime(2024, 2, 29), false), false) == new DateTime(2024, 3, 1), "Leap month navigation");
        var statisticsHistory = new History();
        DateTime statisticsToday = new DateTime(2025, 1, 5);
        DateTime statisticsStart = statisticsToday.AddDays(-29);
        statisticsHistory.Samples.Add(new Sample { AtUtc = statisticsToday.AddHours(12).ToUniversalTime(), GameId = "1", Game = "Renamed", Viewers = 30 });
        statisticsHistory.Samples.Add(new Sample { AtUtc = statisticsStart.AddTicks(-1).ToUniversalTime(), GameId = "old", Game = "Outside", Viewers = 999 });
        statisticsHistory.Samples.Add(new Sample { AtUtc = statisticsStart.ToUniversalTime(), GameId = "1", Game = "Original", Viewers = 10 });
        statisticsHistory.Samples.Add(new Sample { AtUtc = statisticsToday.AddHours(13).ToUniversalTime(), GameId = "2", Game = "Renamed", Viewers = 20 });
        statisticsHistory.Samples.Add(new Sample { AtUtc = statisticsToday.AddHours(14).ToUniversalTime(), GameId = "", Game = "", Viewers = 0 });
        statisticsHistory.Samples.Add(new Sample { AtUtc = statisticsToday.AddDays(1).ToUniversalTime(), GameId = "future", Game = "Tomorrow", Viewers = 999 });
        var statistics = new ThirtyDayStatistics(statisticsHistory, statisticsToday.AddHours(18));
        Check(statistics.Start == statisticsStart && statistics.End == statisticsToday.AddDays(1) &&
            statistics.Days.Count == 30 && statistics.Total.Count == 4 && statistics.Total.Average == 15 && statistics.Total.Peak == 30,
            "Thirty local calendar days include start and today but exclude outside samples");
        Check(statistics.Days.First().Count == 1 && statistics.Days.Last().Count == 3 &&
            statistics.Days.Last().Average == 50.0 / 3 && statistics.Days.Last().Peak == 30 &&
            statistics.Days.Last().Games.Contains("Renamed") && statistics.Days.Last().Games.Contains("Ohne Kategorie"),
            "Daily viewer statistics and games");
        Check(statistics.Days[1].Count == 0 && !statistics.Days[1].Average.HasValue && !statistics.Days[1].Peak.HasValue,
            "Missing days must not report zero viewers");
        Check(statistics.Games.Count == 3 && statistics.Games.Any(x => x.Game == "Renamed" && x.Count == 2 && x.Average == 20 && x.Peak == 30) &&
            statistics.Games.Any(x => x.Game == "Ohne Kategorie" && x.Average == 0 && x.Peak == 0),
            "Games grouped by ID with latest name and actual zero viewer samples preserved");
        var emptyStatistics = new ThirtyDayStatistics(new History(), new DateTime(2024, 3, 1));
        Check(emptyStatistics.Start == new DateTime(2024, 2, 1) && emptyStatistics.Days.Count == 30 &&
            emptyStatistics.Games.Count == 0 && !emptyStatistics.Total.Average.HasValue && !emptyStatistics.Total.Peak.HasValue,
            "Empty statistics and thirty-day window across leap day");
        string path = Path.Combine(Path.GetTempPath(), "TwitchTRA-test-" + Guid.NewGuid().ToString("N"));
        Store.DirectoryPath = path;
        try
        {
            Directory.CreateDirectory(path);
            string hashFile = Path.Combine(path, "hash-test.bin");
            File.WriteAllText(hashFile, "abc");
            GitHubUpdates.VerifyHash(hashFile, release.Sha256);
            bool badHash = false;
            try { GitHubUpdates.VerifyHash(hashFile, new string('0', 64)); } catch (InvalidDataException) { badHash = true; }
            Check(badHash, "Wrong update hash rejected");
            updateFake.Response = "abc";
            bool badBinary = false;
            try { updater.Download(release, path).GetAwaiter().GetResult(); } catch (BadImageFormatException) { badBinary = true; }
            Check(badBinary && Directory.GetFiles(path, ".TwitchTRA-update-*.tmp").Length == 0, "Invalid binary rejected and cleaned up");
            updateFake.BinaryResponse = File.ReadAllBytes(compiledTestLibrary);
            string validHash;
            using (var sha = SHA256.Create()) validHash = BitConverter.ToString(sha.ComputeHash(updateFake.BinaryResponse)).Replace("-", "").ToLowerInvariant();
            var validRelease = new UpdateRelease {
                Version = new Version(GitHubUpdates.CurrentVersion), DownloadUrl = release.DownloadUrl,
                Sha256 = validHash, Size = updateFake.BinaryResponse.Length
            };
            string downloaded = updater.Download(validRelease, path).GetAwaiter().GetResult();
            Check(File.Exists(downloaded), "Valid matching binary downloaded");
            GitHubUpdates.VerifyHash(downloaded, validHash);
            File.Delete(downloaded);
            validRelease.Version = new Version("1.0.4");
            bool wrongVersion = false;
            try { updater.Download(validRelease, path).GetAwaiter().GetResult(); } catch (InvalidDataException) { wrongVersion = true; }
            Check(wrongVersion && Directory.GetFiles(path, ".TwitchTRA-update-*.tmp").Length == 0, "Mismatched binary version rejected");
            updateFake.Status = HttpStatusCode.Redirect;
            updateFake.RedirectLocation = new Uri("https://example.com/not-trusted");
            bool redirectRejected = false;
            try { updater.Download(validRelease, path).GetAwaiter().GetResult(); } catch (InvalidDataException) { redirectRejected = true; }
            Check(redirectRejected && Directory.GetFiles(path, ".TwitchTRA-update-*.tmp").Length == 0, "Untrusted download host rejected");
            Check(!Store.LoadPreferences().HideLiveViewers, "Live viewer count visible by default");
            Store.SavePreferences(new Preferences { HideLiveViewers = true });
            Check(Store.LoadPreferences().HideLiveViewers, "Hidden live viewer preference persists");
            Store.SavePreferences(new Preferences { HideLiveViewers = false });
            Check(!Store.LoadPreferences().HideLiveViewers, "Live viewer preference can be restored");
            Store.SaveHistory("123", history);
            Store.SaveHistory("123", history);
            var restored = Store.LoadHistory("123");
            Check(restored.HasBaseline && restored.Changes.Count == 2 && restored.Followers[0].Name == "Renamed", "History persistence");
            Check(restored.Moderation.Count == 1 && restored.Moderation[0].MessageId == "event-1", "Moderation persistence");
            Check(restored.SupportEvents.Count == 1 && restored.SupportEvents[0].IsGift, "Support event persistence");
            Check(!Store.LoadHistory("124").HasBaseline, "Accounts separated");
            File.WriteAllText(Path.Combine(path, "history-125.json"), "{\"Samples\":[],\"Followers\":[],\"Changes\":[],\"HasBaseline\":false}");
            var oldHistory = Store.LoadHistory("125");
            Check(oldHistory.Moderation.Count == 0 && oldHistory.SupportEvents.Count == 0, "Previous history format remains compatible");
            Store.SaveTokens(new Tokens { ClientId = "client", AccessToken = "access", RefreshToken = "refresh" });
            Check(Store.LoadTokens().AccessToken == "access", "Token persistence");
            Check(!File.ReadAllText(Path.Combine(path, "session.dat")).Contains("access"), "Token encryption");
            Store.DeleteTokens();
            Check(Store.LoadTokens() == null, "Logout removes tokens");
        }
        finally
        {
            foreach (string file in Directory.GetFiles(path)) File.Delete(file);
            Directory.Delete(path);
        }
        Console.WriteLine("Alle Tests bestanden.");
    }
}
