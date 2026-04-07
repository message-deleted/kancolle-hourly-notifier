using System.Runtime.InteropServices;

namespace KanColleHourlyNotifier;

static class Program
{
    private const string MutexName = "KanColleHourlyNotifier_SingleInstance";

    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);

        if (!createdNew)
        {
            // Another instance is already running — silently exit.
            return;
        }

        ApplicationConfiguration.Initialize();

        using var app = new TrayApp();
        Application.Run(app);
    }
}
