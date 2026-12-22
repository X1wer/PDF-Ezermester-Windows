// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Windows;
using PdfEzermester.App.Localization;
using PdfEzermester.App.ViewModels;
using PdfEzermester.App.Views;
using PdfEzermester.Core.Platform;

namespace PdfEzermester.App;

/// <summary>
/// Start-up. Command line: files to open (from "Open with", or dragged onto the program), and <c>--data-dir &lt;folder&gt;</c>
/// for tests (everything stays in that folder; Windows is not changed). Only one window runs at a time: a second start
/// hands its files to the first one.
/// </summary>
public partial class App : Application
{
    private Mutex? _instance;
    private AppServices? _services;
    private MainViewModel? _main;
    private CancellationTokenSource? _pipeCts;
    private static AppPaths? _paths;
    private readonly List<string> _pending = [];
    private bool _pendingScheduled;

    private static string InstanceName(AppPaths paths)
    {
        var user = WindowsIdentity.GetCurrent().User?.Value ?? "user";
        // A test copy (--data-dir) runs beside the user's own copy without disturbing it.
        var tag = paths.IsTestMode ? "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(paths.DataDir.ToLowerInvariant())))[..12] : "";
        return "PdfEzermester-" + user + tag;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, ex) =>
        {
            ReportUnexpected(ex.Exception);
            ex.Handled = true;
        };
        var args = e.Args;
        string? dataDir = null;
        string? uiTest = null;
        var files = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--data-dir" && i + 1 < args.Length)
            {
                dataDir = args[++i];
            }
            else if (args[i] == "--ui-test" && i + 1 < args.Length)
            {
                uiTest = args[++i];
            }
            else if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                files.Add(FullPath(args[i]));
            }
        }
        _paths = AppPaths.Default(dataDir);

        _instance = new Mutex(true, InstanceName(_paths), out var first);
        if (!first)
        {
            SendToRunningInstance(_paths, files);
            Shutdown();
            return;
        }

        WorkDir.CleanUp(_paths.WorkRoot);
        _services = new AppServices(_paths);
        var settings = _services.Settings.Current;
        Loc.Instance.SetLanguage(settings.Language);
        Appearance.ApplyTheme(settings.Theme);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(() => Appearance.ApplyTheme(_services.Settings.Current.Theme));
        _services.Settings.Changed += (_, _) => Appearance.ApplyTheme(_services.Settings.Current.Theme);
        ApplyOpenWithMenu(_services);

        _main = new MainViewModel(_services);
        var window = new MainWindow(_main);
        MainWindow = window;
        // Automated UI tests start the window behind all others, so it neither takes the keyboard from the user nor
        // covers what they are working on.
        var background = Environment.GetEnvironmentVariable("PDFEZERMESTER_NO_ACTIVATE") == "1"
            || Environment.GetEnvironmentVariable("REPOSHELF_WINDOWS_NO_ACTIVATE") == "1";
        window.ShowActivated = !background;
        if (background)
        {
            window.SourceInitialized += (_, _) => Views.MainWindow.SendToBottom(window);
        }
        window.Show();
        if (uiTest is not null && _paths.IsTestMode)
        {
            // The window test (only in test mode, so it never touches the user's own data).
            var test = new UiTest(_main, window, Path.GetFullPath(uiTest));
            window.ContentRendered += async (_, _) => Shutdown(await test.RunAsync());
            return;
        }
        StartPipeServer(_paths);
        if (files.Count > 0)
        {
            Receive(files);
        }
    }

    private static string FullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path.Trim('"'));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _pipeCts?.Cancel();
        try
        {
            _instance?.ReleaseMutex();
        }
        catch (ApplicationException)
        {
        }
        base.OnExit(e);
    }

    /// <summary>
    /// Adds or removes the "Open with" entry as the setting says (never in test mode). The entry follows the program
    /// when it moves, so it is checked at every start.
    /// </summary>
    public static void ApplyOpenWithMenu(AppServices services)
    {
        if (services.Paths.IsTestMode)
        {
            return;
        }
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (services.Settings.Current.OpenWithMenu)
            {
                if (!OpenWithMenu.IsRegistered(exe))
                {
                    OpenWithMenu.Register(exe, "PDF Ezermester");
                }
            }
            else
            {
                OpenWithMenu.Unregister(Path.GetFileName(exe));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log(ex);
        }
    }

    /// <summary>
    /// Files from outside. Windows starts the program once for every file chosen with "Open with": they arrive one by
    /// one, so they are collected for a moment and handled together.
    /// </summary>
    private void Receive(IReadOnlyList<string> files)
    {
        if (_paths is { IsTestMode: true })
        {
            // Tests check that a second start handed its files over.
            try
            {
                Directory.CreateDirectory(_paths.LogsDir);
                File.AppendAllLines(Path.Combine(_paths.LogsDir, "incoming.log"), files);
            }
            catch (IOException)
            {
            }
        }
        _pending.AddRange(files);
        if (_pendingScheduled)
        {
            return;
        }
        _pendingScheduled = true;
        _ = Dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(700);
            _pendingScheduled = false;
            var batch = _pending.ToList();
            _pending.Clear();
            if (_main is not null && batch.Count > 0)
            {
                await _main.HandleIncomingAsync(batch);
            }
        });
    }

    private static void SendToRunningInstance(AppPaths paths, IReadOnlyList<string> files)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", InstanceName(paths), PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(3000);
            var bytes = Encoding.UTF8.GetBytes(string.Join('\n', files));
            client.Write(bytes, 0, Math.Min(bytes.Length, 64 * 1024));
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
        {
        }
    }

    private void StartPipeServer(AppPaths paths)
    {
        _pipeCts = new CancellationTokenSource();
        var ct = _pipeCts.Token;
        var name = InstanceName(paths);
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(ct);
                    using var ms = new MemoryStream();
                    var buffer = new byte[8192];
                    int read;
                    while ((read = await server.ReadAsync(buffer, ct)) > 0 && ms.Length < 64 * 1024)
                    {
                        ms.Write(buffer, 0, read);
                    }
                    var files = Encoding.UTF8.GetString(ms.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (MainWindow is { ShowActivated: true } w)
                        {
                            if (w.WindowState == WindowState.Minimized)
                            {
                                w.WindowState = WindowState.Normal;
                            }
                            w.Activate();
                        }
                        if (files.Length > 0)
                        {
                            Receive(files);
                        }
                    });
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (IOException)
                {
                    await Task.Delay(500, CancellationToken.None);
                }
            }
        }, ct);
    }

    /// <summary>Unexpected errors are written to the log and shown briefly; the app keeps running.</summary>
    public static void ReportUnexpected(Exception e)
    {
        Log(e);
        if (Current is App { _main: { } main })
        {
            main.ShowToast(Loc.Get("Error_Unexpected"));
        }
    }

    public static void Log(Exception e)
    {
        if (_paths is null)
        {
            return;
        }
        try
        {
            Directory.CreateDirectory(_paths.LogsDir);
            var log = Path.Combine(_paths.LogsDir, "errors.log");
            if (File.Exists(log) && new FileInfo(log).Length > 1_000_000)
            {
                File.Move(log, log + ".old", overwrite: true);
            }
            File.AppendAllText(log, $"{DateTimeOffset.Now:O} {e}\n\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
