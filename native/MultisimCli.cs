using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class MultisimCli
{
    private const int SW_RESTORE = 9;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int command);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref Point point);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extraInfo);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;

    private sealed class WindowInfo
    {
        public IntPtr Handle;
        public string Title;
        public string ClassName;
        public RECT Rect;
        public uint ProcessId;
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            SetProcessDPIAware();
            if (args.Length == 0)
                throw new ArgumentException("Expected a command.");

            Dictionary<string, List<string>> options = ParseOptions(args);
            string command = args[0].ToLowerInvariant();

            switch (command)
            {
                case "status":
                    return Status();
                case "launch":
                    return Launch(First(options, "file", null));
                case "new":
                    return NewDesign();
                case "place":
                    return Place(
                        Required(options, "component"),
                        IntValue(options, "x"),
                        IntValue(options, "y"),
                        IntValue(options, "rotation", 0));
                case "wire":
                    return Wire(options);
                case "route":
                    return Route(options);
                case "save":
                    return Save(First(options, "path", null));
                case "screenshot":
                    return Screenshot(Required(options, "out"));
                case "controls":
                    return Controls();
                case "windows":
                    return Windows();
                case "key":
                    return Key(Required(options, "keys"));
                case "click":
                    return ClickCommand(IntValue(options, "x"), IntValue(options, "y"));
                default:
                    throw new ArgumentException("Unknown command: " + command);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static int Status()
    {
        WindowInfo window = FindMainWindow();
        string executable = FindMultisimExecutable();
        bool installed = executable != null;
        if (window == null)
        {
            WriteJson("{\"ok\":true,\"installed\":" + Bool(installed) + ",\"running\":false,\"exe\":" + Json(executable) + "}");
            return 0;
        }
        WriteJson("{\"ok\":true,\"installed\":" + Bool(installed) + ",\"running\":true,\"pid\":" + window.ProcessId +
                  ",\"exe\":" + Json(executable) + ",\"title\":" + Json(window.Title) +
                  ",\"window\":{\"left\":" + window.Rect.Left +
                  ",\"top\":" + window.Rect.Top + ",\"width\":" + (window.Rect.Right - window.Rect.Left) +
                  ",\"height\":" + (window.Rect.Bottom - window.Rect.Top) + "}}");
        return 0;
    }

    private static int Launch(string file)
    {
        WindowInfo existing = FindMainWindow();
        if (existing != null)
        {
            Activate(existing.Handle);
            WriteJson("{\"ok\":true,\"launched\":false,\"title\":" + Json(existing.Title) + "}");
            return 0;
        }
        string executable = FindMultisimExecutable();
        if (executable == null)
            throw new FileNotFoundException(
                "Multisim executable was not found. Set the MULTISIM_EXE environment variable to its full path.");

        ProcessStartInfo start = new ProcessStartInfo();
        start.FileName = executable;
        start.UseShellExecute = true;
        if (!String.IsNullOrEmpty(file))
        {
            if (!File.Exists(file)) throw new FileNotFoundException("Design file was not found.", file);
            start.Arguments = "\"" + file + "\"";
        }
        Process.Start(start);
        WindowInfo window = WaitForMainWindow(30000);
        if (window == null) throw new InvalidOperationException("Multisim started but no main window appeared.");
        Activate(window.Handle);
        WriteJson("{\"ok\":true,\"launched\":true,\"title\":" + Json(window.Title) + "}");
        return 0;
    }

    private static int NewDesign()
    {
        WindowInfo window = RequireMainWindow();
        Activate(window.Handle);
        SendChord("^n");
        Thread.Sleep(800);
        WriteJson("{\"ok\":true,\"action\":\"new_design\"}");
        return 0;
    }

    private static int Place(string component, int x, int y, int rotation)
    {
        WindowInfo main = RequireMainWindow();
        Activate(main.Handle);
        WindowInfo dialog = FindDialog(main.ProcessId);
        if (dialog == null)
        {
            SendKeys.SendWait("{ESC}{ESC}");
            SendChord("^w");
            dialog = WaitForDialog(main.ProcessId, 8000);
        }
        if (dialog == null)
            throw new InvalidOperationException("The Select a Component dialog did not appear. Close any modal dialog and retry.");

        Activate(dialog.Handle);
        int dialogHeight = dialog.Rect.Bottom - dialog.Rect.Top;

        WindowInfo componentEdit = FindDialogChild(dialog, delegate(WindowInfo item)
        {
            return item.ClassName == "Edit" &&
                   item.Rect.Top < dialog.Rect.Top + dialogHeight / 4 &&
                   item.Rect.Right - item.Rect.Left > 80;
        });
        if (componentEdit == null)
            throw new InvalidOperationException("Could not locate the component name field.");

        ClickCenter(componentEdit);
        SendKeys.SendWait("^a");
        SendText(component);
        Thread.Sleep(700);

        WindowInfo stillOpen = FindDialog(main.ProcessId);
        if (stillOpen != null)
        {
            WindowInfo confirm = FindDialogChild(stillOpen, delegate(WindowInfo item)
            {
                string title = item.Title ?? "";
                return item.ClassName == "Button" &&
                       (title.IndexOf("确认", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        title.StartsWith("OK", StringComparison.OrdinalIgnoreCase));
            });
            if (confirm == null)
                confirm = FindDialogButtonByPosition(stillOpen, 0);
            if (confirm == null)
                throw new InvalidOperationException("Could not locate the component dialog confirmation button.");
            ClickCenter(confirm);
            Thread.Sleep(500);
        }

        Activate(main.Handle);
        int turns = ((rotation % 360) + 360) % 360 / 90;
        for (int i = 0; i < turns; i++)
            SendKeys.SendWait("^r");
        ClickWindow(main, x, y);
        Thread.Sleep(800);
        WindowInfo repeatedDialog = FindDialog(main.ProcessId);
        if (repeatedDialog != null)
        {
            WindowInfo close = FindDialogChild(repeatedDialog, delegate(WindowInfo item)
            {
                string title = item.Title ?? "";
                return item.ClassName == "Button" &&
                       (title.IndexOf("关闭", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        title.StartsWith("Cancel", StringComparison.OrdinalIgnoreCase) ||
                        title.StartsWith("Close", StringComparison.OrdinalIgnoreCase));
            });
            if (close == null)
                close = FindDialogButtonByPosition(repeatedDialog, 1);
            if (close != null)
                ClickCenter(close);
            else
            {
                Activate(repeatedDialog.Handle);
                SendKeys.SendWait("%{F4}");
            }
            Thread.Sleep(350);
        }
        Activate(main.Handle);
        SendKeys.SendWait("{ESC}");
        Thread.Sleep(250);
        WriteJson("{\"ok\":true,\"action\":\"place_component\",\"component\":" + Json(component) +
                  ",\"x\":" + x + ",\"y\":" + y + ",\"rotation\":" + rotation + "}");
        return 0;
    }

    private static int Wire(Dictionary<string, List<string>> options)
    {
        int fromX = IntValue(options, "from-x");
        int fromY = IntValue(options, "from-y");
        int toX = IntValue(options, "to-x");
        int toY = IntValue(options, "to-y");
        List<Point> points = new List<Point>();
        points.Add(new Point(fromX, fromY));
        List<string> vias;
        if (options.TryGetValue("via", out vias))
        {
            foreach (string via in vias)
            {
                string[] parts = via.Split(',');
                if (parts.Length != 2) throw new ArgumentException("Invalid --via value: " + via);
                points.Add(new Point(Int32.Parse(parts[0]), Int32.Parse(parts[1])));
            }
        }
        points.Add(new Point(toX, toY));
        DrawWire(points);
        WriteJson("{\"ok\":true,\"action\":\"wire\",\"points\":" + PointsJson(points) + "}");
        return 0;
    }

    private static int Route(Dictionary<string, List<string>> options)
    {
        int fromX = IntValue(options, "from-x");
        int fromY = IntValue(options, "from-y");
        int toX = IntValue(options, "to-x");
        int toY = IntValue(options, "to-y");
        string direction = First(options, "direction", "horizontal-first");
        List<Point> points = new List<Point>();
        points.Add(new Point(fromX, fromY));
        Point bend = direction == "vertical-first" ? new Point(fromX, toY) : new Point(toX, fromY);
        if (bend != points[0] && bend != new Point(toX, toY))
            points.Add(bend);
        points.Add(new Point(toX, toY));
        DrawWire(points);
        WriteJson("{\"ok\":true,\"action\":\"auto_route\",\"direction\":" + Json(direction) +
                  ",\"points\":" + PointsJson(points) + "}");
        return 0;
    }

    private static void DrawWire(List<Point> points)
    {
        WindowInfo main = RequireMainWindow();
        Activate(main.Handle);
        SendKeys.SendWait("{ESC}{ESC}");
        for (int i = 0; i < points.Count; i++)
        {
            ClickWindow(main, points[i].X, points[i].Y);
            Thread.Sleep(160);
        }
        SendKeys.SendWait("{ESC}");
        Thread.Sleep(250);
    }

    private static int Save(string path)
    {
        WindowInfo main = RequireMainWindow();
        Activate(main.Handle);
        if (String.IsNullOrEmpty(path))
        {
            SendChord("^s");
            Thread.Sleep(700);
            WriteJson("{\"ok\":true,\"action\":\"save\"}");
            return 0;
        }

        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
        SendChord("^+s");
        Thread.Sleep(900);
        SendKeys.SendWait("^a");
        SendText(fullPath);
        SendKeys.SendWait("{ENTER}");
        Thread.Sleep(1200);
        SendKeys.SendWait("{LEFT}{ENTER}");
        WriteJson("{\"ok\":true,\"action\":\"save_as\",\"path\":" + Json(fullPath) + "}");
        return 0;
    }

    private static int Screenshot(string output)
    {
        WindowInfo main = RequireMainWindow();
        Activate(main.Handle);
        main = RequireMainWindow();
        string fullPath = Path.GetFullPath(output);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
        int width = main.Rect.Right - main.Rect.Left;
        int height = main.Rect.Bottom - main.Rect.Top;
        using (Bitmap bitmap = new Bitmap(width, height))
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(main.Rect.Left, main.Rect.Top, 0, 0, new Size(width, height));
            bitmap.Save(fullPath, ImageFormat.Png);
        }
        WriteJson("{\"ok\":true,\"path\":" + Json(fullPath) + ",\"width\":" + width + ",\"height\":" + height + "}");
        return 0;
    }

    private static int Controls()
    {
        WindowInfo main = RequireMainWindow();
        List<WindowInfo> windows = EnumerateProcessWindows(main.ProcessId, true);
        StringBuilder json = new StringBuilder();
        json.Append("{\"ok\":true,\"controls\":[");
        for (int i = 0; i < windows.Count; i++)
        {
            if (i > 0) json.Append(",");
            WindowInfo item = windows[i];
            json.Append("{\"handle\":").Append(item.Handle.ToInt64())
                .Append(",\"title\":").Append(Json(item.Title))
                .Append(",\"class\":").Append(Json(item.ClassName))
                .Append(",\"visible\":").Append(Bool(IsWindowVisible(item.Handle)))
                .Append(",\"rect\":{\"left\":").Append(item.Rect.Left)
                .Append(",\"top\":").Append(item.Rect.Top)
                .Append(",\"right\":").Append(item.Rect.Right)
                .Append(",\"bottom\":").Append(item.Rect.Bottom).Append("}}");
        }
        json.Append("]}");
        WriteJson(json.ToString());
        return 0;
    }

    private static int Windows()
    {
        WindowInfo main = RequireMainWindow();
        List<WindowInfo> windows = EnumerateProcessWindows(main.ProcessId, false);
        StringBuilder json = new StringBuilder();
        json.Append("{\"ok\":true,\"windows\":[");
        for (int i = 0; i < windows.Count; i++)
        {
            if (i > 0) json.Append(",");
            WindowInfo item = windows[i];
            json.Append("{\"handle\":").Append(item.Handle.ToInt64())
                .Append(",\"title\":").Append(Json(item.Title))
                .Append(",\"class\":").Append(Json(item.ClassName)).Append("}");
        }
        json.Append("]}");
        WriteJson(json.ToString());
        return 0;
    }

    private static int Key(string keys)
    {
        WindowInfo main = RequireMainWindow();
        Activate(main.Handle);
        SendKeys.SendWait(keys);
        WriteJson("{\"ok\":true,\"action\":\"key\",\"keys\":" + Json(keys) + "}");
        return 0;
    }

    private static int ClickCommand(int x, int y)
    {
        WindowInfo main = RequireMainWindow();
        Activate(main.Handle);
        ClickWindow(main, x, y);
        WriteJson("{\"ok\":true,\"action\":\"click\",\"x\":" + x + ",\"y\":" + y + "}");
        return 0;
    }

    private static void Activate(IntPtr handle)
    {
        ShowWindow(handle, SW_RESTORE);
        SetForegroundWindow(handle);
        Thread.Sleep(250);
    }

    private static void SendChord(string keys)
    {
        SendKeys.SendWait(keys);
        Thread.Sleep(250);
    }

    private static void SendText(string text)
    {
        Clipboard.SetText(text);
        SendKeys.SendWait("^v");
        Thread.Sleep(200);
    }

    private static void ClickWindow(WindowInfo window, int x, int y)
    {
        ClickScreen(window.Rect.Left + x, window.Rect.Top + y);
    }

    private static void ClickScreen(int x, int y)
    {
        SetCursorPos(x, y);
        Thread.Sleep(80);
        mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
        Thread.Sleep(40);
        mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
    }

    private static void ClickCenter(WindowInfo item)
    {
        ClickScreen((item.Rect.Left + item.Rect.Right) / 2, (item.Rect.Top + item.Rect.Bottom) / 2);
    }

    private static WindowInfo RequireMainWindow()
    {
        WindowInfo window = FindMainWindow();
        if (window == null)
            throw new InvalidOperationException("Multisim is not running. Call multisim_launch first.");
        return window;
    }

    private static WindowInfo WaitForMainWindow(int timeoutMs)
    {
        Stopwatch timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < timeoutMs)
        {
            WindowInfo window = FindMainWindow();
            if (window != null) return window;
            Thread.Sleep(300);
        }
        return null;
    }

    private static WindowInfo WaitForDialog(uint processId, int timeoutMs)
    {
        Stopwatch timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < timeoutMs)
        {
            WindowInfo dialog = FindDialog(processId);
            if (dialog != null) return dialog;
            Thread.Sleep(150);
        }
        return null;
    }

    private static WindowInfo FindDialog(uint processId)
    {
        List<WindowInfo> all = EnumerateProcessWindows(processId, true);
        foreach (WindowInfo item in all)
        {
            string title = item.Title ?? "";
            string className = item.ClassName ?? "";
            if ((className == "#32770" || className.IndexOf("Dialog", StringComparison.OrdinalIgnoreCase) >= 0) &&
                (title.IndexOf("元器件", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 title.IndexOf("Component", StringComparison.OrdinalIgnoreCase) >= 0))
                return item;
        }
        foreach (WindowInfo item in all)
        {
            if (item.ClassName == "#32770" && IsWindowVisible(item.Handle) && LooksLikeComponentDialog(item))
                return item;
        }
        return null;
    }

    private static bool LooksLikeComponentDialog(WindowInfo dialog)
    {
        List<WindowInfo> children = GetDialogChildren(dialog);
        int edits = 0;
        int lists = 0;
        int buttons = 0;
        foreach (WindowInfo child in children)
        {
            if (!IsWindowVisible(child.Handle)) continue;
            if (child.ClassName == "Edit") edits++;
            if (child.ClassName == "SysListView32" || child.ClassName == "ListBox") lists++;
            if (child.ClassName == "Button") buttons++;
        }
        int width = dialog.Rect.Right - dialog.Rect.Left;
        int height = dialog.Rect.Bottom - dialog.Rect.Top;
        return width >= 400 && height >= 350 && edits >= 1 && lists >= 2 && buttons >= 2;
    }

    private static WindowInfo FindDialogButtonByPosition(WindowInfo dialog, int index)
    {
        List<WindowInfo> buttons = GetDialogChildren(dialog).FindAll(delegate(WindowInfo item)
        {
            int width = dialog.Rect.Right - dialog.Rect.Left;
            int height = dialog.Rect.Bottom - dialog.Rect.Top;
            return item.ClassName == "Button" && IsWindowVisible(item.Handle) &&
                   item.Rect.Left > dialog.Rect.Left + width * 65 / 100 &&
                   item.Rect.Top < dialog.Rect.Top + height * 35 / 100;
        });
        buttons.Sort(delegate(WindowInfo left, WindowInfo right)
        {
            return left.Rect.Top.CompareTo(right.Rect.Top);
        });
        return index >= 0 && index < buttons.Count ? buttons[index] : null;
    }

    private static WindowInfo FindDialogChild(WindowInfo dialog, Predicate<WindowInfo> match)
    {
        foreach (WindowInfo item in GetDialogChildren(dialog))
        {
            if (IsWindowVisible(item.Handle) && match(item))
                return item;
        }
        return null;
    }

    private static List<WindowInfo> GetDialogChildren(WindowInfo dialog)
    {
        List<WindowInfo> result = new List<WindowInfo>();
        EnumChildWindows(dialog.Handle, delegate(IntPtr handle, IntPtr unused)
        {
            uint pid;
            GetWindowThreadProcessId(handle, out pid);
            result.Add(Info(handle, pid));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    private static string FindMultisimExecutable()
    {
        string configured = Environment.GetEnvironmentVariable("MULTISIM_EXE");
        if (!String.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return Path.GetFullPath(configured);

        string fromRegistry = FindMultisimFromRegistry();
        if (fromRegistry != null) return fromRegistry;

        List<string> roots = new List<string>();
        AddExistingRoot(roots, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        AddExistingRoot(roots, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));

        List<string> candidates = new List<string>();
        foreach (string root in roots)
        {
            string nationalInstruments = Path.Combine(root, "National Instruments");
            if (!Directory.Exists(nationalInstruments)) continue;
            try
            {
                foreach (string suite in Directory.GetDirectories(nationalInstruments, "Circuit Design Suite *"))
                {
                    string executable = Path.Combine(suite, "multisim.exe");
                    if (File.Exists(executable)) candidates.Add(executable);
                }
            }
            catch
            {
                // Continue to other discovery methods when a directory is inaccessible.
            }
        }

        candidates.Sort(delegate(string left, string right)
        {
            return StringComparer.OrdinalIgnoreCase.Compare(right, left);
        });
        return candidates.Count > 0 ? Path.GetFullPath(candidates[0]) : null;
    }

    private static string FindMultisimFromRegistry()
    {
        string[] fileTypes =
        {
            "ms16file", "ms15file", "ms14file", "ms13file", "ms12file",
            "ms11file", "ms10file", "ms9file", "ms8file", "ms7file", "ewbfile"
        };
        foreach (string fileType in fileTypes)
        {
            try
            {
                using (RegistryKey key = Registry.ClassesRoot.OpenSubKey(fileType + @"\shell\Open\command"))
                {
                    string command = key == null ? null : key.GetValue(null) as string;
                    string executable = ExecutableFromCommand(command);
                    if (executable != null) return executable;
                }
            }
            catch
            {
                // Registry access differs between Multisim editions and Windows architectures.
            }
        }
        return null;
    }

    private static string ExecutableFromCommand(string command)
    {
        if (String.IsNullOrWhiteSpace(command)) return null;
        Match quoted = Regex.Match(command, "^\\s*\"([^\"]*multisim\\.exe)\"", RegexOptions.IgnoreCase);
        if (quoted.Success && File.Exists(quoted.Groups[1].Value))
            return Path.GetFullPath(quoted.Groups[1].Value);
        Match bare = Regex.Match(command, "^\\s*([^\\s]*multisim\\.exe)", RegexOptions.IgnoreCase);
        if (bare.Success && File.Exists(bare.Groups[1].Value))
            return Path.GetFullPath(bare.Groups[1].Value);
        return null;
    }

    private static void AddExistingRoot(List<string> roots, string root)
    {
        if (!String.IsNullOrWhiteSpace(root) && Directory.Exists(root) && !roots.Contains(root))
            roots.Add(root);
    }

    private static WindowInfo FindMainWindow()
    {
        WindowInfo result = null;
        EnumWindows(delegate(IntPtr handle, IntPtr unused)
        {
            uint pid;
            GetWindowThreadProcessId(handle, out pid);
            if (pid == 0 || !IsWindowVisible(handle)) return true;
            try
            {
                Process process = Process.GetProcessById((int)pid);
                if (!String.Equals(process.ProcessName, "multisim", StringComparison.OrdinalIgnoreCase)) return true;
                string title = WindowText(handle);
                string className = WindowClass(handle);
                if (!String.Equals(className, "Multisim14.0", StringComparison.OrdinalIgnoreCase) &&
                    title.IndexOf(" - Multisim", StringComparison.OrdinalIgnoreCase) < 0)
                    return true;
                result = Info(handle, pid);
                return false;
            }
            catch
            {
                return true;
            }
        }, IntPtr.Zero);
        return result;
    }

    private static List<WindowInfo> EnumerateProcessWindows(uint processId, bool includeChildren)
    {
        List<WindowInfo> result = new List<WindowInfo>();
        List<IntPtr> topLevel = new List<IntPtr>();
        EnumWindows(delegate(IntPtr handle, IntPtr unused)
        {
            uint pid;
            GetWindowThreadProcessId(handle, out pid);
            if (pid == processId)
            {
                topLevel.Add(handle);
                result.Add(Info(handle, pid));
            }
            return true;
        }, IntPtr.Zero);
        if (includeChildren)
        {
            foreach (IntPtr parent in topLevel)
            {
                EnumChildWindows(parent, delegate(IntPtr handle, IntPtr unused)
                {
                    uint pid;
                    GetWindowThreadProcessId(handle, out pid);
                    result.Add(Info(handle, pid));
                    return true;
                }, IntPtr.Zero);
            }
        }
        return result;
    }

    private static WindowInfo Info(IntPtr handle, uint pid)
    {
        RECT rect;
        GetWindowRect(handle, out rect);
        return new WindowInfo
        {
            Handle = handle,
            Title = WindowText(handle),
            ClassName = WindowClass(handle),
            Rect = rect,
            ProcessId = pid
        };
    }

    private static string WindowText(IntPtr handle)
    {
        StringBuilder text = new StringBuilder(1024);
        GetWindowText(handle, text, text.Capacity);
        return text.ToString();
    }

    private static string WindowClass(IntPtr handle)
    {
        StringBuilder text = new StringBuilder(256);
        GetClassName(handle, text, text.Capacity);
        return text.ToString();
    }

    private static Dictionary<string, List<string>> ParseOptions(string[] args)
    {
        Dictionary<string, List<string>> result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < args.Length; i++)
        {
            string item = args[i];
            if (!item.StartsWith("--")) continue;
            string key = item.Substring(2);
            string value = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "true";
            List<string> values;
            if (!result.TryGetValue(key, out values))
            {
                values = new List<string>();
                result[key] = values;
            }
            values.Add(value);
        }
        return result;
    }

    private static string Required(Dictionary<string, List<string>> options, string key)
    {
        string value = First(options, key, null);
        if (String.IsNullOrEmpty(value)) throw new ArgumentException("Missing --" + key);
        return value;
    }

    private static string First(Dictionary<string, List<string>> options, string key, string fallback)
    {
        List<string> values;
        return options.TryGetValue(key, out values) && values.Count > 0 ? values[0] : fallback;
    }

    private static int IntValue(Dictionary<string, List<string>> options, string key)
    {
        return Int32.Parse(Required(options, key));
    }

    private static int IntValue(Dictionary<string, List<string>> options, string key, int fallback)
    {
        string value = First(options, key, null);
        return value == null ? fallback : Int32.Parse(value);
    }

    private static string PointsJson(List<Point> points)
    {
        StringBuilder result = new StringBuilder("[");
        for (int i = 0; i < points.Count; i++)
        {
            if (i > 0) result.Append(",");
            result.Append("{\"x\":").Append(points[i].X).Append(",\"y\":").Append(points[i].Y).Append("}");
        }
        result.Append("]");
        return result.ToString();
    }

    private static string Json(string value)
    {
        if (value == null) return "null";
        return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"")
            .Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t") + "\"";
    }

    private static string Bool(bool value)
    {
        return value ? "true" : "false";
    }

    private static void WriteJson(string json)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine(json);
    }
}
