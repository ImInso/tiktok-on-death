using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

static class TikTokOnDeath
{
    const string Url = "https://www.tiktok.com";
    static readonly object Lock = new object();
    static string browser, folder;
    static IntPtr shown; // the window currently popped up over the game
    static bool open;

    static int Main(string[] args)
    {
        if (args.Contains("--test")) return Test();
        bool first;
        var single = new Mutex(true, "tiktok-on-death", out first);
        if (!first) { Console.WriteLine("Already running in another window."); Thread.Sleep(3000); return 1; }

        // 2 = the program Windows opens https links with
        var path = new StringBuilder(1024);
        int size = path.Capacity;
        AssocQueryString(0, 2, "https", "open", path, ref size);
        browser = path.ToString();
        if (!File.Exists(browser)) { Console.WriteLine("Could not find your default browser."); Console.ReadLine(); return 1; }
        string name = Path.GetFileNameWithoutExtension(browser);
        // Its own profile folder makes it a separate browser, so your normal tabs are never touched
        folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".tiktok-browser", name);
        Directory.CreateDirectory(folder);

        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        // The game uses a self-signed certificate, and it is the only thing this program connects to
        ServicePointManager.ServerCertificateValidationCallback = delegate { return true; };
        SetConsoleCtrlHandler(OnQuit, true);

        Console.Title = "TikTok on death";
        Console.WriteLine("Watching for deaths, TikTok will open in " + name + ". Close this window to stop.");
        bool wasDead = false;
        while (true)
        {
            bool? dead = IsDead(Fetch());
            lock (Lock)
            {
                if (dead == true) { if (!wasDead) PopUp(); else Show(); }
                if (dead == false && wasDead) Hide();
                if (dead != null) wasDead = dead.Value;
                // No data and no game window: the match is over
                if (dead == null && League() == IntPtr.Zero) { if (open) Quit(); wasDead = false; }
                // On every check, because the page can start new sounds at any time
                if (open) Mute(!wasDead);
            }
            Thread.Sleep(1000);
        }
    }

    // ---- League: Riot's official local API ----

    static string Fetch()
    {
        try
        {
            var request = (HttpWebRequest)WebRequest.Create("https://127.0.0.1:2999/liveclientdata/allgamedata");
            request.Proxy = null;
            request.Timeout = request.ReadWriteTimeout = 2000;
            using (var response = request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8)) return reader.ReadToEnd();
        }
        catch (WebException) { return null; }
        catch (IOException) { return null; }
    }

    // null = no game, still loading, or spectating
    static bool? IsDead(string json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            var game = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            var me = (string)((Dictionary<string, object>)game["activePlayer"])["riotId"];
            if (string.IsNullOrEmpty(me)) return null;
            foreach (Dictionary<string, object> player in (IEnumerable)game["allPlayers"])
                if ((string)player["riotId"] == me) return (bool)player["isDead"];
        }
        catch (KeyNotFoundException) { }
        catch (ArgumentException) { }
        catch (InvalidCastException) { }
        catch (InvalidOperationException) { }
        return null;
    }

    static IntPtr League() { return FindWindow(null, "League of Legends (TM) Client"); }

    // ---- The TikTok window ----

    static void PopUp()
    {
        shown = IntPtr.Zero;
        Show();
        if (shown != IntPtr.Zero) return; // still open from an earlier death
        string flags;
        // shortcut: anything but Firefox is assumed Chromium-based, add a branch if someone's browser isn't
        if (Path.GetFileNameWithoutExtension(browser).ToLower() == "firefox")
        {
            flags = "-no-remote -profile \"" + folder + "\" " + Url;
            // Skip the welcome and privacy pages of a new profile
            File.WriteAllLines(Path.Combine(folder, "user.js"), new[] {
                "user_pref(\"browser.aboutwelcome.enabled\", false);",
                "user_pref(\"datareporting.policy.dataSubmissionPolicyBypassNotification\", true);",
                "user_pref(\"browser.shell.checkDefaultBrowser\", false);",
                "user_pref(\"browser.sessionstore.resume_from_crash\", false);" });
        }
        else flags = "--user-data-dir=\"" + folder + "\" --no-first-run --no-default-browser-check --disable-background-mode --new-window " + Url;
        Process.Start(browser, flags);
        open = true;
        for (int i = 0; i < 50 && shown == IntPtr.Zero; i++) { Thread.Sleep(100); Show(); }
    }

    // Also called on every check while dead: a new Firefox profile restarts itself once with a new window
    static void Show()
    {
        var p = Browser();
        if (p == null || p.MainWindowHandle == shown) return;
        shown = p.MainWindowHandle;
        ShowWindow(shown, 3); // maximize
        // Always-on-top (-1), because Windows won't let a background program steal focus from a game
        SetWindowPos(shown, new IntPtr(-1), 0, 0, 0, 0, 0x43);
        SetForegroundWindow(shown);
    }

    static void Hide()
    {
        shown = IntPtr.Zero;
        var league = League();
        if (IsIconic(league)) ShowWindow(league, 9); // exclusive fullscreen minimizes itself
        var p = Browser();
        if (p == null) { SetForegroundWindow(league); return; }
        // Windows won't let a background program switch to the game directly. So put the game right behind
        // TikTok and have the browser minimize itself: Windows then activates the window underneath
        SetWindowPos(p.MainWindowHandle, new IntPtr(-2), 0, 0, 0, 0, 0x13); // no longer always-on-top
        SetWindowPos(league, p.MainWindowHandle, 0, 0, 0, 0, 0x13);
        PostMessage(p.MainWindowHandle, 0x112, new IntPtr(0xF020), IntPtr.Zero); // same as clicking its minimize button
    }
    static void Quit()
    {
        // Windows remembers mute per app, so never leave it on
        Mute(false);
        var p = Browser();
        if (p != null)
        {
            p.CloseMainWindow();
            try { if (!p.WaitForExit(3000)) p.Kill(); } catch (InvalidOperationException) { }
        }
        shown = IntPtr.Zero;
        open = false;
    }

    static readonly CtrlHandler OnQuit = delegate
    {
        lock (Lock) { if (open) Quit(); Environment.Exit(0); }
        return true;
    };

    // Looked up by folder, because some browsers hand over to a second process when they start
    static Process Browser()
    {
        foreach (var row in Query("Name='" + Path.GetFileName(browser).Replace("'", "\\'") + "'"))
        {
            if (!IsOurs(row)) continue;
            try
            {
                var p = Process.GetProcessById((int)(uint)row["ProcessId"]);
                if (p.MainWindowHandle != IntPtr.Zero) return p;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
        }
        return null;
    }

    static List<ManagementBaseObject> Query(string where)
    {
        using (var search = new ManagementObjectSearcher("SELECT ProcessId, ParentProcessId, CommandLine FROM Win32_Process WHERE " + where))
            return search.Get().Cast<ManagementBaseObject>().ToList();
    }

    static bool IsOurs(ManagementBaseObject row) { return ((string)row["CommandLine"] ?? "").Contains(folder); }

    // ---- Muting only our browser ----

    static readonly Dictionary<uint, bool> oursByPid = new Dictionary<uint, bool>();

    // Browsers play sound from a helper process, so the parent counts too
    static bool IsOurs(uint pid)
    {
        bool ours;
        if (oursByPid.TryGetValue(pid, out ours)) return ours;
        try { ours = Process.GetProcessById((int)pid).ProcessName.Equals(Path.GetFileNameWithoutExtension(browser), StringComparison.OrdinalIgnoreCase); }
        catch (ArgumentException) { return false; }
        if (ours)
        {
            var row = Query("ProcessId=" + pid).FirstOrDefault();
            ours = row != null && (IsOurs(row) || Query("ProcessId=" + row["ParentProcessId"]).Any(IsOurs));
        }
        return oursByPid[pid] = ours;
    }

    static void Mute(bool mute)
    {
        try
        {
            IMMDeviceCollection devices;
            ((IMMDeviceEnumerator)new MMDeviceEnumerator()).EnumAudioEndpoints(0, 1, out devices); // active speakers and headsets
            int deviceCount;
            devices.GetCount(out deviceCount);
            for (int d = 0; d < deviceCount; d++)
            {
                IMMDevice device; object manager; IAudioSessionEnumerator sessions; int count;
                devices.Item(d, out device);
                var id = typeof(IAudioSessionManager2).GUID;
                device.Activate(ref id, 23, IntPtr.Zero, out manager);
                ((IAudioSessionManager2)manager).GetSessionEnumerator(out sessions);
                sessions.GetCount(out count);
                for (int s = 0; s < count; s++)
                {
                    IAudioSessionControl2 session; uint pid;
                    sessions.GetSession(s, out session);
                    session.GetProcessId(out pid);
                    var none = Guid.Empty;
                    if (pid != 0 && IsOurs(pid)) ((ISimpleAudioVolume)session).SetMute(mute, ref none);
                }
            }
        }
        catch (COMException) { } // a device was unplugged mid-check, the next check catches up
    }

    // ---- Self-check: tiktok.exe --test ----

    static int Test()
    {
        const string sample = "{\"activePlayer\":{\"riotId\":\"Me#1\"},\"allPlayers\":[{\"riotId\":\"Foe#1\",\"isDead\":FOE},{\"riotId\":\"Me#1\",\"isDead\":ME}]}";
        bool ok = IsDead(sample.Replace("FOE", "false").Replace("ME", "true")) == true
            && IsDead(sample.Replace("FOE", "true").Replace("ME", "false")) == false
            && IsDead(null) == null
            && IsDead("not json") == null
            && IsDead("{\"errorCode\":\"RESOURCE_NOT_FOUND\"}") == null
            && IsDead("{\"activePlayer\":{\"error\":\"Spectator mode\"},\"allPlayers\":[]}") == null;
        Console.WriteLine(ok ? "All checks passed" : "CHECK FAILED");
        return ok ? 0 : 1;
    }

    // ---- Windows ----

    delegate bool CtrlHandler(int type);
    [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(CtrlHandler handler, bool add);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int AssocQueryString(int flags, int str, string assoc, string verb, StringBuilder result, ref int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);

    // Unused members only hold their place: COM calls these by position
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator { void EnumAudioEndpoints(int flow, int state, out IMMDeviceCollection devices); }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection { void GetCount(out int count); void Item(int index, out IMMDevice device); }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice { void Activate(ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result); }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2 { void Unused1(); void Unused2(); void GetSessionEnumerator(out IAudioSessionEnumerator sessions); }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator { void GetCount(out int count); void GetSession(int index, out IAudioSessionControl2 session); }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        void Unused1(); void Unused2(); void Unused3(); void Unused4(); void Unused5(); void Unused6(); void Unused7(); void Unused8(); void Unused9();
        void Unused10(); void Unused11(); void GetProcessId(out uint pid);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume { void Unused1(); void Unused2(); void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context); void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute); }
}
