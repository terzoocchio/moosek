using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using Xunit;

namespace Moosek.Tests
{
    /// <summary>Si installa in una cartella temporanea e in un angolo di registro tutto suo: mai tra i programmi veri.</summary>
    public sealed class InstallationTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "moosek-prove-" + Guid.NewGuid().ToString("N"));
        private readonly string _software = @"Software\Moosek-prova-" + Guid.NewGuid().ToString("N");
        private readonly Installation _installation;
        private readonly string _source;

        public InstallationTests()
        {
            Directory.CreateDirectory(_root);
            _source = Path.Combine(_root, "Moosek-Setup.exe");
            File.WriteAllBytes(_source, new byte[] { 77, 90, 1, 2, 3 });
            _installation = new Installation(Path.Combine(_root, "Programmi", "Moosek"), Path.Combine(_root, "Menu"), _software);
        }

        public void Dispose()
        {
            Registry.CurrentUser.DeleteSubKeyTree(_software, false);
            Directory.Delete(_root, true);
        }

        private string Shortcut => Path.Combine(_root, "Menu", "Moosek.lnk");
        private object? Value(string key, string name = "")
        {
            using var found = Registry.CurrentUser.OpenSubKey(_software + @"\" + key);
            return found?.GetValue(name);
        }

        [Fact]
        public void Installato_si_trova_nel_menu_Start_e_in_Apri_con()
        {
            Assert.Null(_installation.Version);
            _installation.Install(_source);

            string exe = Path.Combine(_root, "Programmi", "Moosek", "Moosek.exe");
            Assert.Equal(File.ReadAllBytes(_source), File.ReadAllBytes(exe));
            Assert.Equal(exe, Installation.Target(Shortcut), ignoreCase: true);
            Assert.Equal(typeof(Installation).Assembly.GetName().Version.ToString(3), _installation.Version!.ToString());

            Assert.Equal($"\"{exe}\" \"%1\"", Value(@"Classes\Moosek.Audio\shell\open\command"));
            Assert.Equal($"\"{exe}\" \"%1\"", Value(@"Classes\Applications\Moosek.exe\shell\open\command"));
            Assert.Equal("", Value(@"Classes\Applications\Moosek.exe\SupportedTypes", ".flac"));
            Assert.Null(Value(@"Classes\Applications\Moosek.exe\SupportedTypes", ".mp4")); // i filmati non sono affar suo
            Assert.Equal("Moosek.Audio", Value(@"Moosek\Capabilities\FileAssociations", ".mp3"));
            Assert.Equal(_software + @"\Moosek\Capabilities", Value("RegisteredApplications", "Moosek"));
            Assert.Equal($"\"{exe}\" --disinstalla", Value(@"Microsoft\Windows\CurrentVersion\Uninstall\Moosek", "UninstallString"));
        }

        [Fact]
        public void Disinstallato_non_lascia_niente_e_non_tocca_gli_altri()
        {
            using (var others = Registry.CurrentUser.CreateSubKey(_software + @"\RegisteredApplications")) others.SetValue("Altro", "x");
            string mine = Path.Combine(_root, "Programmi", "Moosek", "appunti.txt");
            _installation.Install(_source);
            File.WriteAllText(mine, "dell'utente");

            _installation.Uninstall();
            Assert.Null(_installation.Version);
            Assert.False(File.Exists(Shortcut));
            Assert.Equal(new[] { mine }, Directory.GetFiles(Path.GetDirectoryName(mine)!)); // il programma sì, i file di altri no
            using (var software = Registry.CurrentUser.OpenSubKey(_software)!)
            {
                Assert.Equal("x", Value("RegisteredApplications", "Altro"));
                Assert.Null(Value("RegisteredApplications", "Moosek"));
                Assert.Null(software.OpenSubKey("Moosek"));
                Assert.Null(software.OpenSubKey(@"Classes\Moosek.Audio"));
                Assert.Null(software.OpenSubKey(@"Classes\Applications\Moosek.exe"));
                Assert.Null(software.OpenSubKey(@"Microsoft\Windows\CurrentVersion\Uninstall\Moosek"));
            }

            File.Delete(mine);
            _installation.Install(_source);
            _installation.Uninstall();
            Assert.False(Directory.Exists(Path.GetDirectoryName(mine)));
            _installation.Uninstall(); // due volte non è un errore
        }

        [Fact]
        public void Un_aggiornamento_sostituisce_la_copia_o_la_lascia_com_era()
        {
            _installation.Install(_source);
            File.WriteAllBytes(_source, new byte[] { 77, 90, 9 });
            _installation.Install(_source);
            Assert.Equal(3, new FileInfo(_installation.Exe).Length);

            File.WriteAllBytes(_source, new byte[] { 77, 90, 8, 8 });
            using (File.Open(_installation.Exe, FileMode.Open, FileAccess.Read, FileShare.Read)) // come se fosse in esecuzione
                Assert.Throws<IOException>(() => _installation.Copy(_source, attempts: 2));
            Assert.Equal(new byte[] { 77, 90, 9 }, File.ReadAllBytes(_installation.Exe));
            Assert.Equal(new[] { _installation.Exe }, Directory.GetFiles(Path.GetDirectoryName(_installation.Exe)!)); // nessun avanzo
        }

        [Fact]
        public void Installare_dalla_copia_installata_non_la_rovina()
        {
            _installation.Install(_source);
            _installation.Install(_installation.Exe);
            Assert.Equal(File.ReadAllBytes(_source), File.ReadAllBytes(_installation.Exe));
        }
    }
}
