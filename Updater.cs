using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

[assembly: AssemblyVersion(TwitchTRA.GitHubUpdates.CurrentVersion)]

namespace TwitchTRA
{
    public class UpdateRelease
    {
        public Version Version { get; set; }
        public Uri DownloadUrl { get; set; }
        public string Sha256 { get; set; }
        public long Size { get; set; }
    }

    public class GitHubUpdates
    {
        public const string CurrentVersion = "1.0.3";
        const string ReleaseApi = "https://api.github.com/repos/or4cl3m-org/TwitchTRA/releases/latest";
        const long MaximumSize = 100L * 1024 * 1024;
        readonly HttpClient http;

        public GitHubUpdates() : this(new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })) { }
        internal GitHubUpdates(HttpClient http)
        {
            this.http = http;
            http.DefaultRequestHeaders.UserAgent.ParseAdd("TwitchTRA/" + CurrentVersion);
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            http.Timeout = TimeSpan.FromMinutes(2);
            http.MaxResponseContentBufferSize = 2 * 1024 * 1024;
        }

        public async Task<UpdateRelease> Check()
        {
            using (var response = await http.GetAsync(ReleaseApi))
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                    throw new InvalidOperationException("Kein öffentliches GitHub-Release gefunden oder das Repository ist nicht öffentlich.");
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException("GitHub-Updateprüfung fehlgeschlagen: HTTP " + (int)response.StatusCode);
                string body = await response.Content.ReadAsStringAsync();
                var json = new JavaScriptSerializer { MaxJsonLength = 2 * 1024 * 1024 };
                return ParseRelease(json.Deserialize<Dictionary<string, object>>(body));
            }
        }

        public static UpdateRelease ParseRelease(Dictionary<string, object> release)
        {
            if ((bool)release["draft"] || (bool)release["prerelease"])
                throw new InvalidDataException("Das GitHub-Release ist kein veröffentlichtes stabiles Release.");
            string tag = (string)release["tag_name"];
            if (tag == null || !Regex.IsMatch(tag, @"^v?(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$"))
                throw new InvalidDataException("Das Release-Tag muss das Format v1.2.3 haben.");
            Version version;
            if (!Version.TryParse(tag.TrimStart('v'), out version)) throw new InvalidDataException("Ungültige Release-Version.");
            if (version <= new Version(CurrentVersion)) return null;
            var assets = ((IList)release["assets"]).Cast<Dictionary<string, object>>()
                .Where(x => (string)x["name"] == "TwitchTRA.exe").ToList();
            if (assets.Count != 1) throw new InvalidDataException("Das Release muss genau eine TwitchTRA.exe enthalten.");
            var asset = assets[0];
            if ((string)asset["state"] != "uploaded") throw new InvalidDataException("Die Update-Datei wurde noch nicht vollständig hochgeladen.");
            long size = Convert.ToInt64(asset["size"]);
            if (size <= 0 || size > MaximumSize) throw new InvalidDataException("Ungültige Größe der Update-Datei.");
            string digest = asset.ContainsKey("digest") ? asset["digest"] as string : null;
            if (digest == null || !Regex.IsMatch(digest, "^sha256:[0-9a-fA-F]{64}$"))
                throw new InvalidDataException("GitHub stellt keinen gültigen SHA-256-Wert für das Update bereit.");
            var url = new Uri((string)asset["browser_download_url"]);
            string expectedPath = "/or4cl3m-org/TwitchTRA/releases/download/" + Uri.EscapeDataString(tag) + "/TwitchTRA.exe";
            if (url.Scheme != Uri.UriSchemeHttps || !String.Equals(url.Host, "github.com", StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(url.AbsolutePath, expectedPath, StringComparison.Ordinal) || url.Query.Length != 0 || url.Fragment.Length != 0 || !url.IsDefaultPort)
                throw new InvalidDataException("Die Update-Adresse gehört nicht zum erwarteten GitHub-Release.");
            return new UpdateRelease { Version = version, DownloadUrl = url, Sha256 = digest.Substring(7).ToLowerInvariant(), Size = size };
        }

        static bool AllowedDownloadHost(Uri uri)
        {
            return uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
                (String.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) ||
                 String.Equals(uri.Host, "release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
                 String.Equals(uri.Host, "objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase));
        }

        public async Task<string> Download(UpdateRelease release, string directory)
        {
            string path = Path.Combine(directory, ".TwitchTRA-update-" + Guid.NewGuid().ToString("N") + ".tmp");
            bool created = false;
            try
            {
                Uri url = release.DownloadUrl;
                using (var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2)))
                {
                    for (int redirects = 0; redirects <= 5; redirects++)
                    {
                        if (!AllowedDownloadHost(url)) throw new InvalidDataException("Die Update-Weiterleitung ist nicht erlaubt.");
                        using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token))
                        {
                            int code = (int)response.StatusCode;
                            if (code >= 300 && code < 400)
                            {
                                if (response.Headers.Location == null || redirects == 5) throw new InvalidDataException("Ungültige Update-Weiterleitung.");
                                url = new Uri(url, response.Headers.Location);
                                continue;
                            }
                            if (!response.IsSuccessStatusCode) throw new HttpRequestException("Update-Download fehlgeschlagen: HTTP " + code);
                            using (var input = await response.Content.ReadAsStreamAsync())
                            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                            {
                                created = true;
                                var buffer = new byte[81920];
                                long total = 0;
                                int count;
                                while ((count = await input.ReadAsync(buffer, 0, buffer.Length, timeout.Token)) != 0)
                                {
                                    total += count;
                                    if (total > release.Size) throw new InvalidDataException("Update-Datei ist größer als angegeben.");
                                    await output.WriteAsync(buffer, 0, count, timeout.Token);
                                }
                                if (total != release.Size) throw new InvalidDataException("Update-Datei ist unvollständig.");
                            }
                            VerifyHash(path, release.Sha256);
                            Version binaryVersion = AssemblyName.GetAssemblyName(path).Version;
                            if (binaryVersion.Major != release.Version.Major || binaryVersion.Minor != release.Version.Minor ||
                                binaryVersion.Build != release.Version.Build || binaryVersion.Revision != 0)
                                throw new InvalidDataException("Die Programmversion stimmt nicht mit dem Release-Tag überein.");
                            return path;
                        }
                    }
                }
                throw new InvalidDataException("Zu viele Update-Weiterleitungen.");
            }
            catch
            {
                if (created && File.Exists(path)) File.Delete(path);
                throw;
            }
        }

        public static void VerifyHash(string path, string expected)
        {
            using (var file = File.OpenRead(path))
            using (var sha = SHA256.Create())
            {
                string actual = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
                if (!String.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SHA-256-Prüfung des Updates fehlgeschlagen.");
            }
        }

        public static string InstalledExecutable()
        {
            string assembly = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
            string process = Path.GetFullPath(Process.GetCurrentProcess().MainModule.FileName);
            if (!String.Equals(Path.GetFileName(assembly), "TwitchTRA.exe", StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(assembly, process, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Updates können nur in der installierten TwitchTRA.exe eingespielt werden, nicht in der Vorschau.");
            return assembly;
        }

        static string Encode(string value) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(value)); }

        public static void InstallAfterExit(string target, string candidate, UpdateRelease release)
        {
            if (release.Sha256 == null || !Regex.IsMatch(release.Sha256, "^[0-9a-f]{64}$"))
                throw new InvalidDataException("Ungültige SHA-256-Prüfsumme.");
            string backup = target + ".backup-" + Guid.NewGuid().ToString("N");
            string script = BuildInstallScript(target, candidate, backup, release.Sha256, Process.GetCurrentProcess().Id);
            string shell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
            var start = new ProcessStartInfo(shell, "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)));
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            if (Process.Start(start) == null) throw new InvalidOperationException("Update-Hilfsprozess konnte nicht gestartet werden.");
        }

        internal static string BuildInstallScript(string target, string candidate, string backup, string sha256, int processId)
        {
            return String.Format(@"
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$target = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{0}'))
$candidate = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{1}'))
$backup = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{2}'))
$expected = '{3}'
try {{
  try {{ $app = [Diagnostics.Process]::GetProcessById({4}) }} catch [ArgumentException] {{ $app = $null }}
  if ($app) {{
    if (-not [String]::Equals($app.MainModule.FileName, $target, [StringComparison]::OrdinalIgnoreCase)) {{ throw 'Der ursprüngliche Prozess konnte nicht verifiziert werden.' }}
    if (-not $app.WaitForExit(60000)) {{ throw 'TwitchTRA wurde nicht rechtzeitig beendet.' }}
  }}
  $hash = (Get-FileHash -LiteralPath $candidate -Algorithm SHA256).Hash
  if ($hash -ne $expected) {{ throw 'Die Prüfsumme der Update-Datei ist ungültig.' }}
  [IO.File]::Replace($candidate, $target, $backup)
  try {{ Start-Process -FilePath $target -ErrorAction Stop | Out-Null }}
  catch {{
    try {{ [IO.File]::Replace($backup, $target, [System.Management.Automation.Language.NullString]::Value) }}
    catch {{ throw ('Update-Neustart und Wiederherstellung fehlgeschlagen. Sicherung: ' + $backup + '; ' + $_.Exception.Message) }}
    throw
  }}
  try {{ [IO.File]::Delete($backup) }}
  catch {{ [Windows.Forms.MessageBox]::Show(('Update installiert, Sicherung konnte nicht entfernt werden: ' + $backup + '; ' + $_.Exception.Message), 'TwitchTRA Update') | Out-Null }}
}} catch {{
  [Windows.Forms.MessageBox]::Show(('Update fehlgeschlagen: ' + $_.Exception.Message + [Environment]::NewLine + 'Update-Datei: ' + $candidate), 'TwitchTRA Update') | Out-Null
}}
", Encode(target), Encode(candidate), Encode(backup), sha256, processId);
        }
    }
}
