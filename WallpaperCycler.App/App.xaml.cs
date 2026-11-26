using System;
using System.Linq;
using System.Threading;
using Microsoft.UI.Xaml;

namespace WallpaperCycler.App;

public partial class App : Application
{
    private Mutex? instance;
    private MainWindow? window;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        instance = new Mutex(true, @"Local\WallpaperCyclerNG", out bool firstInstance);
        if (!firstInstance)
        {
            Exit();
            return;
        }
        window = new MainWindow(Environment.GetCommandLineArgs().Contains("--sign-in"));
        window.Start();
    }
}
