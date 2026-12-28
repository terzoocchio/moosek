using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Moosek.UI
{
    /// <summary>
    /// Sostituire le righe di un elenco distrugge i loro contenitori, e WPF sposta il fuoco della tastiera sull'elenco: chi
    /// stava scrivendo o scorrendo con le frecce perderebbe il segno. Qui il fuoco torna dov'era.
    /// </summary>
    internal static class FocusKeeper
    {
        public static void Hold(ListBox list, Action change)
        {
            var focused = list.IsKeyboardFocusWithin ? Keyboard.FocusedElement as UIElement : null;
            change();
            if (focused == null) return;
            list.UpdateLayout(); // i contenitori nuovi nascono adesso, non al prossimo disegno
            if (!(focused is ListBoxItem) && focused != list && list.IsAncestorOf(focused)) focused.Focus(); // un campo o un pulsante della testata
            else if (list.SelectedItem != null) (list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as UIElement)?.Focus();
        }
    }
}
