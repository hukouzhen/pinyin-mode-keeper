using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("微软拼音模式助手")]
[assembly: AssemblyDescription("仅在使用微软拼音时，自动保持选定的中英文输入模式")]
[assembly: AssemblyProduct("微软拼音模式助手")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

internal class UserSettings
{
    internal const string AppName = "微软拼音模式助手";
    internal const string PrefKey = @"Software\PinyinModeKeeper";
    internal const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal static string Command { get { return "\"" + Application.ExecutablePath + "\""; } }

    internal virtual object Read(string path, string name)
    {
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(path))
        {
            if (key == null) return null;
            object result = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (path == ShortcutLock.Path && result == null &&
                Array.Exists(key.GetValueNames(), n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Unsupported Pinyin shortcut value.");
            return result;
        }
    }

    internal virtual void Write(string path, string name, object value)
    {
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(path))
        {
            if (key == null) throw new IOException();
            if (value == null) key.DeleteValue(name, false);
            else key.SetValue(name, value, value is int ? RegistryValueKind.DWord : RegistryValueKind.String);
            if (path == PrefKey && name == ShortcutLock.Backup && value != null) key.Flush();
        }
    }

    internal virtual bool RefreshPinyin() { return PinyinNotification.Send(); }

    internal bool Chinese
    {
        get { return !object.Equals(Read(PrefKey, "English"), 1); }
        set { Write(PrefKey, "English", value ? 0 : 1); }
    }

    internal bool Startup
    {
        get
        {
            string v = Read(RunKey, AppName) as string;
            return string.Equals(Command, v, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            if (value && Command.Length > 260) throw new PathTooLongException();
            Write(RunKey, AppName, value ? Command : null);
        }
    }
}

internal sealed class Tray : ApplicationContext
{
    private readonly UserSettings settings;
    private readonly NotifyIcon icon = new NotifyIcon();
    private readonly ContextMenu menu = new ContextMenu();
    private readonly MenuItem cn = new MenuItem("中文模式") { RadioCheck = true };
    private readonly MenuItem en = new MenuItem("英语模式") { RadioCheck = true };
    private readonly MenuItem startup = new MenuItem("开机自启动");
    private readonly MenuItem block = new MenuItem("禁用模式切换");
    private readonly MenuItem quit = new MenuItem("退出");
    private readonly ShortcutLock shortcuts;
    private readonly ModeMonitor monitor;
    private readonly Icon cnImage = LoadIcon("Chinese.ico");
    private readonly Icon enImage = LoadIcon("English.ico");
    private bool disposed;

    private static Icon LoadIcon(string resource)
    {
        using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            return new Icon(stream, SystemInformation.SmallIconSize);
    }

    internal Tray(UserSettings preferences, ReadTarget source)
    {
        settings = preferences;
        shortcuts = new ShortcutLock(settings);
        bool chinese = true;
        bool readable = Access(delegate { chinese = settings.Chinese; });
        monitor = new ModeMonitor(chinese, source);

        cn.Click += delegate { Pick(true); };
        en.Click += delegate { Pick(false); };
        startup.Click += delegate { ToggleStartup(); };
        block.Click += delegate { ToggleShortcuts(); };
        quit.Click += delegate { Quit(); };
        menu.MenuItems.AddRange(new MenuItem[] {cn, en, new MenuItem("-"), startup, block, new MenuItem("-"), quit});
        menu.Popup += delegate { RefreshStartup(); };
        RefreshStartup();
        icon.ContextMenu = menu;
        Display(chinese);
        icon.Visible = true;
        if (!readable) Warn("无法读取上次的选择，本次默认使用中文模式。");
        if (!Access(shortcuts.Start)) Warn("无法核对微软拼音快捷键，请检查设置和账户权限。");
        SyncShortcuts();
        monitor.Start();
    }

    private static bool Access(Action action)
    {
        try { action(); return true; }
        catch (IOException) { return false; }
        catch (SecurityException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private void Warn(string message)
    {
        icon.ShowBalloonTip(3500, UserSettings.AppName, message, ToolTipIcon.Warning);
    }

    private void Display(bool chinese)
    {
        cn.Checked = chinese;
        en.Checked = !chinese;
        icon.Icon = chinese ? cnImage : enImage;
        icon.Text = "微软拼音 · 保持" + (chinese ? cn.Text : en.Text)
            + (block.Checked ? " · 切换快捷键已禁用" : "") + "（右键设置）";
    }

    private void Pick(bool chinese)
    {
        monitor.SetModePreference(chinese);
        Display(chinese);
        if (!Access(delegate { settings.Chinese = chinese; }))
            Warn("已切换模式。无法保存设置，本次退出后将恢复原来的选择。");
    }

    private void RefreshStartup()
    {
        startup.Enabled = Access(delegate { startup.Checked = settings.Startup; });
    }

    private void ToggleStartup()
    {
        bool desired = !startup.Checked;
        bool saved = Access(delegate { settings.Startup = desired; });
        RefreshStartup();
        if (!saved || !startup.Enabled || startup.Checked != desired)
            Warn("无法更改开机自启动设置，请检查账户权限和程序路径。");
    }

    private void SyncShortcuts()
    {
        block.Checked = shortcuts.Active || shortcuts.Pending;
        Display(cn.Checked);
        if (shortcuts.TakeRefreshWarning())
            Warn("快捷键设置已保存。若未立即生效，请切换到其他输入法后再切回微软拼音。");
    }

    private void ToggleShortcuts()
    {
        bool wasOn = block.Checked;
        bool ok = wasOn ? Access(shortcuts.Disable) : Access(shortcuts.Enable);
        SyncShortcuts();
        if (!ok)
            Warn(shortcuts.Pending ? "未能恢复快捷键，已保留原设置备份。请再次取消勾选重试。"
                                   : "无法保存或应用快捷键设置，请检查微软拼音设置和账户权限。");
    }

    private void Quit()
    {
        if (!Access(shortcuts.EndSession))
            Warn("未能恢复快捷键。原设置备份已保留，重新运行助手后可重试。");
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            Access(shortcuts.EndSession);
            icon.Visible = false;
            monitor.Dispose();
            icon.Dispose();
            menu.Dispose();
            cnImage.Dispose();
            enImage.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        bool first;
        using (var instance = new Mutex(false, @"Local\PinyinModeKeeper_7F5A7A97_BED4_461F_A565_B1EF95E13F41", out first))
        {
            if (!first) return;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var app = new Tray(new UserSettings(), InputTarget.Read))
                Application.Run(app);
        }
    }
}
