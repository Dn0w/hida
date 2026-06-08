using BtKma.Windows.Tray;

namespace BtKma.Windows;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        // Install the WinForms synchronization context up front so TrayApplication can capture
        // it in its constructor (Application.Run would otherwise install it only afterwards).
        // Application.Run keeps this same context and pumps the message loop that services it.
        if (SynchronizationContext.Current is not WindowsFormsSynchronizationContext)
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        using var context = new TrayApplication();
        Application.Run(context);
    }
}
