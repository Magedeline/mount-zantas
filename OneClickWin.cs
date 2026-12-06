using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;

namespace MountZantas;

/// <summary>
/// Makes this app the handler for GameBanana's Celeste 1-Click links (<c>everest:</c>, normally Olympus's), in the
/// current user's registry only. Opt-in from Options; the handler that was there before is remembered in the config
/// and put back by <see cref="Restore"/>.
/// </summary>
static class OneClickRegistry {
    const string Key = @"Software\Classes\" + OneClick.Scheme;
    const string CommandKey = Key + @"\shell\open\command";

    static string Exe => Environment.ProcessPath ?? Application.ExecutablePath;
    static string OurCommand => $"\"{Exe}\" \"%1\"";

    /// <summary>The command Windows runs for everest: links now (per-user first, then machine-wide), or null.</summary>
    public static string CurrentCommand() =>
        Registry.CurrentUser.OpenSubKey(CommandKey)?.GetValue("") as string
        ?? Registry.LocalMachine.OpenSubKey(CommandKey)?.GetValue("") as string;

    public static bool IsOurs() =>
        CurrentCommand() is string c && c.Contains(Exe, StringComparison.OrdinalIgnoreCase);

    /// <summary>A short description of who handles 1-Click links now, for the Options page.</summary>
    public static string Describe() {
        var c = CurrentCommand();
        if (c == null) return "No app handles Celeste 1-Click links on this PC.";
        if (IsOurs()) return "This app handles Celeste 1-Click links.";
        if (c.Contains("Olympus", StringComparison.OrdinalIgnoreCase)) return "Olympus handles Celeste 1-Click links.";
        return "Another app handles Celeste 1-Click links: " + c;
    }

    public static void Register(Config cfg) {
        if (!IsOurs()) {
            // Remember the per-user command that was there ("" = none), unless we already saved one earlier.
            cfg.OneClickPrevious ??= Registry.CurrentUser.OpenSubKey(CommandKey)?.GetValue("") as string ?? "";
            cfg.Save();
        }
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        if (k.GetValue("") == null) k.SetValue("", "URL:Everest");
        k.SetValue("URL Protocol", "");
        using var cmd = Registry.CurrentUser.CreateSubKey(CommandKey);
        cmd.SetValue("", OurCommand);
    }

    /// <summary>Gives the links back to whatever handled them before (usually Olympus).</summary>
    public static void Restore(Config cfg) {
        var prev = cfg.OneClickPrevious;
        if (IsOurs()) {
            if (!string.IsNullOrEmpty(prev)) {
                using var cmd = Registry.CurrentUser.CreateSubKey(CommandKey);
                cmd.SetValue("", prev);
            } else {
                // Nothing per-user was there before: remove our key (a machine-wide Olympus handler, if any, takes over again).
                Registry.CurrentUser.DeleteSubKeyTree(Key, false);
            }
        }
        cfg.OneClickPrevious = null;
        cfg.Save();
    }
}

/// <summary>The small window a 1-Click link opens: installs the linked GameBanana file into the selected Celeste install.</summary>
class OneClickForm : Form {
    readonly LogBox log = new() { Dock = DockStyle.Fill, Height = 200 };
    readonly Button close;

    public OneClickForm(OneClickLink link) {
        var cfg = Config.Load();
        Text = "1-Click install - " + Brand.Name;
        Icon = Brand.AppIcon();
        Width = 620;
        Height = 360;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Brand.Bg;
        ForeColor = Brand.Text;
        Font = Ui.F();
        Padding = new Padding(12);
        var head = Ui.Lbl("Installing from GameBanana", 14, true);
        head.Dock = DockStyle.Top;
        var target = Ui.Lbl("Into: " + (cfg.Current != null ? cfg.Current.Name + "  (" + cfg.Current.Path + ")" : "no Celeste install selected"), 9.5f, false, Brand.Dim);
        target.Dock = DockStyle.Top;
        target.Padding = new Padding(0, 4, 0, 8);
        close = Ui.Btn("Close", Close, 120, 34);
        close.Dock = DockStyle.Bottom;
        close.Enabled = false;
        Controls.Add(log);
        Controls.Add(close);
        Controls.Add(target);
        Controls.Add(head);

        Shown += async (_, _) => {
            try {
                await OneClick.Install(link, cfg.Current, cfg, log.Log, log.Prog,
                    path => FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin));
                head.Text = "Installed";
            } catch (Exception ex) {
                head.Text = "Not installed";
                log.Log("ERROR: " + ex.Message);
            }
            close.Enabled = true;
        };
    }

    /// <summary>Handles a 1-Click link passed on the command line; true when <paramref name="args"/> held one.</summary>
    public static bool TryRun(string[] args) {
        var arg = args.FirstOrDefault(a => a.StartsWith(OneClick.Scheme + ":", StringComparison.OrdinalIgnoreCase));
        if (arg == null) return false;
        var link = OneClick.Parse(arg);
        if (link == null) {
            MessageBox.Show("This 1-Click link isn't a GameBanana mod file link, so it can't be installed:\r\n\r\n" + arg, Brand.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return true;
        }
        Application.Run(new OneClickForm(link));
        return true;
    }
}
