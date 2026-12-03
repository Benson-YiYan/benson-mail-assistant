using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace BensonMail;

sealed record DownloadProgress(long Bytes, long? Total, string? SourceHost = null, bool Probing = false);
sealed record VerifiedUpdate(UpdateRelease Release, string Path);

sealed class UpdateDownload : IDisposable
{
    internal const long MaximumBytes = 1024L * 1024 * 1024;
    internal const int ProbeBytes = 256 * 1024;
    readonly HttpClient client;
    readonly TimeSpan probeTimeout;
    readonly string cache;
    readonly SemaphoreSlim gate = new(1, 1);
    internal UpdateDownload(string directory, HttpMessageHandler? handler = null, TimeSpan? probeLimit = null)
    {
        cache = directory;
        probeTimeout = probeLimit ?? TimeSpan.FromSeconds(8);
        client = new HttpClient(handler ?? UpdateTransport.SystemHandler()) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MailSecretary/" + UpdateClient.InstalledVersion);
    }
    internal static void ValidateUrl(Uri url)
    {
        if (!url.IsAbsoluteUri || url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length != 0 || url.Fragment.Length != 0)
            throw new InvalidDataException("The update download requires an HTTPS URL without credentials or a fragment.");
    }
    async Task<double?> Probe(Uri url, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(probeTimeout);
        try {
            var watch = Stopwatch.StartNew();
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new RangeHeaderValue(0, ProbeBytes - 1);
            request.Headers.AcceptEncoding.ParseAdd("identity");
            request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            ValidateUrl(response.RequestMessage?.RequestUri ?? url);
            response.EnsureSuccessStatusCode();
            if (response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.From != 0)
                return null;
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            var buffer = new byte[32768];
            var received = 0;
            while (received < ProbeBytes) {
                var count = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, ProbeBytes - received)), timeout.Token).ConfigureAwait(false);
                if (count == 0) break;
                received += count;
            }
            // Range-ignoring servers are closed after at most 256 KiB too; never probe the full package.
            cancellation.ThrowIfCancellationRequested();
            return received > 0 ? received / Math.Max(watch.Elapsed.TotalSeconds, .000001) : null;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { return null; }
        catch (Exception error) when (error is HttpRequestException or IOException) { return null; }
    }
    async Task<List<Uri>> OrderedSources(UpdateRelease release, IProgress<DownloadProgress>? progress, CancellationToken cancellation)
    {
        var sources = new List<Uri> { release.Url };
        if (release.Mirrors != null) foreach (var mirror in release.Mirrors) {
            ValidateUrl(mirror);
            if (!sources.Contains(mirror)) sources.Add(mirror);
        }
        if (sources.Count > 4) throw new InvalidDataException("Too many update sources.");
        if (sources.Count < 2) return sources;
        progress?.Report(new(0, release.Size, null, true));
        var results = await Task.WhenAll(sources.Select(async url => (Url: url, Speed: await Probe(url, cancellation).ConfigureAwait(false)))).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        // Failed probes remain last-resort sources, including servers which reject Range requests.
        return results.OrderByDescending(result => result.Speed ?? -1).Select(result => result.Url).ToList();
    }
    internal async Task<VerifiedUpdate> Download(UpdateRelease release, IProgress<DownloadProgress>? progress, CancellationToken cancellation)
    {
        if (!await gate.WaitAsync(0, cancellation)) throw new InvalidOperationException("An update download is already running.");
        try {
            ValidateUrl(release.Url);
            if (!System.Text.RegularExpressions.Regex.IsMatch(release.Version, @"\A\d{12}\z") ||
                !System.Text.RegularExpressions.Regex.IsMatch(release.Sha256, @"\A[a-fA-F0-9]{64}\z"))
                throw new InvalidDataException("Invalid update version or SHA256.");
            if (release.Size is <= 0 or > MaximumBytes) throw new InvalidDataException("Invalid update size.");
            Directory.CreateDirectory(cache);
            PruneOldPackages(release.Version);
            var sources = await OrderedSources(release, progress, cancellation).ConfigureAwait(false);
            for (var index = 0; index < sources.Count; index++) {
                cancellation.ThrowIfCancellationRequested();
                if (sources.Count > 1) progress?.Report(new(0, release.Size, sources[index].Host));
                try { return await DownloadFrom(release, sources[index], progress, cancellation).ConfigureAwait(false); }
                catch (Exception error) when (!cancellation.IsCancellationRequested && index + 1 < sources.Count &&
                    error is HttpRequestException or TimeoutException or IOException) {
                    // Partial data is bound to this package and source; a later retry can resume it.
                }
            }
            throw new IOException("No update download source completed.");
        }
        finally { gate.Release(); }
    }
    void PruneOldPackages(string version)
    {
        var cutoff = DateTime.UtcNow.AddDays(-7);
        try {
            if ((File.GetAttributes(cache) & FileAttributes.ReparsePoint) != 0) return;
            foreach (var path in Directory.EnumerateFiles(cache)) {
                var name = Path.GetFileName(path);
                var match = System.Text.RegularExpressions.Regex.Match(name,
                    @"\A(?:BensonMail-Setup-(?<version>[0-9]{12})-[A-Fa-f0-9]{64}\.exe|update-(?<version>[0-9]{12})-[A-Fa-f0-9]{64}-[A-Fa-f0-9]{16}\.part)\z");
                if (!match.Success || string.CompareOrdinal(match.Groups["version"].Value, version) >= 0) continue;
                try {
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0 && File.GetLastWriteTimeUtc(path) < cutoff)
                        File.Delete(path);
                } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    string PartialPath(UpdateRelease release, Uri url)
    {
        // Separate each mirror so bytes from independent sources are never mixed.
        var source = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url.AbsoluteUri)))[..16];
        return Path.Combine(cache, "update-" + release.Version + "-" + release.Sha256.ToLowerInvariant() + "-" + source + ".part");
    }
    async Task<VerifiedUpdate> DownloadFrom(UpdateRelease release, Uri url, IProgress<DownloadProgress>? progress, CancellationToken cancellation)
    {
        var partial = PartialPath(release, url);
        var destination = Path.Combine(cache, "BensonMail-Setup-" + release.Version + "-" + release.Sha256.ToLowerInvariant() + ".exe");
        try {
            long received = File.Exists(partial) ? new FileInfo(partial).Length : 0;
            if (received > MaximumBytes || release.Size.HasValue && received > release.Size.Value) {
                File.Delete(partial); received = 0;
            }
            var complete = release.Size.HasValue && received == release.Size.Value;
            if (!complete) {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
                request.Headers.AcceptEncoding.ParseAdd("identity");
                if (received > 0) request.Headers.Range = new RangeHeaderValue(received, null);
                using var headersTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                headersTimeout.CancelAfter(TimeSpan.FromSeconds(45));
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, headersTimeout.Token).ConfigureAwait(false);
                ValidateUrl(response.RequestMessage?.RequestUri ?? url);
                response.EnsureSuccessStatusCode();
                var range = response.Content.Headers.ContentRange;
                if (response.StatusCode == HttpStatusCode.PartialContent) {
                    if (range?.From != received || !range.HasLength || release.Size.HasValue && range.Length != release.Size)
                        throw new InvalidDataException("The resumed update range does not match its manifest.");
                }
                else {
                    // A server may ignore Range. Truncate before writing its complete response.
                    received = 0;
                }
                var declared = response.Content.Headers.ContentLength;
                var total = release.Size ?? range?.Length ?? declared;
                if (total is <= 0 or > MaximumBytes || declared.HasValue && total.HasValue && received + declared.Value != total.Value)
                    throw new InvalidDataException("The update size does not match its manifest.");
                await using var source = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
                await using (var output = new FileStream(partial, received > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 131072, true)) {
                    progress?.Report(new(received, total, url.Host));
                    var buffer = new byte[131072];
                    while (true) {
                        using var idleTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                        idleTimeout.CancelAfter(TimeSpan.FromSeconds(45));
                        var count = await source.ReadAsync(buffer.AsMemory(), idleTimeout.Token).ConfigureAwait(false);
                        if (count == 0) break;
                        received += count;
                        if (received > MaximumBytes || total.HasValue && received > total.Value)
                            throw new InvalidDataException("The update exceeds its declared or allowed size.");
                        await output.WriteAsync(buffer.AsMemory(0, count), cancellation).ConfigureAwait(false);
                        progress?.Report(new(received, total, url.Host));
                    }
                    await output.FlushAsync(cancellation).ConfigureAwait(false);
                }
                cancellation.ThrowIfCancellationRequested();
                if (received == 0 || total.HasValue && received != total.Value) throw new EndOfStreamException("The update download is incomplete.");
            }
            await using (var file = new FileStream(partial, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true)) {
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellation).ConfigureAwait(false));
                if (!string.Equals(actual, release.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SHA256 verification failed. The downloaded installer was discarded.");
            }
            File.Move(partial, destination, true);
            return new(release, destination);
        }
        catch (InvalidDataException) {
            // A malformed range, wrong size or bad hash must never be resumed.
            try { File.Delete(partial); } catch (IOException) { }
            throw;
        }
        catch (OperationCanceledException error) when (!cancellation.IsCancellationRequested) {
            throw new TimeoutException("The update server did not respond for 45 seconds. Please retry.", error);
        }
        // Transport failures and cancellations retain inert .part data for Retry.
    }
    internal static async Task VerifyBeforeInstall(VerifiedUpdate update, CancellationToken cancellation = default)
    {
        ValidateUrl(update.Release.Url);
        await using var file = new FileStream(update.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true);
        if (file.Length is <= 0 or > MaximumBytes) throw new InvalidDataException("Invalid installer size.");
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellation).ConfigureAwait(false));
        if (!string.Equals(hash, update.Release.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The verified installer changed. Please download it again.");
    }
    public void Dispose() => client.Dispose();

    internal sealed class FixtureHandler : HttpMessageHandler
    {
        readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fixture;
        internal FixtureHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fixture) { this.fixture = fixture; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => fixture(request, token);
    }
    sealed class InlineProgress : IProgress<DownloadProgress>
    {
        readonly Action<DownloadProgress> action;
        internal InlineProgress(Action<DownloadProgress> action) { this.action = action; }
        public void Report(DownloadProgress value) => action(value);
    }
    sealed class BrokenReadStream : MemoryStream
    {
        internal BrokenReadStream(byte[] value) : base(value) { }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellation = default) =>
            Position > 0 ? ValueTask.FromException<int>(new IOException("Synthetic transport disconnected after a prefix")) :
            base.ReadAsync(buffer[..Math.Min(7, buffer.Length)], cancellation);
    }
    sealed class CountedReadStream : MemoryStream
    {
        internal long ReadBytes;
        internal CountedReadStream(byte[] value) : base(value) { }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellation = default)
        {
            var count = await base.ReadAsync(buffer, cancellation);
            ReadBytes += count;
            return count;
        }
    }
    internal static async Task<string[]> OfflineTests(string folder)
    {
        var checks = new List<string>();
        void Check(bool condition, string label) { if (!condition) throw new InvalidOperationException(label); checks.Add(label); }
        var bytes = System.Text.Encoding.UTF8.GetBytes("Synthetic installer fixture; never executed.");
        var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var release = new UpdateRelease("209910180900", new Uri("https://download.example.invalid/update.exe"), sha, "Fixture", bytes.Length);
        var cache = Path.Combine(folder, "update-downloads");
        HttpResponseMessage Response(HttpRequestMessage request) => new(HttpStatusCode.OK) { RequestMessage = request, Content = new ByteArrayContent(bytes) };
        using var download = new UpdateDownload(cache, new FixtureHandler((r, _) => Task.FromResult(Response(r))));
        var completed = await download.Download(release, null, default);
        await VerifyBeforeInstall(completed);
        Check(File.ReadAllBytes(completed.Path).Length == bytes.Length && completed.Release == release, "In-app stream download atomically promotes only SHA256-verified installer bound to its manifest");
        File.AppendAllText(completed.Path, "tampered");
        try { await VerifyBeforeInstall(completed); throw new Exception("Tampered installer accepted"); } catch (InvalidDataException) { }
        Check(true, "Installer is reverified immediately before launch; changed packages are rejected");
        try { await download.Download(release with { Sha256 = new string('0', 64) }, null, default); throw new Exception("Bad hash accepted"); } catch (InvalidDataException) { }
        Check(Directory.GetFiles(cache, "*.part").Length == 0, "Wrong SHA256 discards partial update without publishing an installer");
        using var failed = new UpdateDownload(cache, new FixtureHandler((r, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway) { RequestMessage = r })));
        try { await failed.Download(release, null, default); throw new Exception("Bad HTTP accepted"); } catch (HttpRequestException) { }
        using var unsafeDownload = new UpdateDownload(cache, new FixtureHandler((r, _) => { var result = Response(r); result.RequestMessage = new(HttpMethod.Get, "http://unsafe.invalid/a.exe"); return Task.FromResult(result); }));
        try { await unsafeDownload.Download(release, null, default); throw new Exception("Unsafe redirect accepted"); } catch (InvalidDataException) { }
        Check(Directory.GetFiles(cache, "*.part").Length == 0, "HTTP errors and non-HTTPS final redirects never leave executable update data");
        using var cancel = new CancellationTokenSource();
        using var waiting = new UpdateDownload(cache, new FixtureHandler(async (r, token) => { cancel.Cancel(); await Task.Delay(1000, token); return Response(r); }));
        try { await waiting.Download(release, null, cancel.Token); throw new Exception("Cancellation ignored"); } catch (OperationCanceledException) { }
        Check(Directory.GetFiles(cache, "*.part").Length == 0, "Cancelled update removes partial files and does not execute anything");
        using var bodyCancel = new CancellationTokenSource();
        long partialBytes = 0;
        try {
            await download.Download(release, new InlineProgress(value => { partialBytes = value.Bytes; if (value.Bytes > 0) bodyCancel.Cancel(); }), bodyCancel.Token);
            throw new Exception("Streaming cancellation ignored");
        } catch (OperationCanceledException) { }
        Check(partialBytes > 0 && Directory.GetFiles(cache, "*.part").Length > 0,
            "Cancellation after body bytes retains an inert package-bound partial for retry");
        foreach (var part in Directory.GetFiles(cache, "*.part")) File.Delete(part);
        try { await download.Download(release with { Size = bytes.Length + 1 }, null, default); throw new Exception("Wrong declared size accepted"); } catch (InvalidDataException) { }
        Check(Directory.GetFiles(cache, "*.part").Length == 0, "Manifest package length is checked against headers and streamed bytes");
        var retry = await download.Download(release, null, default);
        Check(File.Exists(retry.Path), "A failed or cancelled download can be retried successfully");
        var alternate = new Uri("https://mirror.example.invalid/update.exe");
        var multi = release with { Mirrors = new[] { alternate } };
        var fullRequests = new List<string>();
        var probes = new List<CountedReadStream>();
        using (var choice = new UpdateDownload(cache, new FixtureHandler(async (request, token) => {
            if (request.Headers.Range != null) {
                if (request.Headers.Range.ToString() != "bytes=0-262143") throw new InvalidOperationException("Probe exceeded its 256 KiB range");
                await Task.Delay(request.RequestUri!.Host == release.Url.Host ? 200 : 1, token);
                var stream = new CountedReadStream(new byte[ProbeBytes * 2]);
                lock (probes) probes.Add(stream);
                // Deliberately ignore Range: the client must still cap reads and close the response.
                return new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StreamContent(stream) };
            }
            fullRequests.Add(request.RequestUri!.Host);
            return Response(request);
        }))) {
            var selected = await choice.Download(multi, null, default);
            Check(fullRequests.SequenceEqual(new[] { alternate.Host }) && probes.Count == 2 && probes.All(stream => stream.ReadBytes == ProbeBytes),
                "Bounded concurrent probes select the faster usable source and fetch exactly one complete package, even when servers ignore Range");
            await VerifyBeforeInstall(selected);
        }
        fullRequests.Clear();
        long failedPrefix = 0;
        using (var fallback = new UpdateDownload(cache, new FixtureHandler(async (request, token) => {
            if (request.Headers.Range != null) {
                await Task.Delay(request.RequestUri!.Host == release.Url.Host ? 200 : 1, token);
                return Response(request);
            }
            fullRequests.Add(request.RequestUri!.Host);
            return request.RequestUri.Host == alternate.Host
                ? new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StreamContent(new BrokenReadStream(bytes)) }
                : Response(request);
        }))) {
            var recovered = await fallback.Download(multi, new InlineProgress(value => { if (value.SourceHost == alternate.Host) failedPrefix = Math.Max(failedPrefix, value.Bytes); }), default);
            Check(failedPrefix > 0 && fullRequests.SequenceEqual(new[] { alternate.Host, release.Url.Host }) &&
                File.ReadAllBytes(recovered.Path).SequenceEqual(bytes),
                "A transport failure falls back with a separate source-bound partial and final SHA256 verification");
        }
        foreach (var part in Directory.GetFiles(cache, "*.part")) File.Delete(part);
        var fullBeforeBodyCancel = 0;
        using var multiBodyCancel = new CancellationTokenSource();
        using (var bodyCancelled = new UpdateDownload(cache, new FixtureHandler((request, _) => {
            if (request.Headers.Range == null) fullBeforeBodyCancel++;
            return Task.FromResult(Response(request));
        }))) {
            try {
                await bodyCancelled.Download(multi, new InlineProgress(value => { if (value.Bytes > 0) multiBodyCancel.Cancel(); }), multiBodyCancel.Token);
                throw new Exception("Multi-source streaming cancellation ignored");
            } catch (OperationCanceledException) { }
            Check(fullBeforeBodyCancel == 1,
                "Cancellation during the selected-source download retains resumable data and never starts a fallback transfer");
        }
        foreach (var part in Directory.GetFiles(cache, "*.part")) File.Delete(part);
        var fullAfterProbeCancel = 0;
        using var probeCancel = new CancellationTokenSource();
        using (var cancelledProbe = new UpdateDownload(cache, new FixtureHandler(async (request, token) => {
            if (request.Headers.Range == null) fullAfterProbeCancel++;
            probeCancel.Cancel(); await Task.Delay(1000, token); return Response(request);
        }))) {
            try { await cancelledProbe.Download(multi, null, probeCancel.Token); throw new Exception("Probe cancellation ignored"); }
            catch (OperationCanceledException) { }
            Check(fullAfterProbeCancel == 0 && Directory.GetFiles(cache, "*.part").Length == 0,
                "Cancellation stops every speed probe without starting a complete download or leaving partial files");
        }
        fullRequests.Clear();
        using (var timedProbe = new UpdateDownload(cache, new FixtureHandler(async (request, token) => {
            if (request.Headers.Range != null && request.RequestUri!.Host == release.Url.Host) await Task.Delay(1000, token);
            if (request.Headers.Range == null) fullRequests.Add(request.RequestUri!.Host);
            return Response(request);
        }), TimeSpan.FromMilliseconds(50))) {
            await timedProbe.Download(multi, null, default);
            Check(fullRequests.SequenceEqual(new[] { alternate.Host }), "A timed-out probe does not block a usable alternate source");
        }
        fullRequests.Clear();
        using (var corrupt = new UpdateDownload(cache, new FixtureHandler((request, _) => {
            if (request.Headers.Range == null) fullRequests.Add(request.RequestUri!.Host);
            return Task.FromResult(Response(request));
        }))) {
            try { await corrupt.Download(multi with { Sha256 = new string('0', 64) }, null, default); throw new Exception("Multi-source bad SHA accepted"); }
            catch (InvalidDataException) { }
            Check(fullRequests.Count == 1 && Directory.GetFiles(cache, "*.part").Length == 0,
                "A mirror cannot bypass SHA256 verification; an integrity failure discards the attempt without executing or mixing sources");
        }
        var resumeCache = Path.Combine(folder, "resumable-update-downloads");
        var resumeCalls = 0;
        using (var resumable = new UpdateDownload(resumeCache, new FixtureHandler((request, _) => {
            resumeCalls++;
            if (resumeCalls == 1) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                RequestMessage = request, Content = new StreamContent(new BrokenReadStream(bytes)) });
            var start = request.Headers.Range?.Ranges.First().From ?? 0;
            Check(start == 7, "A retry requests exactly the persisted prefix offset");
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent) {
                RequestMessage = request, Content = new ByteArrayContent(bytes[(int)start..]) };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, bytes.Length - 1, bytes.Length);
            return Task.FromResult(response);
        }))) {
            try { await resumable.Download(release, null, default); throw new Exception("Broken stream accepted"); } catch (IOException) { }
            Check(Directory.GetFiles(resumeCache, "*.part").Length == 1, "A disconnect retains a nonexecutable source-bound prefix");
            var resumed = await resumable.Download(release, null, default);
            await VerifyBeforeInstall(resumed);
            Check(File.ReadAllBytes(resumed.Path).SequenceEqual(bytes) && Directory.GetFiles(resumeCache, "*.part").Length == 0,
                "HTTP 206 resume verifies the entire package before atomic promotion");
        }
        var restartCache = Path.Combine(folder, "resume-server-ignores-range");
        using (var broken = new UpdateDownload(restartCache, new FixtureHandler((request, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StreamContent(new BrokenReadStream(bytes)) })))) {
            try { await broken.Download(release, null, default); } catch (IOException) { }
        }
        using (var restarted = new UpdateDownload(restartCache, new FixtureHandler((request, _) => {
            Check(request.Headers.Range?.Ranges.First().From == 7, "A new updater instance resumes persisted data after app restart");
            return Task.FromResult(Response(request));
        }))) {
            var recovered = await restarted.Download(release, null, default);
            Check(File.ReadAllBytes(recovered.Path).SequenceEqual(bytes), "A server ignoring Range safely restarts from zero without duplicating the saved prefix");
        }
        var invalidRangeCache = Path.Combine(folder, "resume-invalid-range");
        var invalidCalls = 0;
        using (var badRange = new UpdateDownload(invalidRangeCache, new FixtureHandler((request, _) => {
            if (++invalidCalls == 1) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                RequestMessage = request, Content = new StreamContent(new BrokenReadStream(bytes)) });
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent) { RequestMessage = request, Content = new ByteArrayContent(bytes) };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, bytes.Length - 1, bytes.Length);
            return Task.FromResult(response);
        }))) {
            try { await badRange.Download(release, null, default); } catch (IOException) { }
            try { await badRange.Download(release, null, default); throw new Exception("Invalid resume range accepted"); } catch (InvalidDataException) { }
            Check(Directory.GetFiles(invalidRangeCache, "*.part").Length == 0 && Directory.GetFiles(invalidRangeCache, "*.exe").Length == 0,
                "An incorrect HTTP 206 offset discards untrusted partial data and never promotes an installer");
        }
        return checks.ToArray();
    }
}
