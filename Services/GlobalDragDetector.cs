using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using DropHold.Native;

namespace DropHold.Services;

internal sealed class GlobalDragDetector : IDisposable
{
    private const uint GA_ROOT = 2;

    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _pollTimer;
    private readonly Win32Interop.LowLevelMouseProc _hookProc;

    private IntPtr _hookHandle;
    private IntPtr _ownHwnd;

    private readonly object _stateLock = new();
    private bool _isLeftDown;
    private bool _startedInOwnWindow;
    private bool _dragActive;
    private Win32Interop.POINT _downPoint;
    private Win32Interop.POINT _currentPoint;

    public event Action<Win32Interop.POINT>? DragStarted;
    public event Action? DragEnded;

    public GlobalDragDetector(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _hookProc = HookCallback;

        _pollTimer = new DispatcherTimer(DispatcherPriority.Input, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(25)
        };
        _pollTimer.Tick += OnPollTick;
    }

    public void SetOwnWindowHandle(IntPtr hwnd) => _ownHwnd = hwnd;

    public void Start()
    {
        if (_hookHandle != IntPtr.Zero) return;

        using var process = Process.GetCurrentProcess();
        using var module = process.MainModule;
        IntPtr moduleHandle = Win32Interop.GetModuleHandle(module?.ModuleName);
        _hookHandle = Win32Interop.SetWindowsHookEx(Win32Interop.WH_MOUSE_LL, _hookProc, moduleHandle, 0);
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            var hookStruct = Marshal.PtrToStructure<Win32Interop.MSLLHOOKSTRUCT>(lParam);

            if (msg == Win32Interop.WM_LBUTTONDOWN)
            {
                bool isOwn = IsPointInOwnWindow(hookStruct.pt);
                lock (_stateLock)
                {
                    _isLeftDown = true;
                    _startedInOwnWindow = isOwn;
                    _dragActive = false;
                    _downPoint = hookStruct.pt;
                    _currentPoint = hookStruct.pt;
                }
                _dispatcher.BeginInvoke(() => _pollTimer.Start());
            }
            else if (msg == Win32Interop.WM_MOUSEMOVE)
            {
                lock (_stateLock)
                {
                    if (_isLeftDown)
                    {
                        _currentPoint = hookStruct.pt;
                    }
                }
            }
            else if (msg == Win32Interop.WM_LBUTTONUP)
            {
                bool wasDragActive;
                lock (_stateLock)
                {
                    wasDragActive = _dragActive;
                    _isLeftDown = false;
                    _dragActive = false;
                    _startedInOwnWindow = false;
                }
                _dispatcher.BeginInvoke(() =>
                {
                    _pollTimer.Stop();
                    if (wasDragActive)
                    {
                        DragEnded?.Invoke();
                    }
                });
            }
        }

        return Win32Interop.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private void OnPollTick(object? sender, EventArgs e)
    {
        bool leftStillDown = (Win32Interop.GetAsyncKeyState(Win32Interop.VK_LBUTTON) & 0x8000) != 0;

        Win32Interop.POINT downPt;
        Win32Interop.POINT curPt;
        bool ownWin;
        bool alreadyActive;

        lock (_stateLock)
        {
            if (!_isLeftDown || !leftStillDown)
            {
                bool wasActive = _dragActive;
                _isLeftDown = false;
                _dragActive = false;
                _startedInOwnWindow = false;
                _pollTimer.Stop();
                if (wasActive)
                {
                    DragEnded?.Invoke();
                }
                return;
            }

            downPt = _downPoint;
            curPt = _currentPoint;
            ownWin = _startedInOwnWindow;
            alreadyActive = _dragActive;
        }

        if (ownWin || alreadyActive) return;

        int dx = Math.Abs(curPt.X - downPt.X);
        int dy = Math.Abs(curPt.Y - downPt.Y);

        // Wait until user actually moves past a small threshold
        if (dx < 8 && dy < 8) return;

        // Only react to a Windows drag-image window. Mouse movement alone also
        // occurs during text selection, window movement, and ordinary controls.
        if (Win32Interop.HasActiveShellDragWindow())
        {
            ActivateDrag(curPt);
        }
    }

    private void ActivateDrag(Win32Interop.POINT curPt)
    {
        lock (_stateLock)
        {
            if (!_isLeftDown || _dragActive) return;
            _dragActive = true;
        }
        DragStarted?.Invoke(curPt);
    }

    private bool IsPointInOwnWindow(Win32Interop.POINT pt)
    {
        if (_ownHwnd == IntPtr.Zero) return false;
        IntPtr hwnd = Win32Interop.WindowFromPoint(pt);
        if (hwnd == IntPtr.Zero) return false;
        IntPtr root = Win32Interop.GetAncestor(hwnd, GA_ROOT);
        return hwnd == _ownHwnd || root == _ownHwnd;
    }

    public void Dispose()
    {
        _pollTimer.Stop();
        if (_hookHandle != IntPtr.Zero)
        {
            Win32Interop.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }
}
