using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace AmericasLauncher.Services;

public sealed class GamepadService : IDisposable
{
    public enum Nav { Up, Down, Left, Right }

    public event Action<Nav>? Navigate;
    public event Action? Confirm;
    public event Action? Back;
    public event Action? PreviousTab;
    public event Action? NextTab;
    public event Action? StartPressed;

    private const ushort ButtonDpadUp = 0x0001;
    private const ushort ButtonDpadDown = 0x0002;
    private const ushort ButtonDpadLeft = 0x0004;
    private const ushort ButtonDpadRight = 0x0008;
    private const ushort ButtonLeftShoulder = 0x0100;
    private const ushort ButtonRightShoulder = 0x0200;
    private const ushort ButtonA = 0x1000;
    private const ushort ButtonB = 0x2000;
    private const ushort ButtonStart = 0x0010;

    private const uint ErrorSuccess = 0;
    private const short StickDeadzone = 7849;
    private const int FirstRepeatMs = 400;
    private const int RepeatMs = 120;

    private readonly DispatcherTimer _timer;
    private readonly Func<bool> _canListen;
    private int _activeIndex = -1;
    private ushort _lastButtons;
    private readonly Repeater[] _repeaters = { new(), new(), new(), new() };
    private bool _disposed;

    public GamepadService(Func<bool> canListen)
    {
        _canListen = canListen;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = ActiveRate };
        _timer.Tick += OnTick;
    }

    public void Start() => _timer.Start();

    private static readonly TimeSpan ActiveRate = TimeSpan.FromMilliseconds(16);
    private static readonly TimeSpan PausedRate = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan NoPadRate = TimeSpan.FromSeconds(2);

    private void PollEvery(TimeSpan rate)
    {
        if (_timer.Interval != rate) _timer.Interval = rate;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnTick;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        try
        {
            if (!TryReadPad(out var pad))
            {
                PollEvery(NoPadRate);
                ResetInput();
                return;
            }

            if (!_canListen())
            {
                _lastButtons = pad.Buttons;
                ResetInput();
                PollEvery(PausedRate);
                return;
            }
            PollEvery(ActiveRate);

            var now = DateTime.UtcNow;
            var buttons = pad.Buttons;
            var pressed = (buttons & ~_lastButtons);
            _lastButtons = buttons;

            bool stickUp = false, stickDown = false, stickLeft = false, stickRight = false;
            int x = pad.ThumbLX, y = pad.ThumbLY;
            if (Math.Abs(x) > StickDeadzone || Math.Abs(y) > StickDeadzone)
            {
                if (Math.Abs(x) >= Math.Abs(y))
                {
                    stickRight = x > 0;
                    stickLeft = x < 0;
                }
                else
                {
                    stickUp = y > 0;
                    stickDown = y < 0;
                }
            }

            FireIfDue(_repeaters[0], (buttons & ButtonDpadUp) != 0 || stickUp, now, GamepadService.Nav.Up);
            FireIfDue(_repeaters[1], (buttons & ButtonDpadDown) != 0 || stickDown, now, GamepadService.Nav.Down);
            FireIfDue(_repeaters[2], (buttons & ButtonDpadLeft) != 0 || stickLeft, now, GamepadService.Nav.Left);
            FireIfDue(_repeaters[3], (buttons & ButtonDpadRight) != 0 || stickRight, now, GamepadService.Nav.Right);

            if ((pressed & ButtonA) != 0) Confirm?.Invoke();
            if ((pressed & ButtonB) != 0) Back?.Invoke();
            if ((pressed & ButtonLeftShoulder) != 0) PreviousTab?.Invoke();
            if ((pressed & ButtonRightShoulder) != 0) NextTab?.Invoke();
            if ((pressed & ButtonStart) != 0) StartPressed?.Invoke();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Controller input: {ex.Message}");
        }
    }

    private void FireIfDue(Repeater repeater, bool down, DateTime now, Nav nav)
    {
        if (repeater.Update(down, now, FirstRepeatMs, RepeatMs))
            Navigate?.Invoke(nav);
    }

    private void ResetInput()
    {
        foreach (var r in _repeaters) r.Reset();
    }

    private bool TryReadPad(out XInputGamepad pad)
    {
        pad = default;
        if (_activeIndex >= 0)
        {
            if (XInputGetState((uint)_activeIndex, out var state) == ErrorSuccess)
            {
                pad = state.Gamepad;
                return true;
            }
            _activeIndex = -1;
        }

        for (var i = 0; i < 4; i++)
        {
            if (XInputGetState((uint)i, out var state) == ErrorSuccess)
            {
                _activeIndex = i;
                pad = state.Gamepad;
                return true;
            }
        }
        return false;
    }

    private sealed class Repeater
    {
        private bool _held;
        private DateTime _next;

        public bool Update(bool down, DateTime now, int firstMs, int repeatMs)
        {
            if (!down)
            {
                _held = false;
                return false;
            }
            if (!_held)
            {
                _held = true;
                _next = now.AddMilliseconds(firstMs);
                return true;
            }
            if (now < _next) return false;
            _next = now.AddMilliseconds(repeatMs);
            return true;
        }

        public void Reset() => _held = false;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XInputGamepad
    {
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short ThumbLX;
        public short ThumbLY;
        public short ThumbRX;
        public short ThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint PacketNumber;
        public XInputGamepad Gamepad;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    private static extern uint XInputGetState(uint dwUserIndex, out XInputState pState);
}
