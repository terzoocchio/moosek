using System;
using System.Threading;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Moosek.UI
{
    /// <summary>
    /// WPF prepara molte cose una volta sola, la prima volta che servono: Direct3D, penna e tocco, caratteri, accessibilità.
    /// Insieme fanno quasi mezzo secondo di attesa prima di vedere qualcosa. Qui ci pensano altri due thread, mentre quello
    /// dell'interfaccia costruisce la finestra. Se restano indietro non cambia nulla: ognuno aspetta solo ciò che gli serve.
    /// </summary>
    internal static class HeadStart
    {
        private static Thread? _graphics;

        /// <summary>La grafica è la più lenta: parte per prima.</summary>
        public static void Graphics() => _graphics = Run("Moosek grafica", () =>
        {
            new ContainerVisual().Children.Add(new ContainerVisual()); // avvia Direct3D e lo aspetta
            _ = Tablet.TabletDevices.Count;
            Dispatcher.Run(); // se se ne andasse subito, Direct3D si spegnerebbe
        });

        public static void Writing() => Run("Moosek scrittura", () =>
        {
            _ = new TextBox();
            var family = new FontFamily("pack://application:,,,/Moosek;component/Assets/Fonts/#National Park, Segoe UI, Segoe UI Emoji"); // come in Styles.xaml
            new TextBlock { Text = "Moosek", FontFamily = family }.Measure(new Size(400, 100));
            UIElementAutomationPeer.CreatePeerForElement(new Button());
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        });

        /// <summary>La finestra vera ha preso il suo posto.</summary>
        public static void Done()
        {
            if (_graphics != null) Dispatcher.FromThread(_graphics)?.BeginInvokeShutdown(DispatcherPriority.Normal);
            _graphics = null;
        }

        private static Thread Run(string name, ThreadStart work)
        {
            var thread = new Thread(work) { IsBackground = true, Name = name };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return thread;
        }
    }
}
