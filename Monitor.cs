using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal sealed class PinyinProfiles : IDisposable
{
    private Tsf.ILanguageBar bar;

    internal static bool IsPinyin(Tsf.Profile p)
    {
        return p.type == 1 && p.language == 0x0804 && p.category == Tsf.Keyboard &&
               p.clsid == Tsf.Pinyin && p.profile == Tsf.PinyinProfile;
    }

    // Only query the language bar for the specific thread with keyboard focus.
    // GetActiveProfile on our own thread can disagree with a per-app layout.
    internal bool Matches(uint tid, IntPtr layout)
    {
        if (tid == 0 || (layout.ToInt64() & 0xffff) != 0x0804) return false;
        Tsf.IProfiles profiles = null;
        try
        {
            if (bar == null)
                bar = (Tsf.ILanguageBar)Activator.CreateInstance(Type.GetTypeFromCLSID(Tsf.Bar, true));
            uint actual;
            if (bar.GetInputProcessorProfiles(tid, out profiles, out actual) == 0 && profiles != null)
            {
                if (actual != tid) return false;
                Guid category = Tsf.Keyboard;
                Tsf.Profile active;
                Tsf.IProfileManager manager = profiles as Tsf.IProfileManager;
                if (manager != null && manager.GetActiveProfile(ref category, out active) == 0)
                    return IsPinyin(active);
                Guid service = Tsf.Pinyin, id;
                ushort lang;
                int hr = profiles.GetActiveLanguageProfile(ref service, out lang, out id);
                if (hr >= 0) return hr == 0 && lang == 0x0804 && id == Tsf.PinyinProfile;
            }
        }
        catch (COMException) { Dispose(); }
        catch (InvalidCastException) { Dispose(); }
        finally { if (profiles != null) Marshal.ReleaseComObject(profiles); }

        // If TSF cannot supply a thread profile, require the standard zh-CN
        // layout AND a single enabled zh-CN keyboard service, Microsoft Pinyin.
        return layout.ToInt64() == 0x08040804 && OnlyPinyinEnabled();
    }

    internal static bool OnlyPinyinEnabled()
    {
        Tsf.IProfileManager mgr = null;
        Tsf.IProfileEnum items = null;
        try
        {
            mgr = (Tsf.IProfileManager)Activator.CreateInstance(Type.GetTypeFromCLSID(Tsf.Profiles, true));
            if (mgr.EnumProfiles(0x0804, out items) != 0 || items == null) return false;
            bool found = false;
            for (;;)
            {
                Tsf.Profile p;
                uint count;
                int hr = items.Next(1, out p, out count);
                if (hr == 1) return found && count == 0;
                if (hr != 0 || count != 1) return false;
                if ((p.flags & 2) == 0 || (p.type != 2 && p.category != Tsf.Keyboard)) continue;
                if (!IsPinyin(p)) return false;
                found = true;
            }
        }
        finally
        {
            if (items != null) Marshal.ReleaseComObject(items);
            if (mgr != null) Marshal.ReleaseComObject(mgr);
        }
    }

    public void Dispose()
    {
        if (bar != null) Marshal.ReleaseComObject(bar);
        bar = null;
    }
}

internal struct InputTarget
{
    [StructLayout(LayoutKind.Sequential)]
    private struct GuiInfo
    {
        public int size, flags;
        public IntPtr active, focus, capture, menuOwner, moveSize, caret;
        public int x1,y1,x2,y2;
    }

    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
    [DllImport("imm32.dll")] private static extern IntPtr ImmGetDefaultIMEWnd(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RealGetWindowClass(IntPtr window, StringBuilder name, uint capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint msg, IntPtr cmd,
        IntPtr data, uint flags, uint timeout, out IntPtr result);

    internal IntPtr Active, Focus, Layout, Ime;
    internal uint ThreadId;

    internal static bool Read(out InputTarget target)
    {
        target = new InputTarget();
        GuiInfo info = new GuiInfo();
        info.size = Marshal.SizeOf(typeof(GuiInfo));
        // Ignore transient states, menus, window drags and the tray menu itself.
        if (!GetGUIThreadInfo(0, ref info) || (info.flags & 0x1e) != 0 ||
            info.active == IntPtr.Zero || info.focus == IntPtr.Zero ||
            info.active != GetForegroundWindow()) return false;
        uint pid;
        uint thread = GetWindowThreadProcessId(info.focus, out pid);
        if (thread == 0 || pid == GetCurrentProcessId()) return false;
        IntPtr layout = GetKeyboardLayout(thread);
        if ((layout.ToInt64() & 0xffff) != 0x0804) return false;
        IntPtr ime = ImmGetDefaultIMEWnd(info.focus);
        if (ime == IntPtr.Zero || GetWindowThreadProcessId(ime, out pid) != thread) return false;
        target.Active = info.active;
        target.Focus = info.focus;
        target.Ime = ime;
        target.ThreadId = thread;
        target.Layout = layout;
        return true;
    }

    internal bool SameAs(InputTarget other)
    {
        return ThreadId == other.ThreadId && Focus == other.Focus && Ime == other.Ime &&
            Layout == other.Layout && Active == other.Active;
    }

    internal bool IsPassword()
    {
        // ES_PASSWORD applies to edit controls only.
        if ((GetWindowLong(Focus, -16) & 0x20) == 0) return false;
        var buffer = new StringBuilder(128);
        if (RealGetWindowClass(Focus, buffer, (uint)buffer.Capacity) == 0) return true;
        string name = buffer.ToString();
        return name.Equals("Edit", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase) ||
               name.IndexOf(".EDIT.", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // A legitimate English result is zero. Distinguish that from a timed-out,
    // destroyed or higher-integrity target. No simulated keystrokes.
    internal bool Control(int command, int value, out int result)
    {
        IntPtr raw;
        const uint WM_IME_CONTROL = 0x0283, BLOCK_ABORTIFHUNG_ERRORONEXIT = 0x23;
        bool sent = SendMessageTimeout(Ime, WM_IME_CONTROL, new IntPtr(command),
            new IntPtr(value), BLOCK_ABORTIFHUNG_ERRORONEXIT, 45, out raw) != IntPtr.Zero;
        result = unchecked((int)raw.ToInt64());
        return sent;
    }
}

internal delegate bool ReadTarget(out InputTarget target);
internal sealed class ModeMonitor : IDisposable
{
    private const int GetMode = 1, SetMode = 2, GetOpen = 5;
    private const int Native = 0x01, Symbol = 0x400, NoConversion = 0x100;
    private readonly ReadTarget read;
    private readonly AutoResetEvent wake = new AutoResetEvent(false);
    private readonly Thread worker;
    private volatile bool chinese;
    private volatile bool stopping;

    internal ModeMonitor(bool initial, ReadTarget source)
    {
        chinese = initial;
        read = source;
        worker = new Thread(Loop) { IsBackground = true, Name = "Microsoft Pinyin" };
        worker.SetApartmentState(ApartmentState.STA);
    }

    internal void Start() { worker.Start(); }
    internal void SetModePreference(bool value) { chinese = value; wake.Set(); }

    internal static bool NeedsChange(bool wantChinese, int mode)
    {
        return (mode & ~0xfff) == 0 && (mode & NoConversion) == 0 &&
               ((mode & Native) != 0) != wantChinese;
    }

    internal static int DesiredMode(bool wantChinese, int mode)
    {
        // Use Pinyin's normal Chinese/English punctuation when changing language.
        // Leave the full-width and other unrelated flags intact.
        return wantChinese ? mode | (Native | Symbol) : mode & ~(Native | Symbol);
    }

    private void Loop()
    {
        using (var profiles = new PinyinProfiles())
        {
            InputTarget last = new InputTarget();
            int retries = 0;
            bool lastChoice = chinese;
            while (!stopping)
            {
                int delay = 120;
                try
                {
                    bool choice = chinese;
                    InputTarget t;
                    int mode;
                    if (!read(out t))
                    {
                        delay = 200;
                        retries = 0;
                    }
                    else if (!t.Control(GetMode, 0, out mode))
                    {
                        delay = 550;
                    }
                    else if (!NeedsChange(choice, mode))
                    {
                        retries = 0;
                    }
                    else
                    {
                        if (!last.SameAs(t) || lastChoice != choice) retries = 0;
                        last = t;
                        lastChoice = choice;
                        if (!TryCorrect(profiles, t, choice)) delay = 450;
                        else if (++retries > 3) delay = 1000;
                    }
                }
                catch (COMException) { delay = 700; }
                catch (InvalidCastException) { delay = 700; }
                catch (UnauthorizedAccessException) { delay = 700; }
                if (stopping) break;
                if (wake.WaitOne(delay)) retries = 0;
            }
        }
    }

    private bool TryCorrect(PinyinProfiles profiles, InputTarget t, bool choice)
    {
        int open, mode, result;
        if (t.IsPassword() || !t.Control(GetOpen, 0, out open) || open != 1) return false;
        if (!profiles.Matches(t.ThreadId, t.Layout)) return false;
        InputTarget current;
        if (!t.Control(GetMode, 0, out mode) || !NeedsChange(choice, mode) ||
            !t.Control(GetOpen, 0, out open) || open != 1 ||
            !read(out current) || !current.SameAs(t) || stopping || chinese != choice) return false;
        return t.Control(SetMode, DesiredMode(choice, mode), out result) && result == 0;
    }

    public void Dispose()
    {
        stopping = true;
        wake.Set();
        if (!worker.IsAlive || worker.Join(250)) wake.Dispose();
    }
}
