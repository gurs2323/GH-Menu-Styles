using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace HeroSkinsStudio
{
    /// <summary>One song a phone asked for, and how far it has got.</summary>
    sealed class PhoneJob
    {
        public int Id { get; set; }
        public string Title { get; set; }
        public string Group { get; set; }
        public string State { get; set; } = "queued";
        public string Message { get; set; } = "Waiting its turn…";
        public string From { get; set; }
        public DateTime When { get; set; } = DateTime.Now;
        public string What { get; set; }        // what was asked for (chart hash or song), to spot repeats
        public EncoreChart Chart { get; set; }   // a chart to add, or
        public SongInfo Make { get; set; }       // a song to make
        public bool Video { get; set; }
    }

    /// <summary>The phone companion's web server: a small site on the home network (Kestrel, port 8765 by default)
    /// that serves the phone page and a JSON API to search Chorus Encore and add songs. Every API call needs the
    /// secret key from the QR code link, so only people who scanned it can add songs. Songs are added one at a time
    /// in the order they were asked for, with the same pipeline as the Get songs page.</summary>
    static class PhoneServer
    {
        static WebApplication _app;
        static CancellationTokenSource _cts;
        static Channel<PhoneJob> _queue;
        static int _nextId;
        static readonly ConcurrentDictionary<string, EncoreChart> Seen = new();   // charts phones have been shown, by md5
        static readonly ConcurrentDictionary<string, SongInfo> Found = new();    // songs phones have looked up, by id
        static readonly List<PhoneJob> _jobs = new();

        public static bool Running => _app != null;
        /// <summary>For tests: listen on this PC only (no firewall prompt, phones can't connect).</summary>
        public static bool LocalOnly { get; set; }
        public static int Port { get; private set; } = 8765;
        public static string Key { get; private set; }
        public static string Address { get; private set; }
        public static string Url => $"http://{Address}:{Port}/?k={Key}";
        /// <summary>A line for the Phone page's activity log (raised on any thread).</summary>
        public static event Action<string> Log;
        /// <summary>The job list changed (raised on any thread).</summary>
        public static event Action JobsChanged;

        static string KeyFile => Path.Combine(Paths.Cache, "phone.txt");

        public static List<PhoneJob> Jobs { get { lock (_jobs) return _jobs.ToList(); } }

        static void Say(string s) => Log?.Invoke($"{DateTime.Now:HH:mm:ss}  {s}");

        // ---- key and address -------------------------------------------------------------------------------------

        static void LoadKey()
        {
            if (LocalOnly) { Port = 8799; Key = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant(); return; }   // tests leave the real link alone
            try
            {
                foreach (var l in File.ReadAllLines(KeyFile))
                {
                    if (l.StartsWith("key=")) Key = l[4..];
                    if (l.StartsWith("port=") && int.TryParse(l[5..], out var p) && p > 1024 && p < 65536) Port = p;
                }
            }
            catch { }
            if (string.IsNullOrEmpty(Key) || Key.Length < 10) NewKey();
        }

        /// <summary>Makes a new secret key: phones with the old QR code can no longer add songs.</summary>
        public static void NewKey()
        {
            Key = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
            try { File.WriteAllLines(KeyFile, new[] { "key=" + Key, "port=" + Port }); } catch { }
        }

        /// <summary>This PC's address on the home network: the IPv4 address of a connected adapter that has a
        /// gateway (Wi-Fi or Ethernet), skipping virtual adapters.</summary>
        static string LanAddress()
        {
            var cands = new List<(IPAddress Ip, int Rank)>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var props = ni.GetIPProperties();
                bool gw = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                bool virt = System.Text.RegularExpressions.Regex.IsMatch(ni.Description + " " + ni.Name, "virtual|vmware|hyper-v|vethernet|wsl|tap|vpn|tailscale|zerotier", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                foreach (var a in props.UnicastAddresses)
                {
                    if (a.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var s = a.Address.ToString();
                    if (s.StartsWith("169.254.") || s.StartsWith("127.")) continue;
                    cands.Add((a.Address, (gw ? 0 : 10) + (virt ? 5 : 0)));
                }
            }
            return cands.OrderBy(c => c.Rank).Select(c => c.Ip.ToString()).FirstOrDefault() ?? "127.0.0.1";
        }

        // ---- start / stop ------------------------------------------------------------------------------------------

        public static async Task Start()
        {
            if (Running) return;
            LoadKey();
            Address = LanAddress();
            _ = Library.EnsureLoaded();

            var b = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
            b.Logging.ClearProviders();
            b.WebHost.UseKestrel(o => { if (LocalOnly) o.ListenLocalhost(Port); else o.ListenAnyIP(Port); });
            var app = b.Build();

            // every API call needs the key from the QR code
            app.Use(async (ctx, next) =>
            {
                if (ctx.Request.Path.StartsWithSegments("/api") && ctx.Request.Query["k"] != Key)
                {
                    ctx.Response.StatusCode = 401;
                    await ctx.Response.WriteAsJsonAsync(new { error = "This link has expired. Scan the QR code on the PC again." });
                    return;
                }
                await next();
            });

            app.MapGet("/", (HttpContext ctx) => Results.Content(PhonePage.Html, "text/html; charset=utf-8"));
            app.MapGet("/api/info", Info);
            app.MapGet("/api/search", Search);
            app.MapPost("/api/add", Add);
            app.MapGet("/api/find", Find);
            app.MapGet("/api/charts", Charts);
            app.MapPost("/api/make", Make);
            app.MapGet("/api/jobs", (HttpContext ctx) => Results.Json(Jobs.OrderByDescending(j => j.Id).Take(40).Select(j => new { j.Id, j.Title, j.Group, j.State, j.Message, j.From, when = j.When.ToString("HH:mm") })));

            _cts = new CancellationTokenSource();
            _queue = Channel.CreateUnbounded<PhoneJob>();
            try { await app.StartAsync(); }
            catch (Exception e)
            {
                await app.DisposeAsync();
                throw new Exception(e is IOException || e.InnerException is SocketException ? $"Port {Port} is already in use by another program." : e.Message);
            }
            _app = app;
            _ = Task.Run(() => Worker(_cts.Token));
            Say($"Phone link on: {Url}");
        }

        public static async Task Stop()
        {
            if (!Running) return;
            _cts.Cancel();
            _queue.Writer.TryComplete();
            var app = _app; _app = null;
            try { await app.StopAsync(); await app.DisposeAsync(); } catch { }
            Say("Phone link off.");
        }

        // ---- API ---------------------------------------------------------------------------------------------------

        static IResult Info()
        {
            var saveTo = Library.DefaultSaveTo();
            return Results.Json(new
            {
                pc = Environment.MachineName,
                groups = Library.Groups,
                saveTo = Library.Folders.FirstOrDefault(f => f.Path == saveTo).Label,
                video = Library.FindVideoDefault,
                ready = Library.Loaded,
            });
        }

        static async Task<IResult> Search(HttpContext ctx, string q, int? page)
        {
            await Library.EnsureLoaded();
            var (charts, found) = await ChartLibrary.Search(string.IsNullOrWhiteSpace(q) ? "*" : q, Math.Max(1, page ?? 1), ctx.RequestAborted);
            foreach (var c in charts) { Library.MarkCopies(c); Seen[c.Md5] = c; }
            return Results.Json(new
            {
                found,
                results = charts.Select(c => new
                {
                    md5 = c.Md5, name = c.Name, artist = c.Artist, album = c.Album, genre = c.Genre, year = c.Year, charter = c.Charter,
                    length = c.LengthText, video = c.HasVideo, art = c.AlbumArtUrl, parts = c.PartsText,
                    have = c.SameChart ? "chart" : c.InLibrary ? "song" : "",
                    where = c.Copies.Select(s => (s.Pack != "" ? s.Pack : "top folder") + (s.Charter != "" ? $" (charted by {s.Charter})" : "")).Distinct().Take(3).ToList(),
                    suggest = Library.SuggestGroup(c),
                    queued = Jobs.Any(j => j.What == c.Md5 && j.State != "failed"),
                }),
            });
        }

        public sealed class AddRequest { public string md5 { get; set; } public string group { get; set; } public bool? video { get; set; } public string from { get; set; } }

        static IResult Add(AddRequest r)
        {
            if (r?.md5 == null || !Seen.TryGetValue(r.md5, out var c)) return Results.Json(new { error = "Search for the song again, then add it." }, statusCode: 404);
            var group = (r.group ?? "").Trim();
            if (group.Length > 40 || !Library.ValidGroup(group)) return Results.Json(new { error = "That group name can't be used." }, statusCode: 400);
            return Enqueue(new PhoneJob { What = c.Md5, Chart = c, Title = $"{c.Artist} - {c.Name}", Group = group, Video = r.video ?? Library.FindVideoDefault }, r.from);
        }

        static IResult Enqueue(PhoneJob job, string who)
        {
            var from = string.IsNullOrWhiteSpace(who) ? null : new string(who.Trim().Take(24).ToArray());
            var group = job.Group;
            job.From = from;
            lock (_jobs)
            {
                var dup = _jobs.FirstOrDefault(j => j.What == job.What && j.State is "queued" or "adding" or "done");
                if (dup != null) return Results.Json(new { id = dup.Id, already = true });
                if (_jobs.Count(j => j.State == "queued") >= 30) return Results.Json(new { error = "Lots of songs are waiting already. Try again in a few minutes." }, statusCode: 429);
                job.Id = Interlocked.Increment(ref _nextId);
                _jobs.Add(job); if (_jobs.Count > 200) _jobs.RemoveAt(0);
            }
            _queue.Writer.TryWrite(job);
            Say($"Phone{(from != null ? $" ({from})" : "")} asked {(job.Make != null ? "to make" : "for")} {job.Title}" + (group.Length > 0 ? $" → {group}" : ""));
            JobsChanged?.Invoke();
            return Results.Json(new { id = job.Id });
        }

        // ---- making a song that has no chart -----------------------------------------------------------------------

        static string MakeKey(SongInfo s) => "make:" + ChartLibrary.Key(s.Artist, s.Title);

        /// <summary>Songs for a Spotify, Apple Music or YouTube link, or for typed words.</summary>
        static async Task<IResult> Find(HttpContext ctx, string q)
        {
            await Library.EnsureLoaded();
            List<SongInfo> res;
            try { res = await MusicLink.Find(q != null && q.Length > 600 ? q[..600] : q, ctx.RequestAborted); }
            catch (OperationCanceledException) { throw; }
            catch (System.Net.Http.HttpRequestException) { return Results.Json(new { error = "Couldn't reach the music service. Check the link, or type the artist and title." }, statusCode: 502); }
            catch (Exception e) { return Results.Json(new { error = e.Message }, statusCode: 400); }
            if (Found.Count > 2000) Found.Clear();
            return Results.Json(new
            {
                link = MusicLink.FindLink(q) != null,
                results = res.Select(s =>
                {
                    Found[s.Id] = s;
                    var probe = new EncoreChart { Artist = s.Artist, Name = s.Title, Genre = s.Genre };
                    Library.MarkCopies(probe);
                    return new
                    {
                        id = s.Id, name = s.Title, artist = s.Artist, album = s.Album, genre = s.Genre, year = s.Year, source = s.Source,
                        length = s.LengthSec > 0 ? $"{(int)s.LengthSec / 60}:{(int)s.LengthSec % 60:00}" : "", seconds = s.LengthSec, art = s.ArtUrl,
                        have = probe.InLibrary ? "song" : "",
                        where = probe.Copies.Select(k => (k.Pack != "" ? k.Pack : "top folder") + (k.Charter != "" ? $" (charted by {k.Charter})" : "")).Distinct().Take(3).ToList(),
                        suggest = Library.SuggestGroup(probe), queued = Jobs.Any(j => j.What == MakeKey(s) && j.State != "failed"),
                    };
                }).ToList(),
            });
        }

        /// <summary>How many charts made by people exist for a song: those play better than an auto-chart.</summary>
        static async Task<IResult> Charts(HttpContext ctx, string id)
        {
            if (id == null || !Found.TryGetValue(id, out var s)) return Results.Json(new { count = 0 });
            try
            {
                var key = ChartLibrary.Key(s.Artist, s.Title);
                var (charts, _) = await ChartLibrary.Search(s.Title + " " + s.Artist.Split(',')[0], 1, ctx.RequestAborted);
                return Results.Json(new { count = charts.Count(c => ChartLibrary.Key(c.Artist, c.Name) == key) });
            }
            catch (OperationCanceledException) { throw; }
            catch { return Results.Json(new { count = 0 }); }
        }

        public sealed class MakeRequest { public string id { get; set; } public string group { get; set; } public bool? video { get; set; } public string from { get; set; } }

        static IResult Make(MakeRequest r)
        {
            if (r?.id == null || !Found.TryGetValue(r.id, out var s)) return Results.Json(new { error = "Look the song up again, then make it." }, statusCode: 404);
            var group = (r.group ?? "").Trim();
            if (group.Length > 40 || !Library.ValidGroup(group)) return Results.Json(new { error = "That group name can't be used." }, statusCode: 400);
            if (s.LengthSec > 900) return Results.Json(new { error = "That's longer than 15 minutes. Pick a single song." }, statusCode: 400);
            if (!VideoTools.ToolsPresent(out var missing)) return Results.Json(new { error = $"The PC can't make songs yet: {missing} is missing." }, statusCode: 503);
            return Enqueue(new PhoneJob { What = MakeKey(s), Make = s, Title = $"{s.Artist} - {s.Title}", Group = group, Video = r.video ?? Library.FindVideoDefault }, r.from);
        }

        // ---- worker: one song at a time -------------------------------------------------------------------------

        static async Task Worker(CancellationToken ct)
        {
            try
            {
                await foreach (var job in _queue.Reader.ReadAllAsync(ct))
                {
                    void Update(string state, string msg) { job.State = state; job.Message = msg; JobsChanged?.Invoke(); }
                    Update("adding", job.Make != null ? "Getting the music…" : "Downloading the chart…");
                    try
                    {
                        await Library.EnsureLoaded();
                        var saveTo = Library.DefaultSaveTo();
                        if (saveTo == null) { Update("failed", "Clone Hero has no song folder set up."); continue; }
                        var parent = Library.ParentFor(saveTo, job.Group);
                        Say($"Adding {job.Title}…");
                        void Progress(string line)
                        {
                            if (string.IsNullOrWhiteSpace(line)) return;
                            if (!line.StartsWith("[download]")) Say("   " + line);
                            job.Message = line.StartsWith("[download]") ? "Downloading… " + line[10..].Trim() : Short(line);
                            JobsChanged?.Invoke();
                        }
                        if (job.Make != null)
                        {
                            var made = await SongMaker.MakeFrom(job.Make, parent, job.Group, job.Video, Progress, ct);
                            Update("done", "Made with a draft chart" + (made.Video ? " and a music video" : "") + ". Scan songs in Clone Hero to play it.");
                            Say($"Done: {job.Title}");
                            continue;
                        }
                        var (folder, video) = await Library.AddChart(job.Chart, parent, job.Group, job.Video, true, Progress, ct);
                        Update("done", video ? "Added with a music video. Scan songs in Clone Hero to play it." : "Added. Scan songs in Clone Hero to play it.");
                        Say($"Done: {job.Title}");
                    }
                    catch (OperationCanceledException) { Update("failed", "Stopped on the PC."); throw; }
                    catch (Exception e) { Update("failed", "Couldn't add it: " + e.Message); Say($"Failed: {job.Title}: {e.Message}"); }
                }
            }
            catch (OperationCanceledException) { }
            catch (ChannelClosedException) { }
            // anything still waiting when the link was switched off
            lock (_jobs) foreach (var j in _jobs.Where(j => j.State is "queued" or "adding")) { j.State = "failed"; j.Message = "The phone link was switched off on the PC."; }
            JobsChanged?.Invoke();
        }

        static string Short(string s) => s.Length > 120 ? s[..117] + "…" : s;
    }
}
