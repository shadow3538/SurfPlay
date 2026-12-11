using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Security.Cryptography;

namespace SurfPlay;

public static class FilterListManager
{
    const string HostsUrl = "https://raw.githubusercontent.com/StevenBlack/hosts/master/hosts";
    const string EasyListUrl = "https://easylist.to/easylist/easylist.txt";
    const string EasyPrivacyUrl = "https://easylist.to/easylist/easyprivacy.txt";

    const string UboFiltersUrl = "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters.txt";
    const string UboUnbreakUrl = "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/unbreak.txt";
    const int MaxListBytes = 12 * 1024 * 1024;
    static readonly TimeSpan HostsMaxAge = TimeSpan.FromDays(7);
    static readonly TimeSpan FilterMaxAge = TimeSpan.FromDays(5);
    static readonly HttpClient Http = CreateClient();
    static readonly SemaphoreSlim Gate = new(1, 1);
    static volatile bool _updating;
    static string _status = "Not checked yet";
    static string _lastError = "";

    static string HostsPath => Path.Combine(FileSystem.AppDataDirectory, "adhosts.txt");
    static string EasyListPath => Path.Combine(FileSystem.AppDataDirectory, "easylist.txt");
    static string EasyPrivacyPath => Path.Combine(FileSystem.AppDataDirectory, "easyprivacy.txt");
    static string UboFiltersPath => Path.Combine(FileSystem.AppDataDirectory, "ubo-filters.txt");
    static string UboUnbreakPath => Path.Combine(FileSystem.AppDataDirectory, "ubo-unbreak.txt");

    public static bool IsUpdating => _updating;
    public static string Status => _status;
    public static string LastError => _lastError;
    public static DateTime? LastSuccessfulUpdateUtc
    {
        get
        {
            var raw = Preferences.Get("filter_last_success_utc", "");
            return DateTime.TryParse(raw, null, System.Globalization.DateTimeStyles.RoundtripKind, out var value)
                ? value.ToUniversalTime() : null;
        }
    }

    public static string Summary
    {
        get
        {
            var when = LastSuccessfulUpdateUtc;
            var date = when.HasValue ? when.Value.ToLocalTime().ToString("dd MMM yyyy") : "Never updated";
            return $"{AdBlock.HostRuleCount:N0} network/host rules · {AdBlock.CosmeticRuleCount:N0} cosmetic rules · {AdBlock.UnsupportedRuleCount:N0} skipped · {date}";
        }
    }

    static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SurfPlay", AppInfo.VersionString));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/plain"));
        return client;
    }

    public static Task<bool> InitializeAsync() => UpdateCoreAsync(false);
    public static Task<bool> UpdateNowAsync() => UpdateCoreAsync(true);

    static async Task<bool> UpdateCoreAsync(bool force)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        _updating = true;
        _lastError = "";
        try
        {
            Directory.CreateDirectory(FileSystem.AppDataDirectory);
            var hostTask = EnsureListAsync(HostsUrl, HostsPath, HostsMaxAge, IsValidHosts, force);
            var easyTask = EnsureListAsync(EasyListUrl, EasyListPath, FilterMaxAge, IsValidFilterList, force);
            var privacyTask = EnsureListAsync(EasyPrivacyUrl, EasyPrivacyPath, FilterMaxAge, IsValidFilterList, force);
            var uboTask = EnsureListAsync(UboFiltersUrl, UboFiltersPath, FilterMaxAge, IsValidFilterList, force);
            var unbreakTask = EnsureListAsync(UboUnbreakUrl, UboUnbreakPath, FilterMaxAge, IsValidFilterList, force);
            var results = await Task.WhenAll(hostTask, easyTask, privacyTask, uboTask, unbreakTask).ConfigureAwait(false);

            var hosts = ReadIfPresent(HostsPath, IsValidHosts);
            var easy = ReadIfPresent(EasyListPath, IsValidFilterList);
            var privacy = ReadIfPresent(EasyPrivacyPath, IsValidFilterList);

            var combined = easy + "\n" + ReadIfPresent(UboFiltersPath, IsValidFilterList) + "\n" + ReadIfPresent(UboUnbreakPath, IsValidFilterList);
            AdBlock.LoadFilterData(hosts, combined, privacy);

            var anyUsable = AdBlock.HostRuleCount > 0 || AdBlock.CosmeticRuleCount > 0;
            var allUsable = results.All(x => x.usable);
            var allUpdated = results.All(x => x.updated);
            if (anyUsable && allUsable)
            {
                if (allUpdated)
                    Preferences.Set("filter_last_success_utc", DateTime.UtcNow.ToString("O"));
                _status = allUpdated ? "Filter lists updated" : "Using cached filter lists";
                return allUpdated;
            }

            if (anyUsable)
            {
                _status = "Some filter lists unavailable; valid cached lists remain active";
                return false;
            }

            _status = "No valid filter lists available";
            _lastError = "No cached or newly downloaded filter list passed validation.";
            return false;
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            _status = "Filter update failed; previous lists retained";

            try { AdBlock.LoadFilterData(ReadIfPresent(HostsPath, IsValidHosts), ReadIfPresent(EasyListPath, IsValidFilterList) + "\n" + ReadIfPresent(UboFiltersPath, IsValidFilterList) + "\n" + ReadIfPresent(UboUnbreakPath, IsValidFilterList), ReadIfPresent(EasyPrivacyPath, IsValidFilterList)); } catch { }
            return false;
        }
        finally
        {
            _updating = false;
            Gate.Release();
        }
    }

    static async Task<(bool usable, bool updated)> EnsureListAsync(string url, string path, TimeSpan maxAge, Func<string, bool> validator, bool force)
    {
        try
        {
            var info = new FileInfo(path);
            if (!force && info.Exists && DateTime.UtcNow - info.LastWriteTimeUtc < maxAge)
            {
                var cached = await File.ReadAllTextAsync(path).ConfigureAwait(false);
                if (validator(cached) && EnsureIntegrity(path, cached, true)) return (true, false);
            }

            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var finalUri = response.RequestMessage?.RequestUri;
            if (finalUri == null || finalUri.Scheme != Uri.UriSchemeHttps || !IsAllowedSourceHost(finalUri.Host))
                throw new InvalidDataException("Filter source redirected to an untrusted or non-HTTPS host.");
            if (response.Content.Headers.ContentLength is long length && (length <= 0 || length > MaxListBytes))
                throw new InvalidDataException("Filter list size is outside the accepted limit.");

            await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using var memory = new MemoryStream();
            var buffer = new byte[32 * 1024];
            while (true)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length)).ConfigureAwait(false);
                if (read <= 0) break;
                if (memory.Length + read > MaxListBytes) throw new InvalidDataException("Filter list exceeded the accepted size limit.");
                memory.Write(buffer, 0, read);
            }

            var text = Encoding.UTF8.GetString(memory.ToArray()).TrimStart('\uFEFF');
            if (!validator(text)) throw new InvalidDataException("Downloaded filter list did not pass format validation.");

            if (!path.EndsWith("ubo-unbreak.txt", StringComparison.Ordinal))
            {
                var rules = text.Split('\n').Count(l => l.Length > 3 && !l.StartsWith('!') && !l.StartsWith('['));
                var exceptions = text.Split('\n').Count(l => l.StartsWith("@@", StringComparison.Ordinal));
                if (rules > 0 && exceptions * 100 / rules > 40) throw new InvalidDataException("Downloaded filter list looks unsafe (too many exceptions).");
            }
            // Preserve only a known-good previous list for rollback.
            try
            {
                if (File.Exists(path))
                {
                    var previous = await File.ReadAllTextAsync(path).ConfigureAwait(false);
                    if (validator(previous) && EnsureIntegrity(path, previous, true))
                    {
                        File.Copy(path, path + ".bak", true);
                        await WriteAtomicallyAsync(path + ".bak.sha256", HashText(previous)).ConfigureAwait(false);
                    }
                }
            }
            catch { }
            await WriteAtomicallyAsync(path, text).ConfigureAwait(false);
            await WriteAtomicallyAsync(path + ".sha256", HashText(text)).ConfigureAwait(false);
            return (true, true);
        }
        catch (Exception ex)
        {
            _lastError = string.IsNullOrWhiteSpace(_lastError) ? ex.Message : _lastError + " | " + ex.Message;

            try
            {
                if (File.Exists(path))
                {
                    var activeText = await File.ReadAllTextAsync(path).ConfigureAwait(false);
                    if (validator(activeText) && EnsureIntegrity(path, activeText, true)) return (true, false);
                }
            }
            catch { }

            // If the active list is damaged, restore the last validated backup atomically.
            try
            {
                var backup = path + ".bak";
                if (File.Exists(backup))
                {
                    var backupText = await File.ReadAllTextAsync(backup).ConfigureAwait(false);
                    if (validator(backupText) && EnsureIntegrity(backup, backupText, true))
                    {
                        await WriteAtomicallyAsync(path, backupText).ConfigureAwait(false);
                        await WriteAtomicallyAsync(path + ".sha256", HashText(backupText)).ConfigureAwait(false);
                        return (true, false);
                    }
                }
            }
            catch { }
            return (false, false);
        }
    }

    static async Task WriteAtomicallyAsync(string path, string content)
    {
        var temp = path + ".download.tmp";
        try
        {
            await File.WriteAllTextAsync(temp, content, new UTF8Encoding(false)).ConfigureAwait(false);
            if (File.Exists(path)) File.Move(temp, path, true);
            else File.Move(temp, path);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    static string ReadIfPresent(string path, Func<string, bool> validator)
    {
        try
        {
            if (!File.Exists(path)) return "";
            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > MaxListBytes) return "";
            var text = File.ReadAllText(path);
            if (validator(text) && EnsureIntegrity(path, text, true)) return text;
            var backup = path + ".bak";
            if (!File.Exists(backup)) return "";
            var backupText = File.ReadAllText(backup);
            if (!validator(backupText) || !EnsureIntegrity(backup, backupText, true)) return "";
            try
            {
                File.Copy(backup, path, true);
                File.WriteAllText(path + ".sha256", HashText(backupText), new UTF8Encoding(false));
            }
            catch { }
            return backupText;
        }
        catch { return ""; }
    }

    static string HashText(string content) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    static bool EnsureIntegrity(string path, string content, bool createLegacySidecar)
    {
        try
        {
            var expected = HashText(content);
            var sidecar = path + ".sha256";
            if (!File.Exists(sidecar))
            {
                if (!createLegacySidecar) return false;
                File.WriteAllText(sidecar, expected, new UTF8Encoding(false));
                return true;
            }
            var actual = File.ReadAllText(sidecar).Trim();
            return actual.Length == expected.Length && string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    static bool IsAllowedSourceHost(string host) =>
        host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("easylist.to", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("www.easylist.to", StringComparison.OrdinalIgnoreCase);

    static bool IsValidHosts(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var valid = 0;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && (parts[0] == "0.0.0.0" || parts[0] == "127.0.0.1") && IsValidHost(parts[1]))
                valid++;
            if (valid >= 100) return true;
        }
        return false;
    }

    static bool IsValidFilterList(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length < 1000) return false;
        var hasRules = text.Contains("||", StringComparison.Ordinal) || text.Contains("##", StringComparison.Ordinal);
        var hasHeader = text.Contains("easylist", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("easyprivacy", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("[Adblock Plus", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("! Title:", StringComparison.OrdinalIgnoreCase);
        return hasRules && hasHeader;
    }

    static bool IsValidHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Length > 253 || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return false;
        if (IPAddress.TryParse(host, out _)) return false;
        return host.Contains('.') && host.All(c => char.IsLetterOrDigit(c) || c == '.' || c == '-');
    }
}
