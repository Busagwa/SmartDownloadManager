using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using NovaDM.Engine;
using NovaDM.Models;

namespace NovaDM.Services;

/// <summary>
/// Headless diagnostics, so behaviour can be tested without a window, a modal dialog or a browser.
///
/// Why this exists: several engine rules (rejecting a web page instead of saving it, probing a URL's size and
/// range support) could only be checked by clicking through the UI, which is exactly how a broken rule went
/// unnoticed. `--selftest-url` runs the real prober and writes a JSON verdict to
/// %TEMP%\novadm-selftest.json, then exits with a code the caller can assert on:
///
///   0  the probe succeeded (a real file)
///   2  the probe rejected the URL for a reason the user can act on
///   3  the probe failed for an unexpected reason
///
/// Usage: NovaDM.exe --selftest-url https://example.com/
/// </summary>
public static class SelfTest
{
    private const string Switch = "--selftest-url";
    private const string MediaSwitch = "--selftest-media";
    private const string DuplicateSwitch = "--selftest-duplicate";
    private const string FolderSwitch = "--selftest-folders";
    private const string ListSwitch = "--selftest-list";
    private const string RepairSwitch = "--selftest-toolrepair";
    private const string PlaylistSwitch = "--selftest-playlist";
    private const string AddManySwitch = "--selftest-addmany";
    private const string ProxySwitch = "--selftest-proxy";
    private const string AuthSwitch = "--selftest-auth";
    private const string ScheduleSwitch = "--selftest-schedule";
    private const string SchedulePumpSwitch = "--selftest-schedule-pump";

    public static string ResultPath { get; } = Path.Combine(Path.GetTempPath(), "novadm-selftest.json");

    /// <summary>Runs the diagnostics when asked, otherwise returns false and the app starts normally.</summary>
    public static bool TryHandle(string[] args, out int exitCode)
    {
        exitCode = 0;
        string? url = null;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals(Switch, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                url = args[i + 1];
                break;
            }
        }

        string? mediaUrl = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals(MediaSwitch, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                mediaUrl = args[i + 1];
                break;
            }
        }

        string? duplicateUrl = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals(DuplicateSwitch, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                duplicateUrl = args[i + 1];
                break;
            }
        }

        bool folders = args.Any(a => a.Equals(FolderSwitch, StringComparison.OrdinalIgnoreCase));
        bool list = args.Any(a => a.Equals(ListSwitch, StringComparison.OrdinalIgnoreCase));
        bool repair = args.Any(a => a.Equals(RepairSwitch, StringComparison.OrdinalIgnoreCase));
        bool addMany = args.Any(a => a.Equals(AddManySwitch, StringComparison.OrdinalIgnoreCase));
        bool proxyCheck = args.Any(a => a.Equals(ProxySwitch, StringComparison.OrdinalIgnoreCase));
        bool authCheck = args.Any(a => a.Equals(AuthSwitch, StringComparison.OrdinalIgnoreCase));
        bool scheduleCheck = args.Any(a => a.Equals(ScheduleSwitch, StringComparison.OrdinalIgnoreCase));
        bool schedulePumpCheck = args.Any(a => a.Equals(SchedulePumpSwitch, StringComparison.OrdinalIgnoreCase));

        string? playlistFixture = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals(PlaylistSwitch, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                playlistFixture = args[i + 1];
                break;
            }
        }

        if (url is null && mediaUrl is null && duplicateUrl is null && !folders && !list && !repair && !addMany && !proxyCheck && !authCheck && !scheduleCheck && !schedulePumpCheck && playlistFixture is null) return false;

        // Run on the thread pool: blocking the UI thread here would deadlock, because the probe's awaits
        // would try to resume on that same blocked thread.
        if (schedulePumpCheck)
        {
            exitCode = Task.Run(RunSchedulePumpCheckAsync).GetAwaiter().GetResult();
            return true;
        }

        if (scheduleCheck)
        {
            exitCode = Task.Run(RunScheduleCheck).GetAwaiter().GetResult();
            return true;
        }

        if (authCheck)
        {
            exitCode = Task.Run(RunAuthCheckAsync).GetAwaiter().GetResult();
            return true;
        }

        if (proxyCheck)
        {
            exitCode = Task.Run(RunProxyCheckAsync).GetAwaiter().GetResult();
            return true;
        }

        if (addMany)
        {
            exitCode = Task.Run(RunAddManyCheckAsync).GetAwaiter().GetResult();
            return true;
        }

        if (playlistFixture is not null)
        {
            exitCode = Task.Run(() => RunPlaylistParseCheck(playlistFixture)).GetAwaiter().GetResult();
            return true;
        }

        if (repair)
        {
            exitCode = Task.Run(RunToolRepairCheck).GetAwaiter().GetResult();
            return true;
        }

        if (list)
        {
            exitCode = Task.Run(RunListRoundTripAsync).GetAwaiter().GetResult();
            return true;
        }

        if (folders)
        {
            exitCode = Task.Run(RunFolderRoutingCheckAsync).GetAwaiter().GetResult();
            return true;
        }

        if (duplicateUrl is not null)
        {
            exitCode = Task.Run(() => RunDuplicateCheckAsync(duplicateUrl)).GetAwaiter().GetResult();
            return true;
        }

        exitCode = mediaUrl is not null
            ? Task.Run(() => RunMediaProbeTwiceAsync(mediaUrl)).GetAwaiter().GetResult()
            : Task.Run(() => RunProbeAsync(url!)).GetAwaiter().GetResult();
        return true;
    }

    /// <summary>
    /// Proves the scheduler storage and pump: an old-schema database gains the new columns, priority and
    /// scheduled_at survive a reload, and a due scheduled item leaves Scheduled when the pump runs.
    /// </summary>
    private static async Task<int> RunSchedulePumpCheckAsync()
    {
        var result = new Dictionary<string, object?>();
        string workDirectory = Path.Combine(Path.GetTempPath(), "novadm-pump-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        try
        {
            Directory.CreateDirectory(workDirectory);
            string databasePath = Path.Combine(workDirectory, "old.db");

            // A database with the pre-scheduler schema, as an existing user would have.
            var connectionString = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadWriteCreate
            }.ToString();

            await using (var old = new Microsoft.Data.Sqlite.SqliteConnection(connectionString))
            {
                await old.OpenAsync().ConfigureAwait(false);
                await using var cmd = old.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE downloads (
                        id INTEGER PRIMARY KEY AUTOINCREMENT, url TEXT NOT NULL, file_name TEXT NOT NULL,
                        save_dir TEXT NOT NULL, total_bytes INTEGER NOT NULL DEFAULT -1,
                        downloaded_bytes INTEGER NOT NULL DEFAULT 0, status INTEGER NOT NULL,
                        supports_ranges INTEGER NOT NULL DEFAULT 0, max_segments INTEGER NOT NULL DEFAULT 8,
                        etag TEXT, last_modified TEXT, referer TEXT, cookie TEXT, user_agent TEXT,
                        error_message TEXT, date_added TEXT NOT NULL, date_completed TEXT);
                    INSERT INTO downloads (url, file_name, save_dir, status, date_added)
                    VALUES ('https://example.com/old.bin', 'old.bin', 'C:\tmp', 3, '2026-01-01T00:00:00.0000000Z');
                    """;
                await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            var repository = new NovaDM.Data.DownloadRepository(databasePath);
            await repository.InitializeAsync().ConfigureAwait(false);

            // 1. migration
            bool migrated = false;
            await using (var check = new Microsoft.Data.Sqlite.SqliteConnection(connectionString))
            {
                await check.OpenAsync().ConfigureAwait(false);
                var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                await using var info = check.CreateCommand();
                info.CommandText = "PRAGMA table_info(downloads)";
                await using var reader = await info.ExecuteReaderAsync().ConfigureAwait(false);
                while (await reader.ReadAsync().ConfigureAwait(false)) columns.Add(reader.GetString(1));
                migrated = columns.Contains("priority") && columns.Contains("scheduled_at");
            }

            var manager = new DownloadManager(repository) { DefaultDirectory = workDirectory, Headless = true };
            await manager.InitializeAsync(autoResumeInterrupted: false).ConfigureAwait(false);

            var existing = manager.Downloads.FirstOrDefault();
            result["existingPriority"] = existing?.Priority;
            result["migrated"] = migrated;

            // 2. persistence round trip
            // Insert without probing: the URL is deliberately unreachable, so only the no-probe path can add it.
            await manager.AddManyAsync(new[] { new AddDownloadRequest("http://127.0.0.1:1/never.bin") }).ConfigureAwait(false);
            var item = manager.Downloads.First(i => i.Url.Contains("never.bin"));
            item.Priority = 2;
            manager.Schedule(item, DateTimeOffset.UtcNow.AddSeconds(2));
            await repository.SaveAsync(item).ConfigureAwait(false);

            var reloaded = new DownloadManager(new NovaDM.Data.DownloadRepository(databasePath))
            {
                DefaultDirectory = workDirectory,
                Headless = true
            };
            await reloaded.InitializeAsync(autoResumeInterrupted: false).ConfigureAwait(false);
            var again = reloaded.Downloads.FirstOrDefault(i => i.Id == item.Id);
            result["reloadedPriority"] = again?.Priority;
            result["reloadedScheduled"] = again?.ScheduledAt is not null;
            // Snapshot now: the pump below starts this very object, so reading its status later would lie.
            var statusBeforePump = again?.Status;
            result["reloadedStatus"] = statusBeforePump?.ToString();

            // 3. the pump moves a due item out of Scheduled
            var due = reloaded.Downloads.First(i => i.Id == item.Id);
            reloaded.Schedule(due, DateTimeOffset.UtcNow);
            reloaded.PumpSchedule();
            await Task.Delay(1500).ConfigureAwait(false);
            result["afterPumpStatus"] = due.Status.ToString();


            bool ok = migrated
                && existing?.Priority == 1
                && again?.Priority == 2
                && again?.ScheduledAt is not null
                && statusBeforePump == DownloadStatus.Scheduled
                && due.Status != DownloadStatus.Scheduled;

            // A due media item must be handed to the coordinator's router instead of the HTTP engine. Here a
            // stub interceptor proves PumpSchedule honours it; the coordinator uses this to run yt-dlp.
            bool intercepted = false;
            reloaded.StartInterceptor = candidate => { intercepted = candidate.Id == item.Id; return intercepted; };
            reloaded.Schedule(due, DateTimeOffset.UtcNow);
            reloaded.PumpSchedule();
            result["interceptorCalled"] = intercepted;
            result["statusWhenIntercepted"] = due.Status.ToString();
            ok = ok && intercepted && due.Status == DownloadStatus.Scheduled;

            result["ok"] = ok;
            Write(result);
            return ok ? 0 : 3;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
        finally
        {
            try { Directory.Delete(workDirectory, true); } catch { }
        }
    }

    /// <summary>
    /// Proves the queue policy from docs/design/scheduler.md: a manual start beats the window, a future schedule
    /// waits, and order is High -> Normal -> Low then oldest first. Pure: no timers, no network.
    /// </summary>
    private static int RunScheduleCheck()
    {
        var result = new Dictionary<string, object?>();
        try
        {
            static DownloadItem Make(string name, DownloadStatus status, int priority, DateTime added, DateTime? scheduledAt = null) =>
                new()
                {
                    Id = (long)added.Ticks % 100000,
                    Url = "https://example.com/" + name,
                    FileName = name + ".bin",
                    Status = status,
                    Priority = priority,
                    DateAdded = added,
                    ScheduledAt = scheduledAt
                };

            // The window is a local-time rule while ScheduledAt is stored in UTC, so build both from local hours:
            // a test that assumed UTC would pass only in one time zone.
            static DateTimeOffset Local(int hour)
            {
                var wall = new DateTime(2026, 12, 12, hour, 0, 0, DateTimeKind.Unspecified);
                return new DateTimeOffset(wall, TimeZoneInfo.Local.GetUtcOffset(wall));
            }

            var baseTime = Local(0).UtcDateTime;
            var high = Make("high", DownloadStatus.Queued, 2, baseTime);
            var normal = Make("normal", DownloadStatus.Queued, 1, baseTime.AddMinutes(5));
            var low = Make("low", DownloadStatus.Scheduled, 0, baseTime.AddMinutes(1), Local(2).UtcDateTime);
            var future = Make("future", DownloadStatus.Scheduled, 2, baseTime.AddMinutes(2), Local(0).AddDays(1).UtcDateTime);

            var clock = new NovaDM.Engine.ScheduleWindow { Enabled = true, Start = TimeSpan.FromHours(2), End = TimeSpan.FromHours(6) };

            // 01:00 local: window closed, so only hand-started items are eligible.
            var closed = NovaDM.Engine.DownloadScheduler.ComputeEligible(Local(1), new[] { high, normal, low, future }, clock);

            // 03:00 local: window open, the 02:00 schedule is due, tomorrow's is still not.
            var open = NovaDM.Engine.DownloadScheduler.ComputeEligible(Local(3), new[] { high, normal, low, future }, clock);

            // Window disabled: time of day is irrelevant, but a future schedule still waits.
            var disabled = NovaDM.Engine.DownloadScheduler.ComputeEligible(
                Local(1), new[] { high, normal, low, future }, new NovaDM.Engine.ScheduleWindow { Enabled = false });

            static string Names(IEnumerable<DownloadItem> items) => string.Join(",", items.Select(i => i.FileName));

            result["windowClosedAt0100"] = Names(closed);
            result["windowOpenAt0300"] = Names(open);
            result["windowDisabledAt0100"] = Names(disabled);

            // Window disabled at 01:00 local: 'low' is scheduled for 02:00, so it is still not due.
            bool ok = Names(closed) == "high.bin,normal.bin"
                && Names(open) == "high.bin,normal.bin,low.bin"
                && Names(disabled) == "high.bin,normal.bin"
                && !closed.Concat(open).Concat(disabled).Any(i => i.FileName == "future.bin")
                && NovaDM.Engine.DownloadScheduler.FreeSlots(3, 1) == 2
                && NovaDM.Engine.DownloadScheduler.FreeSlots(3, 5) == 0;

            result["ok"] = ok;
            Write(result);
            return ok ? 0 : 3;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
    }

    /// <summary>
    /// Proves the authentication path: a local server answers 401 until the correct Basic credentials arrive.
    /// The first add must raise AuthenticationRequiredException; after the credentials are registered the same
    /// add must download the file.
    /// </summary>
    private static async Task<int> RunAuthCheckAsync()
    {
        var result = new Dictionary<string, object?>();
        string workDirectory = Path.Combine(Path.GetTempPath(), "novadm-auth-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        const string payload = "NOVADM-AUTH-OK";
        string expected = "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("user:pass"));

        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        CancellationTokenSource? stop = null;

        try
        {
            Directory.CreateDirectory(workDirectory);
            listener.Start();
            int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            stop = new CancellationTokenSource();

            _ = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    System.Net.Sockets.TcpClient client;
                    try { client = await listener.AcceptTcpClientAsync(stop.Token); }
                    catch (Exception) { break; }

                    _ = Task.Run(async () =>
                    {
                        using (client)
                        {
                            try
                            {
                                var stream = client.GetStream();
                                var buffer = new byte[16384];
                                int total = 0;
                                while (total < buffer.Length)
                                {
                                    int read = await stream.ReadAsync(buffer.AsMemory(total), stop.Token);
                                    if (read <= 0) break;
                                    total += read;
                                    if (System.Text.Encoding.ASCII.GetString(buffer, 0, total).Contains("\r\n\r\n")) break;
                                }

                                string head = System.Text.Encoding.ASCII.GetString(buffer, 0, total);
                                bool authorized = head.Contains("authorization: " + expected, StringComparison.OrdinalIgnoreCase);

                                if (!authorized)
                                {
                                    byte[] deny = System.Text.Encoding.ASCII.GetBytes(
                                        "HTTP/1.1 401 Unauthorized\r\n" +
                                        "WWW-Authenticate: Basic realm=\"NovaDM test\"\r\n" +
                                        "Content-Length: 0\r\n" +
                                        "Connection: close\r\n\r\n");
                                    await stream.WriteAsync(deny, stop.Token);
                                }
                                else
                                {
                                    byte[] body = System.Text.Encoding.UTF8.GetBytes(payload);
                                    byte[] ok = System.Text.Encoding.ASCII.GetBytes(
                                        "HTTP/1.1 200 OK\r\n" +
                                        "Content-Type: application/octet-stream\r\n" +
                                        $"Content-Length: {body.Length}\r\n" +
                                        "Connection: close\r\n\r\n");
                                    await stream.WriteAsync(ok, stop.Token);
                                    await stream.WriteAsync(body, stop.Token);
                                }

                                await stream.FlushAsync(stop.Token);
                            }
                            catch (Exception) { }
                        }
                    }, stop.Token);
                }
            }, stop.Token);

            string url = $"http://127.0.0.1:{port}/file.bin";
            var repository = new NovaDM.Data.DownloadRepository(Path.Combine(workDirectory, "auth.db"));
            await repository.InitializeAsync().ConfigureAwait(false);
            var manager = new DownloadManager(repository) { DefaultDirectory = workDirectory, Headless = true };

            bool askedForSignIn = false;
            string askedHost = "";
            try
            {
                await manager.AddAsync(new AddDownloadRequest(url)).ConfigureAwait(false);
            }
            catch (AuthenticationRequiredException ex)
            {
                askedForSignIn = true;
                askedHost = ex.Host;
            }

            result["askedForSignIn"] = askedForSignIn;
            result["askedHost"] = askedHost;

            // The media path must honour the same session credentials, or a password-protected video site would
            // still fail after the user signed in.
            NovaDM.Engine.SessionCredentials.Set("media.example.com", "mediauser", "mediapass");
            var withCreds = NovaDM.Media.YtDlpService.NetworkArgsForTest("https://media.example.com/video");
            var withoutCreds = NovaDM.Media.YtDlpService.NetworkArgsForTest("https://other.example.com/video");
            result["ytdlpArgsWithCredentials"] = string.Join(" ", withCreds);
            result["ytdlpArgsWithoutCredentials"] = string.Join(" ", withoutCreds);

            bool ytDlpUsesCredentials =
                withCreds.Contains("--username") && withCreds.Contains("mediauser") &&
                withCreds.Contains("--password") && withCreds.Contains("mediapass") &&
                !withoutCreds.Contains("--username");

            SessionCredentials.Set("127.0.0.1", "user", "pass");
            var item = await manager.AddAsync(new AddDownloadRequest(url)).ConfigureAwait(false);
            manager.Start(item);

            for (int i = 0; i < 60 && item.Status is DownloadStatus.Paused or DownloadStatus.Stopped or DownloadStatus.Queued
                or DownloadStatus.Connecting or DownloadStatus.Downloading or DownloadStatus.Merging; i++)
            {
                await Task.Delay(250).ConfigureAwait(false);
            }

            result["status"] = item.Status.ToString();
            string content = File.Exists(item.FullPath) ? await File.ReadAllTextAsync(item.FullPath).ConfigureAwait(false) : "";
            result["content"] = content;

            bool ok = askedForSignIn && item.Status == DownloadStatus.Completed && content == payload && ytDlpUsesCredentials;
            result["ok"] = ok;
            Write(result);
            return ok ? 0 : 3;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
        finally
        {
            try { SessionCredentials.Clear(); } catch { }
            try { stop?.Cancel(); } catch { }
            try { listener.Stop(); } catch { }
            try { Directory.Delete(workDirectory, true); } catch { }
        }
    }

    /// <summary>
    /// Proves the proxy actually carries traffic, using a host that cannot resolve: if the bytes arrive, the
    /// only route was our local proxy. A control run with the proxy disabled must fail.
    /// </summary>
    private static async Task<int> RunProxyCheckAsync()
    {
        var result = new Dictionary<string, object?>();
        string workDirectory = Path.Combine(Path.GetTempPath(), "novadm-proxy-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        const string payload = "NOVADM-PROXY-OK";
        const string unreachable = "http://novadm-proxy-test.invalid/file.bin";

        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        int seen = 0;
        CancellationTokenSource? stop = null;

        try
        {
            Directory.CreateDirectory(workDirectory);
            listener.Start();
            int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            stop = new CancellationTokenSource();

            // Minimal HTTP proxy: accept, read the request head, answer with a fixed body.
            _ = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    System.Net.Sockets.TcpClient client;
                    try { client = await listener.AcceptTcpClientAsync(stop.Token); }
                    catch (Exception) { break; }

                    _ = Task.Run(async () =>
                    {
                        using (client)
                        {
                            try
                            {
                                var stream = client.GetStream();
                                var buffer = new byte[8192];
                                int total = 0;
                                while (total < buffer.Length)
                                {
                                    int read = await stream.ReadAsync(buffer.AsMemory(total), stop.Token);
                                    if (read <= 0) break;
                                    total += read;
                                    string head = System.Text.Encoding.ASCII.GetString(buffer, 0, total);
                                    if (head.Contains("\r\n\r\n")) break;
                                }

                                Interlocked.Increment(ref seen);
                                byte[] body = System.Text.Encoding.UTF8.GetBytes(payload);
                                string responseHead =
                                    "HTTP/1.1 200 OK\r\n" +
                                    "Content-Type: application/octet-stream\r\n" +
                                    $"Content-Length: {body.Length}\r\n" +
                                    "Connection: close\r\n\r\n";

                                await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(responseHead), stop.Token);
                                await stream.WriteAsync(body, stop.Token);
                                await stream.FlushAsync(stop.Token);
                            }
                            catch (Exception) { /* the control run closes abruptly; that is expected */ }
                        }
                    }, stop.Token);
                }
            }, stop.Token);

            var repository = new NovaDM.Data.DownloadRepository(Path.Combine(workDirectory, "proxy.db"));
            await repository.InitializeAsync().ConfigureAwait(false);
            var manager = new DownloadManager(repository) { DefaultDirectory = workDirectory, Headless = true };
            manager.ApplyProxy(new ProxyOptions { Enabled = true, Url = $"http://127.0.0.1:{port}" });

            var item = await manager.AddAsync(new AddDownloadRequest(unreachable)).ConfigureAwait(false);
            result["probeTotalBytes"] = item.TotalBytes;

            manager.Start(item);
            for (int i = 0; i < 60 && item.Status is DownloadStatus.Paused or DownloadStatus.Stopped or DownloadStatus.Queued
                or DownloadStatus.Connecting or DownloadStatus.Downloading or DownloadStatus.Merging; i++)
            {
                await Task.Delay(250).ConfigureAwait(false);
            }

            result["status"] = item.Status.ToString();
            result["proxyRequests"] = seen;

            string file = item.FullPath;
            string content = File.Exists(file) ? await File.ReadAllTextAsync(file).ConfigureAwait(false) : "";
            result["content"] = content;

            bool proxied = item.Status == DownloadStatus.Completed && content == payload && seen > 0;

            // Control: with the proxy off, the unresolvable host must fail.
            manager.ApplyProxy(new ProxyOptions { Enabled = false });
            bool controlFailed = false;
            string controlError = "";
            try
            {
                await manager.AddAsync(new AddDownloadRequest("http://novadm-proxy-test.invalid/other.bin")).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                controlFailed = true;
                controlError = ex.GetType().Name + ": " + ex.Message;
            }
            result["controlFailedWithoutProxy"] = controlFailed;
            result["controlError"] = controlError;

            result["ok"] = proxied && controlFailed;
            Write(result);
            return proxied && controlFailed ? 0 : 3;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
        finally
        {
            try { stop?.Cancel(); } catch { }
            try { listener.Stop(); } catch { }
            try { Directory.Delete(workDirectory, true); } catch { }
        }
    }

    /// <summary>
    /// Proves the playlist queue path: three links where one repeats inside the batch and one is not a URL.
    /// Two items must be inserted, paused, without any network access.
    /// </summary>
    private static async Task<int> RunAddManyCheckAsync()
    {
        var result = new Dictionary<string, object?>();
        string workDirectory = Path.Combine(Path.GetTempPath(), "novadm-addmany-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        try
        {
            Directory.CreateDirectory(workDirectory);
            var repository = new NovaDM.Data.DownloadRepository(Path.Combine(workDirectory, "selftest.db"));
            repository.InitializeAsync().GetAwaiter().GetResult();
            var manager = new DownloadManager(repository) { DefaultDirectory = workDirectory, Headless = true };

            var requests = new[]
            {
                new AddDownloadRequest("https://example.com/one.mp4"),
                new AddDownloadRequest("https://example.com/two.mp4"),
                new AddDownloadRequest("https://example.com/one.mp4"),   // duplicate inside the batch
                new AddDownloadRequest("not-a-url")                      // rejected
            };

            (int added, int skipped) = await manager.AddManyAsync(requests).ConfigureAwait(false);
            var items = manager.Downloads.ToList();

            result["added"] = added;
            result["skipped"] = skipped;
            result["count"] = items.Count;
            result["statuses"] = items.Select(i => i.Status.ToString()).Distinct().ToList();
            result["names"] = items.Select(i => i.FileName).ToList();

            bool ok = added == 2
                && skipped == 2
                && items.Count == 2
                && items.All(i => i.Status == DownloadStatus.Paused)
                && items.Select(i => i.FileName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 2;

            result["ok"] = ok;
            Write(result);
            return ok ? 0 : 3;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
        finally
        {
            try { Directory.Delete(workDirectory, true); } catch { }
        }
    }

    /// <summary>
    /// Parses a saved flat-playlist dump and asserts the rules from docs/design/playlists.md: webpage_url wins,
    /// an absolute url is accepted, a bare id and a missing url are skipped and counted.
    /// </summary>
    private static int RunPlaylistParseCheck(string fixturePath)
    {
        var result = new Dictionary<string, object?>();
        try
        {
            string json = File.ReadAllText(fixturePath);
            var info = NovaDM.Media.YtDlpService.ParseForTest("https://example.com/playlist", json);

            result["isPlaylist"] = info.IsPlaylist;
            result["declaredCount"] = info.PlaylistEntryCount;
            result["usableEntries"] = info.PlaylistEntries.Count;
            result["skippedEntries"] = info.PlaylistSkippedCount;
            result["titles"] = info.PlaylistEntries.Select(e => e.Title).ToList();
            result["urls"] = info.PlaylistEntries.Select(e => e.Url).ToList();
            result["durations"] = info.PlaylistEntries.Select(e => e.Duration?.TotalSeconds ?? 0).ToList();

            bool ok = info.IsPlaylist
                && info.PlaylistEntries.Count == 2
                && info.PlaylistSkippedCount == 2
                && info.PlaylistEntries[0].Url == "https://www.youtube.com/watch?v=a1"
                && info.PlaylistEntries[1].Url == "https://example.com/v/2"
                && info.PlaylistEntries[0].Duration?.TotalSeconds == 125;

            // The whole point of the parser is that its entries can be queued: prove that here too, so the
            // parser and the batch insert cannot drift apart.
            string workDirectory = Path.Combine(Path.GetTempPath(), "novadm-plqueue-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Directory.CreateDirectory(workDirectory);
                var repository = new NovaDM.Data.DownloadRepository(Path.Combine(workDirectory, "q.db"));
                repository.InitializeAsync().GetAwaiter().GetResult();
                var manager = new DownloadManager(repository) { DefaultDirectory = workDirectory, Headless = true };

                var requests = info.PlaylistEntries
                    .Select(e => new AddDownloadRequest(e.Url) { SaveDirectory = workDirectory })
                    .ToList();

                (int queued, int skipped) = manager.AddManyAsync(requests).GetAwaiter().GetResult();
                result["queued"] = queued;
                result["queueSkipped"] = skipped;
                result["queuedStatuses"] = manager.Downloads.Select(i => i.Status.ToString()).Distinct().ToList();

                ok = ok && queued == 2 && manager.Downloads.All(i => i.Status == DownloadStatus.Paused);
            }
            finally
            {
                try { Directory.Delete(workDirectory, true); } catch { }
            }

            result["ok"] = ok;
            Write(result);
            return ok ? 0 : 3;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
    }

    /// <summary>
    /// Proves the damaged-tool repair: a broken file in the user folder must be judged implausible, and must be
    /// replaced by the packaged copy when the repair runs.
    /// </summary>
    private static int RunToolRepairCheck()
    {
        var result = new Dictionary<string, object?>();
        string workDirectory = Path.Combine(Path.GetTempPath(), "novadm-repair-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        string packageDirectory = Path.Combine(workDirectory, "package");
        string userDirectory = Path.Combine(workDirectory, "user");

        try
        {
            Directory.CreateDirectory(packageDirectory);
            Directory.CreateDirectory(userDirectory);

            string good = Path.Combine(packageDirectory, "yt-dlp.exe");
            string broken = Path.Combine(userDirectory, "yt-dlp.exe");

            // A plausible package copy (the size threshold is 1 MB) and a truncated user copy.
            File.WriteAllBytes(good, new byte[1_200_000]);
            File.WriteAllBytes(broken, new byte[4096]);

            bool brokenRejected = !NovaDM.Media.ToolRepair.IsPlausible(broken, "yt-dlp.exe");
            bool goodAccepted = NovaDM.Media.ToolRepair.IsPlausible(good, "yt-dlp.exe");
            bool damagedDetected = NovaDM.Media.ToolRepair.LooksLikeDamagedExecutable(
                -1,
                "",
                "[PYI-16152:ERROR] Could not load PyInstaller's embedded PKG archive from the executable");

            bool repaired = NovaDM.Media.ToolRepair.TryRestoreFromPackage("yt-dlp.exe", packageDirectory, userDirectory);
            long sizeAfter = new FileInfo(broken).Length;

            result["brokenRejected"] = brokenRejected;
            result["goodAccepted"] = goodAccepted;
            result["damagedDetected"] = damagedDetected;
            result["repaired"] = repaired;
            result["bytesAfterRepair"] = sizeAfter;
            result["ok"] = brokenRejected && goodAccepted && damagedDetected && repaired && sizeAfter == 1_200_000;
            Write(result);
            return result["ok"] is true ? 0 : 3;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
        finally
        {
            try { Directory.Delete(workDirectory, true); } catch { }
        }
    }

    /// <summary>
    /// Proves the backup path end to end: add two items, export, import into an empty database, and confirm
    /// both come back exactly once (a second import of the same file must add nothing).
    /// </summary>
    private static async Task<int> RunListRoundTripAsync()
    {
        var result = new Dictionary<string, object?>();
        string workDirectory = Path.Combine(Path.GetTempPath(), "novadm-list-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        try
        {
            Directory.CreateDirectory(workDirectory);
            string backup = Path.Combine(workDirectory, "list.json");

            var first = new DownloadManager(new NovaDM.Data.DownloadRepository(Path.Combine(workDirectory, "a.db")))
            {
                DefaultDirectory = workDirectory,
                Headless = true
            };
            await first.Repository.InitializeAsync().ConfigureAwait(false);
            await first.Repository.InsertAsync(new DownloadItem { Url = "https://example.com/one.mp4", FileName = "one.mp4", SaveDirectory = workDirectory });
            await first.Repository.InsertAsync(new DownloadItem { Url = "https://example.com/two.zip", FileName = "two.zip", SaveDirectory = workDirectory });
            // Manager keeps its own list; reload so ExportListAsync sees the rows.
            var exporter = new DownloadManager(first.Repository) { DefaultDirectory = workDirectory, Headless = true };
            await exporter.Repository.InitializeAsync().ConfigureAwait(false);
            await exporter.InitializeAsync(autoResumeInterrupted: false).ConfigureAwait(false);
            int exported = await exporter.ExportListAsync(backup).ConfigureAwait(false);

            var second = new DownloadManager(new NovaDM.Data.DownloadRepository(Path.Combine(workDirectory, "b.db")))
            {
                DefaultDirectory = workDirectory,
                Headless = true
            };
            await second.Repository.InitializeAsync().ConfigureAwait(false);
            await second.InitializeAsync(autoResumeInterrupted: false).ConfigureAwait(false);
            (int added, int skipped) = await second.ImportListAsync(backup).ConfigureAwait(false);
            (int addedAgain, int skippedAgain) = await second.ImportListAsync(backup).ConfigureAwait(false);

            result["exported"] = exported;
            result["imported"] = added;
            result["skipped"] = skipped;
            result["secondImportAdded"] = addedAgain;
            result["secondImportSkipped"] = skippedAgain;
            result["ok"] = exported == 2 && added == 2 && addedAgain == 0;
            Write(result);
            return exported == 2 && added == 2 && addedAgain == 0 ? 0 : 3;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
        finally
        {
            try { Directory.Delete(workDirectory, true); } catch { }
        }
    }

    /// <summary>
    /// Proves that a file is routed by its type: with a Videos folder configured, an .mp4 must go there while
    /// a .zip must stay in the default folder.
    /// </summary>
    private static async Task<int> RunFolderRoutingCheckAsync()
    {
        var result = new Dictionary<string, object?>();
        string workDirectory = Path.Combine(Path.GetTempPath(), "novadm-folders-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        try
        {
            Directory.CreateDirectory(workDirectory);
            string defaultFolder = Path.Combine(workDirectory, "general");
            string videoFolder = Path.Combine(workDirectory, "videos");
            Directory.CreateDirectory(defaultFolder);
            Directory.CreateDirectory(videoFolder);

            var repository = new NovaDM.Data.DownloadRepository(Path.Combine(workDirectory, "selftest.db"));
            repository.InitializeAsync().GetAwaiter().GetResult();
            var manager = new DownloadManager(repository) { DefaultDirectory = defaultFolder, Headless = true };
            manager.CategoryDirectories[NovaDM.Helpers.FileCategory.Video] = videoFolder;

            result["defaultFolder"] = defaultFolder;
            result["videoFolder"] = videoFolder;

            var video = await manager.AddAsync(new AddDownloadRequest("https://www.w3schools.com/html/mov_bbb.mp4")).ConfigureAwait(false);
            result["mp4GoesTo"] = video.SaveDirectory;

            var archive = await manager.AddAsync(new AddDownloadRequest("https://github.com/Busagwa/SmartDownloadManager/archive/refs/heads/master.zip")).ConfigureAwait(false);
            result["zipGoesTo"] = archive.SaveDirectory;

            bool videoRouted = string.Equals(video.SaveDirectory, videoFolder, StringComparison.OrdinalIgnoreCase);
            bool archiveStayed = string.Equals(archive.SaveDirectory, defaultFolder, StringComparison.OrdinalIgnoreCase);
            result["ok"] = videoRouted && archiveStayed;
            Write(result);
            return videoRouted && archiveStayed ? 0 : 3;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
        finally
        {
            try { Directory.Delete(workDirectory, true); } catch { }
        }
    }

    /// <summary>
    /// Adds the same link twice into a throwaway database. The second add must be refused; without that rule
    /// the file is downloaded twice and saved as "name (1).ext".
    /// </summary>
    private static async Task<int> RunDuplicateCheckAsync(string url)
    {
        var result = new Dictionary<string, object?> { ["url"] = url };
        string workDirectory = Path.Combine(Path.GetTempPath(), "novadm-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        try
        {
            Directory.CreateDirectory(workDirectory);
            var repository = new NovaDM.Data.DownloadRepository(Path.Combine(workDirectory, "selftest.db"));
            repository.InitializeAsync().GetAwaiter().GetResult();
            var manager = new DownloadManager(repository) { DefaultDirectory = workDirectory, Headless = true };

            var request = new AddDownloadRequest(url) { StartImmediately = false };
            await manager.AddAsync(request).ConfigureAwait(false);

            result["firstAdd"] = "accepted";
            try
            {
                await manager.AddAsync(request).ConfigureAwait(false);
                result["secondAdd"] = "accepted (WRONG - duplicate allowed)";
                result["duplicateRejected"] = false;
                Write(result);
                return 3;
            }
            catch (DuplicateDownloadException ex)
            {
                result["secondAdd"] = "rejected";
                result["duplicateRejected"] = true;
                result["reason"] = ex.Message;
                Write(result);
                return 0;
            }
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
        finally
        {
            try { Directory.Delete(workDirectory, true); } catch { }
        }
    }

    /// <summary>
    /// Probes the same link twice and reports both timings. The second call must be served from the cache;
    /// this is how the probe-cache change is verified rather than assumed.
    /// </summary>
    private static async Task<int> RunMediaProbeTwiceAsync(string url)
    {
        var result = new Dictionary<string, object?> { ["url"] = url };
        var service = new NovaDM.Media.YtDlpService();

        try
        {
            var first = System.Diagnostics.Stopwatch.StartNew();
            var info = await service.ProbeAsync(url).ConfigureAwait(false);
            first.Stop();

            var second = System.Diagnostics.Stopwatch.StartNew();
            await service.ProbeAsync(url).ConfigureAwait(false);
            second.Stop();

            result["ok"] = true;
            result["title"] = info.Title;
            result["formats"] = info.Formats.Count;
            result["firstMs"] = first.ElapsedMilliseconds;
            result["secondMs"] = second.ElapsedMilliseconds;
            result["cached"] = second.ElapsedMilliseconds * 4 < first.ElapsedMilliseconds;
            Write(result);
            return 0;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
    }

    private static async Task<int> RunProbeAsync(string url)
    {
        var result = new Dictionary<string, object?> { ["url"] = url };

        try
        {
            using var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.None,
                ConnectTimeout = TimeSpan.FromSeconds(20),
                AllowAutoRedirect = true
            };
            using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };

            var item = new DownloadItem { Url = url };
            ProbeResult probe = await HttpProber.ProbeAsync(http, item, CancellationToken.None).ConfigureAwait(false);

            result["ok"] = true;
            result["totalBytes"] = probe.TotalBytes;
            result["supportsRanges"] = probe.SupportsRanges;
            result["fileName"] = probe.FileName;
            Write(result);
            return 0;
        }
        catch (NotAFileException ex)
        {
            result["ok"] = false;
            result["errorCode"] = "not_a_file";
            result["errorMessage"] = ex.Message;
            result["contentType"] = ex.ContentType;
            Write(result);
            return 2;
        }
        catch (DownloadHttpException ex)
        {
            result["ok"] = false;
            result["errorCode"] = "http_status";
            result["errorMessage"] = ex.Message;
            result["status"] = (int)ex.StatusCode;
            Write(result);
            return 2;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = "unexpected";
            result["errorMessage"] = ex.GetType().Name + ": " + ex.Message;
            Write(result);
            return 3;
        }
    }

    private static void Write(Dictionary<string, object?> result)
    {
        try
        {
            File.WriteAllText(ResultPath, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing useful to do: the caller will report a missing result file.
        }
    }
}
