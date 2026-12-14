namespace NotifyWatch;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, @"Local\NotifyWatch_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show("NotifyWatch zaten çalışıyor. Simgesi sistem tepsisinde (saatin yanında).",
                "NotifyWatch", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayAppContext());
    }
}
