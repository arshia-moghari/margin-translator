using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Verification;

internal sealed class DesktopInput(int pid) : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] internal struct XY { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct CursorInfo { public int Size, Flags; public nint Cursor; public XY Position; }
    [StructLayout(LayoutKind.Sequential)] struct Mouse { public int X,Y; public uint Data, Flags, Time; public nuint Info; }
    [StructLayout(LayoutKind.Sequential)] struct Keyboard { public ushort Key, Scan; public uint Flags, Time; public nuint Info; }
    [StructLayout(LayoutKind.Explicit)] struct Event { [FieldOffset(0)] public Mouse Mouse; [FieldOffset(0)] public Keyboard Keyboard; }
    [StructLayout(LayoutKind.Sequential)] struct Input { public uint Type; public Event Event; }
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out XY p);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(XY xy);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] input, int size);
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll", EntryPoint="LoadCursorW")] static extern nint LoadCursor(nint instance, int id);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint hwnd, uint flag);

    static XY Position() { Program.Check(GetCursorPos(out var xy), "GetCursorPos"); return xy; }
    readonly XY original = Position();
    XY? last;
    internal static nint RootAt(Point p) => GetAncestor(WindowFromPoint(new() { X=(int)p.X, Y=(int)p.Y }), 2);
    void CheckProcess(nint handle)
    {
        GetWindowThreadProcessId(handle, out uint process);
        Program.Check(process == pid, "User foreground or hit-test target changed; input stopped.");
    }
    internal static nint Handle(Window w) => new WindowInteropHelper(w).Handle;
    internal static bool CursorIs(int id)
    {
        var current = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        return GetCursorInfo(ref current) && current.Cursor == LoadCursor(0, id);
    }
    public async Task Move(Point point, nint target)
    {
        CheckProcess(GetForegroundWindow()); CheckProcess(target);
        Program.Check(RootAt(point) == target, "Pointer point obscured or outside the intended window.");
        last = new XY { X=(int)point.X,Y=(int)point.Y };
        Program.Check(SetCursorPos(last.Value.X, last.Value.Y), "move cursor");
        await Task.Delay(60);
    }
    public void MouseButton(bool down, nint target)
    {
        var xy = Position(); CheckProcess(GetForegroundWindow()); CheckProcess(target);
        Program.Check(RootAt(new(xy.X,xy.Y)) == target, "click target changed");
        var item = new Input { Event = new Event { Mouse = new Mouse { Flags = down ? 2u : 4u } } };
        Program.Check(SendInput(1,[item],Marshal.SizeOf<Input>()) == 1, "mouse input");
    }
    public async Task Click(Point point, nint target)
    {
        await Move(point,target);
        MouseButton(true,target); MouseButton(false,target); await Task.Delay(100);
    }
    public async Task FocusFixture(Point point, nint target)
    {
        CheckProcess(target);
        Program.Check(RootAt(point) == target, "fixture focus target is obscured");
        last = new XY { X = (int)point.X, Y = (int)point.Y };
        Program.Check(SetCursorPos(last.Value.X, last.Value.Y) && RootAt(point) == target, "fixture focus position");
        var down = new Input { Event = new Event { Mouse = new Mouse { Flags = 2 } } };
        var up = new Input { Event = new Event { Mouse = new Mouse { Flags = 4 } } };
        Program.Check(SendInput(2, [down, up], Marshal.SizeOf<Input>()) == 2, "activate fixture by mouse");
        await Task.Delay(150);
    }
    public async Task Wheel(Point point, nint target, int delta)
    {
        await Move(point, target);
        var item = new Input { Event = new Event { Mouse = new Mouse { Flags = 0x0800, Data = unchecked((uint)delta) } } };
        Program.Check(SendInput(1, [item], Marshal.SizeOf<Input>()) == 1, "mouse wheel");
        await Task.Delay(150);
    }
    public async Task Key(ushort key, nint target, ushort modifier = 0)
    {
        CheckProcess(target);
        Program.Check(GetForegroundWindow() == target, "keyboard foreground changed");
        Input Make(ushort vk, bool up) => new() { Type = 1, Event = new Event { Keyboard = new Keyboard { Key=vk, Flags=up ? 2u : 0u } } };
        Input[] events = modifier == 0 ? [Make(key,false),Make(key,true)] : [Make(modifier,false),Make(key,false),Make(key,true),Make(modifier,true)];
        Program.Check(SendInput((uint)events.Length,events,Marshal.SizeOf<Input>()) == events.Length,"keyboard input");
        await Task.Delay(80);
    }
    public void Dispose()
    {
        var actual = Position();
        if (last is { } p && actual.X == p.X && actual.Y == p.Y) SetCursorPos(original.X, original.Y);
    }
}
