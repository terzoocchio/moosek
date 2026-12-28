using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Moosek.Online
{
    /// <summary>Il messaggio è già adatto a chi usa il programma.</summary>
    internal sealed class OnlineException : Exception
    {
        public OnlineException(string message, Exception? inner = null) : base(message, inner) { }
    }

    internal interface IWeb
    {
        /// <returns>Il contenuto, o null se l'indirizzo non esiste (404).</returns>
        /// <exception cref="OnlineException"/>
        Task<byte[]?> Get(string url, CancellationToken cancel);
    }

    /// <summary>Lascia passare al massimo <c>count</c> richieste per intervallo. I servizi gratuiti si trattano con riguardo.</summary>
    internal sealed class Throttle
    {
        private readonly Queue<DateTime> _recent = new Queue<DateTime>();
        private readonly SemaphoreSlim _turn = new SemaphoreSlim(1);
        private readonly int _count;
        private readonly TimeSpan _window;
        public Throttle(int count, TimeSpan window) { _count = count; _window = window; }

        public async Task Wait(CancellationToken cancel)
        {
            await _turn.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                if (_recent.Count >= _count)
                {
                    var pause = _recent.Dequeue() + _window - DateTime.UtcNow;
                    if (pause > TimeSpan.Zero) await Task.Delay(pause, cancel).ConfigureAwait(false);
                }
                _recent.Enqueue(DateTime.UtcNow);
            }
            finally { _turn.Release(); }
        }
    }

    /// <summary>L'unica porta verso internet: limiti di frequenza, un secondo tentativo, errori comprensibili.</summary>
    internal sealed class Web : IWeb
    {
        private const int MaxBytes = 12 * 1024 * 1024;
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
        private readonly Lazy<HttpClient> _client = new Lazy<HttpClient>(Prepare);
        private readonly ConcurrentDictionary<string, Throttle> _throttles = new ConcurrentDictionary<string, Throttle>();

        private static HttpClient Prepare()
        {
            ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, 6);
            // Di norma decide Windows; se qualcuno ha fissato una versione vecchia, si aggiunge quella che i servizi pretendono.
            if (ServicePointManager.SecurityProtocol != SecurityProtocolType.SystemDefault) ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate }) { Timeout = Patience };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Moosek/1.0");
            return client;
        }

        private static Throttle LimitOf(string host) =>
            host == "itunes.apple.com" ? new Throttle(18, TimeSpan.FromMinutes(1)) :
            host == "api.deezer.com" ? new Throttle(40, TimeSpan.FromSeconds(5)) :
            host.EndsWith(".dzcdn.net", StringComparison.Ordinal) || host.EndsWith(".mzstatic.com", StringComparison.Ordinal) ? new Throttle(20, TimeSpan.FromSeconds(1)) : // solo immagini
            new Throttle(20, TimeSpan.FromSeconds(4));

        public async Task<byte[]?> Get(string url, CancellationToken cancel)
        {
            var address = new Uri(url);
            if (address.Scheme != "https") throw new OnlineException("Indirizzo non sicuro.");
            var throttle = _throttles.GetOrAdd(address.Host, LimitOf);
            if (!_client.IsValueCreated) await Task.Run(() => _client.Value, cancel).ConfigureAwait(false); // costa decine di millisecondi: solo se serve, e mai nel thread dell'interfaccia
            for (int attempt = 0; ; attempt++)
            {
                await throttle.Wait(cancel).ConfigureAwait(false);
                try
                {
                    using var response = await _client.Value.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
                    if (response.StatusCode == HttpStatusCode.NotFound) return null;
                    if ((int)response.StatusCode == 429 || (int)response.StatusCode >= 500)
                    {
                        if (attempt == 0)
                        {
                            await Task.Delay((int)response.StatusCode == 429 ? 5000 : 800, cancel).ConfigureAwait(false);
                            continue;
                        }
                        throw new OnlineException(ServiceName(address.Host) + " in questo momento non risponde.");
                    }
                    if (!response.IsSuccessStatusCode) throw new OnlineException(ServiceName(address.Host) + " ha rifiutato la richiesta.");
                    return await ReadBody(response, Patience, cancel).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
                {
                    if (attempt > 0) throw new OnlineException(ServiceName(address.Host) + " non risponde.");
                }
                catch (Exception e) when (e is HttpRequestException || e is IOException)
                {
                    if (attempt > 0) throw new OnlineException(System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable()
                        ? ServiceName(address.Host) + " non è raggiungibile." : "Nessuna connessione a internet.", e);
                }
            }
        }

        /// <summary>
        /// Legge il contenuto. Il limite di tempo di HttpClient finisce con le intestazioni: un servizio che smettesse di mandare
        /// byte a metà risposta lascerebbe ad aspettare per sempre.
        /// </summary>
        /// <exception cref="OperationCanceledException">Annullato, o silenzio più lungo di <paramref name="patience"/>.</exception>
        internal static async Task<byte[]> ReadBody(HttpResponseMessage response, TimeSpan patience, CancellationToken cancel)
        {
            using var silence = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            silence.CancelAfter(patience);
            using var abort = silence.Token.Register(response.Dispose); // una lettura già cominciata si ferma solo così
            try
            {
                using var body = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                var bytes = new MemoryStream();
                var chunk = new byte[32 * 1024];
                int n;
                while ((n = await body.ReadAsync(chunk, 0, chunk.Length, silence.Token).ConfigureAwait(false)) > 0)
                {
                    bytes.Write(chunk, 0, n);
                    if (bytes.Length > MaxBytes) throw new OnlineException("La risposta è troppo grande.");
                    silence.CancelAfter(patience);
                }
                silence.Token.ThrowIfCancellationRequested();
                return bytes.ToArray();
            }
            catch (Exception e) when (silence.IsCancellationRequested && !(e is OperationCanceledException)) { throw new OperationCanceledException("La risposta si è interrotta.", e, cancel); }
        }

        private static string ServiceName(string host) =>
            host.EndsWith("deezer.com", StringComparison.Ordinal) ? "Deezer" : host.EndsWith("apple.com", StringComparison.Ordinal) ? "iTunes" : host.EndsWith("lrclib.net", StringComparison.Ordinal) ? "LRCLIB" : "Il servizio";
    }

    internal static class WebText
    {
        /// <summary>La risposta come JSON; mancante se l'indirizzo non esiste.</summary>
        public static async Task<Json> GetJson(this IWeb web, string url, CancellationToken cancel)
        {
            var bytes = await web.Get(url, cancel).ConfigureAwait(false);
            if (bytes == null) return Json.Parse("null");
            try { return Json.Parse(System.Text.Encoding.UTF8.GetString(bytes)); }
            catch (FormatException e) { throw new OnlineException("Il servizio ha risposto in modo inatteso.", e); }
        }

        public static string Escape(string text) => Uri.EscapeDataString(text);
    }
}
