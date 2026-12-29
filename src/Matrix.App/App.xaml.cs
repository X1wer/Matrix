// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using Matrix.Sheets.UI;

namespace Matrix.App;

/// <summary>
/// Start-up. Command line: files to open; for tests <c>--data-dir &lt;folder&gt;</c> and, with it, <c>--ui-test</c> (the
/// program tries itself out in a real window, takes pictures, and ends with 0 when everything was right; never on the
/// screen of the user, see <see cref="TestDesktop"/>).
/// </summary>
public partial class App : Application
{
    private ShellHost? _host;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--ui-test") && !TestDesktop.IsAllowed)
        {
            TestDesktop.Refuse(e.Args);
            Shutdown(TestDesktop.Refused);
            return;
        }
        _host = new ShellHost(this, e.Args, [new SheetsModule()]);
        if (_host.Paths.IsTestMode && e.Args.Contains("--ui-test"))
        {
            _host.StartsAnew = false;
            _ = new UiTest(_host).StartAsync();
            return;
        }
        if (!_host.BecomeFirst())
        {
            Shutdown();
            return;
        }
        if (_host.GoesOn)
        {
            ShellHost.Watch(_host.GoOnAsync());
            return;
        }
        _host.OpenAll(_host.Arguments);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        base.OnExit(e);
    }
}
