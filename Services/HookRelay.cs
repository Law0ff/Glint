using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TopDock.Interop;

namespace TopDock.Services;

/// <summary>
/// Claude Code hook'u olarak çalışan hafif mod: <c>TopDock.exe --hook claude</c>.
/// Arayüz açmaz; stdin'deki olay JSON'unu ve hook'u çalıştıran terminal penceresini "gelen kutusu" klasörüne
/// yazıp hemen çıkar. Çalışan TopDock klasörü izler ve bildirimi gösterir.
/// </summary>
public static class HookRelay
{
    public static string InboxFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TopDock", "inbox");

    public static int Run(string[] args)
    {
        try
        {
            string input = ReadStandardInput(TimeSpan.FromSeconds(3));
            JsonNode? payload = null;
            try { payload = string.IsNullOrWhiteSpace(input) ? null : JsonNode.Parse(input); }
            catch { /* bozuk girdi: yine de olay olarak ilet */ }

            var envelope = new JsonObject
            {
                ["source"] = args.Length > 1 ? args[1] : "claude",
                ["payload"] = payload,
                ["hostWindow"] = FindHostWindow().ToInt64(),
            };

            Directory.CreateDirectory(InboxFolder);
            string name = $"{DateTime.UtcNow.Ticks}-{Environment.ProcessId}";
            string temp = Path.Combine(InboxFolder, name + ".tmp");
            File.WriteAllText(temp, envelope.ToJsonString(), Encoding.UTF8);
            File.Move(temp, Path.Combine(InboxFolder, name + ".json")); // yarım dosya okunmasın diye adını sonra ver
        }
        catch
        {
            // Hook asla Claude Code'u rahatsız etmemeli; sessizce çık.
        }
        return 0;
    }

    static string ReadStandardInput(TimeSpan timeout)
    {
        try
        {
            var stdin = Console.OpenStandardInput();
            var reader = new StreamReader(stdin, Encoding.UTF8);
            var task = Task.Run(reader.ReadToEnd);
            return task.Wait(timeout) ? task.Result : "";
        }
        catch
        {
            return "";
        }
    }

    /// <summary>Süreç ağacında yukarı çıkıp ana penceresi olan ilk atayı bulur (Windows Terminal, VS Code vb.).</summary>
    static IntPtr FindHostWindow()
    {
        var parents = ParentMap();
        int pid = Environment.ProcessId;
        for (int depth = 0; depth < 12 && parents.TryGetValue(pid, out int parent) && parent > 0; depth++)
        {
            pid = parent;
            try
            {
                using var process = Process.GetProcessById(pid);
                if (process.MainWindowHandle != IntPtr.Zero) return process.MainWindowHandle;
            }
            catch
            {
                // süreç kapanmış olabilir; bir üste devam
            }
        }
        return IntPtr.Zero;
    }

    static Dictionary<int, int> ParentMap()
    {
        var map = new Dictionary<int, int>();
        IntPtr snapshot = Native.CreateToolhelp32Snapshot(Native.TH32CS_SNAPPROCESS, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) return map;
        try
        {
            var entry = new Native.PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<Native.PROCESSENTRY32W>() };
            if (Native.Process32FirstW(snapshot, ref entry))
            {
                do { map[(int)entry.th32ProcessID] = (int)entry.th32ParentProcessID; }
                while (Native.Process32NextW(snapshot, ref entry));
            }
        }
        finally
        {
            Native.CloseHandle(snapshot);
        }
        return map;
    }
}
