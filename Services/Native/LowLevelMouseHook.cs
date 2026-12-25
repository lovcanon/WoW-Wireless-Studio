using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace WoWWirelessStudio.Services.Native;

/// <summary>
/// Captures the five standard mouse buttons (logical keys 1..5) through a
/// WH_MOUSE_LL hook on a dedicated message-loop thread. MI_01 reports are
/// consumed inside mouhid/mouclass and never reach an upper HID filter, so
/// user-mode hooking is the only capture and suppression point for these
/// keys. The callback only performs bit checks and an enqueue; injected
/// events (LLMHF_INJECTED) are always passed through so the hook never
/// swallows output produced by SendInputOutputSink. Because the sink does
/// not tag dwExtraInfo with a magic value, every injected event is treated
/// as foreign output, which is the documented trade-off of this design.
/// </summary>
public sealed class LowLevelMouseHook : IDisposable
{
    public const nuint InjectionExtraInfoMagic = 0x57574D31;

    private const int WhMouseLl = 14;
    private const uint WmQuit = 0x0012;
    private const uint WmLButtonDown = 0x0201;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmRButtonDown = 0x0204;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmMButtonDown = 0x0207;
    private const uint WmMButtonUp = 0x0208;
    private const uint WmXButtonDown = 0x020B;
    private const uint WmXButtonUp = 0x020C;
    private const uint XButton1 = 0x0001;
    private const uint XButton2 = 0x0002;
    private const uint LlmhfInjected = 0x00000001;
    private const uint LlmhfLowerIntegrityInjected = 0x00000002;

    private readonly Func<int, bool> _shouldSuppress;
    private readonly ConcurrentQueue<ButtonState> _states = new();
    private readonly ManualResetEventSlim _installed = new(false);
    private readonly HookProc _proc;
    private readonly Thread _thread;
    private IntPtr _hook;
    private uint _threadId;
    private int _installError;
    private volatile bool _disposed;

    public LowLevelMouseHook(Func<int, bool> shouldSuppress)
    {
        _shouldSuppress = shouldSuppress ??
            throw new ArgumentNullException(nameof(shouldSuppress));
        _proc = HookCallback;
        _thread = new Thread(MessageLoop)
        {
            IsBackground = true,
            Name = "WowWireless low-level mouse hook"
        };
        _thread.Start();
        _installed.Wait();
        if (_hook == IntPtr.Zero)
        {
            _thread.Join(TimeSpan.FromSeconds(1));
            throw new Win32Exception(_installError);
        }
    }

    public event Action<ButtonState>? StateChanged;

    public event Action<Exception>? Failed;

    public static bool IsInjected(uint flags) =>
        (flags & (LlmhfInjected | LlmhfLowerIntegrityInjected)) != 0;

    public static bool IsOwnInjection(uint flags, nuint extraInfo) =>
        extraInfo == InjectionExtraInfoMagic && IsInjected(flags);

    public static bool ShouldSuppressButton(
        uint message,
        uint mouseDataHighWord,
        uint flags,
        Func<int, bool> shouldSuppress)
    {
        if (IsInjected(flags))
        {
            return false;
        }

        return TryTranslate(message, mouseDataHighWord, out ButtonState state) &&
            shouldSuppress(state.ButtonIndex);
    }

    public static bool TryTranslate(
        uint message,
        uint mouseDataHighWord,
        out ButtonState state)
    {
        switch (message)
        {
            case WmLButtonDown:
                state = new ButtonState(1, true);
                return true;
            case WmLButtonUp:
                state = new ButtonState(1, false);
                return true;
            case WmRButtonDown:
                state = new ButtonState(2, true);
                return true;
            case WmRButtonUp:
                state = new ButtonState(2, false);
                return true;
            case WmMButtonDown:
                state = new ButtonState(3, true);
                return true;
            case WmMButtonUp:
                state = new ButtonState(3, false);
                return true;
            case WmXButtonDown when mouseDataHighWord == XButton1:
                state = new ButtonState(4, true);
                return true;
            case WmXButtonUp when mouseDataHighWord == XButton1:
                state = new ButtonState(4, false);
                return true;
            case WmXButtonDown when mouseDataHighWord == XButton2:
                state = new ButtonState(5, true);
                return true;
            case WmXButtonUp when mouseDataHighWord == XButton2:
                state = new ButtonState(5, false);
                return true;
            default:
                state = default;
                return false;
        }
    }

    public IReadOnlyList<ButtonState> DrainStates()
    {
        var drained = new List<ButtonState>();
        while (_states.TryDequeue(out ButtonState state))
        {
            drained.Add(state);
        }

        return drained;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_threadId != 0)
        {
            PostThreadMessageW(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
        }

        if (_thread.IsAlive && Thread.CurrentThread != _thread)
        {
            _thread.Join(TimeSpan.FromSeconds(2));
        }

        _installed.Dispose();
    }

    private void MessageLoop()
    {
        _threadId = GetCurrentThreadId();
        _hook = SetWindowsHookExW(WhMouseLl, _proc, IntPtr.Zero, 0);
        if (_hook == IntPtr.Zero)
        {
            _installError = Marshal.GetLastWin32Error();
            _installed.Set();
            return;
        }

        _installed.Set();
        try
        {
            while (GetMessageW(out Msg message, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref message);
                DispatchMessageW(ref message);
            }
        }
        catch (Exception exception)
        {
            Failed?.Invoke(exception);
        }
        finally
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }

    private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && !_disposed)
        {
            MsLlHookStruct info = Marshal.PtrToStructure<MsLlHookStruct>(lParam);
            uint message = (uint)wParam.ToInt64();
            uint highWord = (info.MouseData >> 16) & 0xFFFF;
            bool suppress = false;
            try
            {
                suppress = ShouldSuppressButton(
                    message,
                    highWord,
                    info.Flags,
                    _shouldSuppress);
            }
            catch (Exception exception)
            {
                Failed?.Invoke(exception);
            }

            if (suppress)
            {
                if (TryTranslate(message, highWord, out ButtonState state))
                {
                    Enqueue(state);
                }

                return (IntPtr)1;
            }

            if (!IsInjected(info.Flags) &&
                TryTranslate(message, highWord, out ButtonState passthrough))
            {
                Enqueue(passthrough);
            }
        }

        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private void Enqueue(ButtonState state)
    {
        _states.Enqueue(state);
        StateChanged?.Invoke(state);
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct MsLlHookStruct
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr Handle;
        public uint Message;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookExW(
        int hookType,
        HookProc proc,
        IntPtr module,
        uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(
        IntPtr hook,
        int code,
        IntPtr wParam,
        IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(
        out Msg message,
        IntPtr handle,
        uint filterMin,
        uint filterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg message);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref Msg message);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostThreadMessageW(
        uint threadId,
        uint message,
        IntPtr wParam,
        IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
