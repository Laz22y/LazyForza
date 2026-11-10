using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using OpenCvSharp;

namespace LazyForza.MapCapture;

// Desktop capture and ordinary keyboard/mouse input only. No game-memory or process hooks.
public interface IGameDesktop : IDisposable
{
    void Check(CancellationToken token);
    (int Width, int Height) Size();
    Mat Capture(CancellationToken token);
    Task ParkCursorAsync(CancellationToken token);
    void MoveCursor(int x, int y, CancellationToken token);
    Task HoldAsync(string key, int milliseconds, CancellationToken token);
    Task ZoomAsync(int steps, CancellationToken token);
    Task ClickAsync(int x, int y, CancellationToken token);
    Task DelayAsync(int milliseconds, CancellationToken token);
}

public sealed class NativeGame : IGameDesktop
{
    internal sealed record WindowCandidate(nint Handle, bool Visible, nint Owner, string ClassName, int Width, int Height);
    private readonly nint window;
    private readonly HashSet<ushort> held = [];
    public NativeGame()
    {
        var found = new List<WindowCandidate>();
        if (!EnumWindows((handle, _) =>
        {
            if (!IsWindowVisible(handle)) return true;
            GetWindowThreadProcessId(handle, out var id);
            try
            {
                using var process = Process.GetProcessById((int)id);
                if (!process.ProcessName.Equals("forzahorizon6", StringComparison.OrdinalIgnoreCase)) return true;
                var className = new StringBuilder(256);
                if (GetClassName(handle, className, className.Capacity) == 0 || !GetClientRect(handle, out var rect)) return true;
                found.Add(new(handle, true, GetWindow(handle, 4), className.ToString(), rect.Right - rect.Left, rect.Bottom - rect.Top));
            }
            catch (ArgumentException) { }
            return true;
        }, 0)) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法读取游戏窗口列表。");
        window = SelectWindow(found);
    }

    internal static nint SelectWindow(IEnumerable<WindowCandidate> windows)
    {
        var candidates = windows.Where(w => w.Handle != 0 && w.Visible && w.Owner == 0 && w.Width > 0 && w.Height > 0 &&
            !w.ClassName.Equals("ForzaFullscreenShadeWindow", StringComparison.OrdinalIgnoreCase)).ToArray();
        return candidates.Length switch
        {
            0 => throw new InvalidOperationException("未找到 Forza Horizon 6 游戏主窗口，请确认游戏已打开。"),
            1 => candidates[0].Handle,
            _ => throw new InvalidOperationException("检测到多个 Forza Horizon 6 游戏窗口，请只保留一个游戏窗口。")
        };
    }

    public void Activate()
    {
        if (!SetForegroundWindow(window) && GetForegroundWindow() != window)
            throw new CaptureStoppedException("请将游戏切到前台后重试。");
    }

    public void Check(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if ((GetAsyncKeyState(0x77) & 0x8000) != 0) throw new CaptureStoppedException("已按 F8 停止。");
        if (!IsWindow(window) || GetForegroundWindow() != window || IsIconic(window))
            throw new CaptureStoppedException("游戏离开前台，采集已停止。");
    }
    public static bool StopRequested => (GetAsyncKeyState(0x77) & 0x8000) != 0;

    internal (int X, int Y, double Scale) NoticeCoordinates()
    {
        var origin = new NativePoint();
        if (!ClientToScreen(window, ref origin)) throw new Win32Exception();
        return (origin.X, origin.Y, GetDpiForWindow(window) / 96d);
    }

    public (int Width, int Height) Size()
    {
        if (!GetClientRect(window, out var rect)) throw new Win32Exception();
        return (rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    public Mat Capture(CancellationToken token)
    {
        Check(token);
        var (width, height) = Size();
        if (width < 1280 || height < 720 || width > 16384 || height > 16384) throw new InvalidDataException("游戏窗口尺寸不适合采集。");
        var origin = new NativePoint();
        if (!ClientToScreen(window, ref origin)) throw new Win32Exception();
        var desktop = GetDC(0); var memory = CreateCompatibleDC(desktop);
        nint bitmap = 0, old = 0;
        try
        {
            var info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            bitmap = CreateDIBSection(desktop, ref info, 0, out var pixels, 0, 0);
            if (bitmap == 0 || pixels == 0 || memory == 0) throw new Win32Exception();
            old = SelectObject(memory, bitmap);
            if (!BitBlt(memory, 0, 0, width, height, desktop, origin.X, origin.Y, 0x00CC0020 | 0x40000000)) throw new Win32Exception();
            var image = new Mat(height, width, MatType.CV_8UC4);
            unsafe
            {
                Buffer.MemoryCopy((void*)pixels, (void*)image.Data, width * (long)height * 4, width * (long)height * 4);
                var data = (byte*)image.Data;
                for (var i = 3L; i < width * (long)height * 4; i += 4) data[i] = 255;
            }
            try { Check(token); } catch { image.Dispose(); throw; }
            return image;
        }
        finally
        {
            if (old != 0) SelectObject(memory, old);
            if (bitmap != 0) DeleteObject(bitmap);
            if (memory != 0) DeleteDC(memory);
            if (desktop != 0) ReleaseDC(0, desktop);
        }
    }

    public async Task ParkCursorAsync(CancellationToken token)
    {
        var size = Size();
        // The bottom command bar does not update the map's hover selection. Stay in
        // the map, inside the excluded right-hand band, and cross a rendered frame.
        var x = size.Width - size.Width / 40;
        MoveCursor(x, size.Height / 2 - size.Height / 32, token);
        await DelayAsync(120, token);
        MoveCursor(x, size.Height / 2, token);
        await DelayAsync(120, token);
    }

    public void MoveCursor(int x, int y, CancellationToken token)
    {
        Check(token); var size = Size();
        if (x < 0 || y < 0 || x >= size.Width || y >= size.Height) throw new ArgumentOutOfRangeException(nameof(x));
        var point = new NativePoint { X = x, Y = y };
        if (!ClientToScreen(window, ref point)) throw new Win32Exception();
        var left = GetSystemMetrics(76); var top = GetSystemMetrics(77);
        var width = GetSystemMetrics(78); var height = GetSystemMetrics(79);
        if (width < 2 || height < 2) throw new InvalidOperationException("无法读取桌面尺寸。");
        // SetCursorPos alone does not update the game's own map selection cursor.
        Send(new NativeInput { Type = 0, Data = new InputUnion { Mouse = new MouseInput
        {
            X = (int)Math.Round((point.X - left) * 65535d / (width - 1)),
            Y = (int)Math.Round((point.Y - top) * 65535d / (height - 1)),
            Flags = 0x8000 | 0x4000 | 0x0001
        } } });
    }

    public async Task HoldAsync(string key, int milliseconds, CancellationToken token)
    {
        Check(token);
        var vk = key switch { "Escape" => 0x1Bu, "Enter" => 0x0Du, "Space" => 0x20u, _ when key.Length == 1 => key[0], _ => throw new ArgumentException("Unknown key") };
        var scan = (ushort)MapVirtualKey(vk, 0);
        if (scan == 0) throw new ArgumentException("Unknown scan code");
        SendKey(scan, false); lock (held) held.Add(scan);
        try { await DelayAsync(milliseconds, token); }
        finally { SendKey(scan, true); lock (held) held.Remove(scan); }
    }

    public async Task ZoomAsync(int steps, CancellationToken token)
    {
        if (steps is < -6 or > 6) throw new ArgumentOutOfRangeException(nameof(steps));
        // Separate wheel events: the game may consume a large delta as one step.
        for (var i = 0; i < Math.Abs(steps); i++)
        {
            Check(token);
            Send(new NativeInput { Type = 0, Data = new InputUnion { Mouse = new MouseInput
            { Data = unchecked((uint)(Math.Sign(steps) * 120)), Flags = 0x0800 } } });
            await DelayAsync(100, token);
        }
    }

    public async Task ClickAsync(int x, int y, CancellationToken token)
    {
        MoveCursor(x, y, token); await DelayAsync(180, token);
        Send(new NativeInput { Type = 0, Data = new InputUnion { Mouse = new MouseInput { Flags = 0x0002 } } });
        try { await DelayAsync(90, token); }
        finally { Send(new NativeInput { Type = 0, Data = new InputUnion { Mouse = new MouseInput { Flags = 0x0004 } } }); }
    }

    public async Task DelayAsync(int milliseconds, CancellationToken token)
    {
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < milliseconds) { Check(token); await Task.Delay(20, token); }
        Check(token);
    }

    private static void SendKey(ushort scan, bool release) => Send(new NativeInput
    { Type = 1, Data = new InputUnion { Keyboard = new KeyboardInput { Scan = scan, Flags = 0x0008u | (release ? 0x0002u : 0) } } });
    private static void Send(NativeInput input)
    {
        if (SendInput(1, [input], Marshal.SizeOf<NativeInput>()) != 1) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法向游戏发送输入。");
    }
    public void Dispose()
    {
        ushort[] releasing;
        lock (held) { releasing = held.ToArray(); held.Clear(); }
        foreach (var scan in releasing) { try { SendKey(scan, true); } catch (Win32Exception) { } }
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo
    { public uint Size; public int Width, Height; public ushort Planes, BitCount; public uint Compression, SizeImage; public int XPels, YPels; public uint Used, Important; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeInput { public uint Type; public InputUnion Data; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion
    { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyboardInput Keyboard; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { public int X, Y; public uint Data, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KeyboardInput { public ushort Virtual, Scan; public uint Flags, Time; public nuint Extra; }
    private delegate bool EnumCallback(nint handle, nint data);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EnumWindows(EnumCallback callback, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint handle, StringBuilder className, int capacity);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint handle, uint command);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint handle);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint handle);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint handle);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint handle, out uint id);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint handle);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint handle, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint handle, ref NativePoint point);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint handle);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, NativeInput[] inputs, int size);
    [DllImport("user32.dll")] private static extern nint GetDC(nint handle);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint handle, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint destination, int x, int y, int width, int height, nint source, int sx, int sy, uint raster);
}
