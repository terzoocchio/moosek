using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Moosek
{
    /// <summary>Moosek è uno solo: chi arriva dopo gli passa i suoi file e si chiude.</summary>
    internal sealed class SingleInstance : IDisposable
    {
        /// <summary>Al posto dei file: chiede a Moosek di chiudersi.</summary>
        public const string Quit = "--chiudi";

        private readonly Mutex _mutex;
        private readonly string _name;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();

        private SingleInstance(Mutex mutex, string name)
        {
            _mutex = mutex;
            _name = name;
        }

        /// <summary>Il percorso delle impostazioni è diverso per ogni utente e per ogni profilo.</summary>
        private static string Name => "Moosek-" + StableHash.Of(AppPaths.Settings.ToUpperInvariant());

        /// <returns>Null se Moosek era già aperto: ha ricevuto i file, qui non resta niente da fare.</returns>
        public static SingleInstance? Claim(IReadOnlyList<string> files)
        {
            string name = Name;
            var mutex = new Mutex(false, @"Local\" + name);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (Take(mutex, TimeSpan.Zero)) return new SingleInstance(mutex, name);
                if (Send(name, files)) { mutex.Dispose(); return null; }
                if (Take(mutex, TimeSpan.FromSeconds(2))) return new SingleInstance(mutex, name); // si stava chiudendo
            }
            mutex.Dispose();
            return null;
        }

        /// <summary>Se Moosek è aperto lo chiude, come farebbe l'utente, e aspetta che abbia salvato. Serve per aggiornarlo o toglierlo.</summary>
        public static void CloseOther()
        {
            string name = Name;
            using var mutex = new Mutex(false, @"Local\" + name);
            if (Take(mutex, TimeSpan.Zero) || (Send(name, new[] { Quit }) && Take(mutex, TimeSpan.FromSeconds(10)))) mutex.ReleaseMutex();
        }

        private static bool Take(Mutex mutex, TimeSpan wait)
        {
            try { return mutex.WaitOne(wait); }
            catch (AbandonedMutexException) { return true; } // quello di prima è finito male, ma ora tocca a noi
        }

        private static bool Send(string name, IReadOnlyList<string> files)
        {
            try
            {
                AllowSetForegroundWindow(-1); // l'utente ha appena aperto questo processo: può cedere il primo piano all'altro
                using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out);
                pipe.Connect(1500);
                var message = Encoding.UTF8.GetBytes(string.Join("\n", files));
                pipe.Write(message, 0, message.Length);
                pipe.Flush();
                return true;
            }
            catch (Exception e) when (e is IOException || e is TimeoutException || e is UnauthorizedAccessException) { return false; }
        }

        /// <param name="arrived">Riceve i file aperti da fuori; elenco vuoto se si è solo riaperto Moosek. Fuori dal thread dell'interfaccia.</param>
        public void Listen(Action<IReadOnlyList<string>> arrived) => Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(_name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await pipe.WaitForConnectionAsync(_stop.Token);
                    using var reader = new StreamReader(pipe, Encoding.UTF8);
                    string message = await reader.ReadToEndAsync();
                    arrived(message.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList());
                }
                catch (OperationCanceledException) { return; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { await Task.Delay(500); }
            }
        });

        public void Dispose()
        {
            _stop.Cancel();
            _mutex.ReleaseMutex();
            _mutex.Dispose();
        }

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int process);
    }
}
