using System;
using System.IO;
using System.Runtime.InteropServices;

// Only Microsoft Pinyin, current user. Wubi and punctuation have other names.
internal sealed class ShortcutLock
{
    internal const string Path = @"Software\Microsoft\InputMethod\Settings\CHS";
    internal const string SwitchKey = "English Switch Key";
    internal const string Preference = "DisableModeShortcuts";
    internal const string Backup = "PinyinSwitchBackupV1";
    // In the Windows 11 Pinyin Keys page, bits 0-1 are:
    // 0 Shift, 1 Ctrl, 2 neither, 3 both. Bit 2 disables Ctrl+Space.
    internal const int Off = 2 | 4;
    private const int Missing = -1;
    private readonly UserSettings settings;

    internal ShortcutLock(UserSettings settings) { this.settings = settings; }
    internal bool Active { get; private set; }
    internal bool Pending { get; private set; }
    internal bool RefreshFailed { get; private set; }

    private int ReadCurrent()
    {
        object value = settings.Read(Path, SwitchKey);
        if (value == null) return Missing;
        if (!(value is int) || (int)value < 0 || (int)value > 7)
            throw new IOException("Unknown Microsoft Pinyin shortcut setting.");
        return (int)value;
    }

    private int? Saved()
    {
        object value = settings.Read(UserSettings.PrefKey, Backup);
        if (value == null) return null;
        if (!(value is int) || (int)value < Missing || (int)value > 7)
            throw new IOException("Invalid Pinyin shortcut backup.");
        return (int)value;
    }

    private void Store(string name, object value)
    {
        settings.Write(UserSettings.PrefKey, name, value);
        if (!object.Equals(settings.Read(UserSettings.PrefKey, name), value))
            throw new IOException("Could not verify the saved shortcut preference.");
    }

    private void Apply(int value)
    {
        settings.Write(Path, SwitchKey, value == Missing ? null : (object)value);
        if (ReadCurrent() != value) throw new IOException("Pinyin setting was not applied.");
        RefreshFailed = !settings.RefreshPinyin();
    }

    // An interrupted run may have left the Pinyin value at 6. Never take that
    // as the new original while the user's previous backup is still present.
    internal void Start()
    {
        bool wanted = object.Equals(settings.Read(UserSettings.PrefKey, Preference), 1);
        int? saved = Saved();
        if (saved.HasValue)
        {
            Pending = true;
            if (wanted && ReadCurrent() == Off)
            {
                Active = true;
                RefreshFailed = !settings.RefreshPinyin();
                return;
            }
            Restore();
        }
        if (wanted) Enable();
    }

    internal void Enable()
    {
        if (Active) return;
        if (Pending || Saved().HasValue) Restore();
        int original = ReadCurrent();
        // Verify the durable snapshot before editing a Windows setting. -1
        // records an absent value so restoring it reinstates Windows defaults.
        Store(Backup, original);
        Pending = true;
        try
        {
            if (ReadCurrent() != original) throw new IOException("Shortcut selection changed.");
            if (original != Off) Apply(Off);
            if (!object.Equals(settings.Read(UserSettings.PrefKey, Preference), 1))
                Store(Preference, 1);
            Active = true;
        }
        finally
        {
            if (!Active) Restore();
        }
    }

    private void Restore()
    {
        int? saved = Saved();
        if (!saved.HasValue)
        {
            if (Pending || Active) throw new IOException("Missing shortcut backup.");
            return;
        }
        Pending = true;
        // Preserve a newer explicit choice made in Windows while we were running.
        if (ReadCurrent() == Off && saved.Value != Off) Apply(saved.Value);
        Store(Backup, null);
        Active = false;
        Pending = false;
    }

    internal void Disable()
    {
        // Persist intent first. If the process ends mid-restore, Start retries.
        Store(Preference, 0);
        Restore();
    }

    internal void EndSession()
    {
        if (Active || Pending) Restore();
    }

    internal bool TakeRefreshWarning()
    {
        bool failed = RefreshFailed;
        RefreshFailed = false;
        return failed;
    }
}

internal static class PinyinNotification
{
    // Setting-change notification used by the local Windows 11 Microsoft
    // Pinyin settings page. No state payload, simulated keys or global hooks.
    private const ulong PinyinSettingsChanged = 0x0D83063EA3B84875UL;
    [DllImport("ntdll.dll", ExactSpelling = true)]
    private static extern int RtlPublishWnfStateData(ulong state, IntPtr type,
        IntPtr data, uint size, IntPtr scope);

    internal static bool Send()
    {
        try
        {
            return RtlPublishWnfStateData(PinyinSettingsChanged, IntPtr.Zero,
                IntPtr.Zero, 0, IntPtr.Zero) >= 0;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { return false; }
    }
}
