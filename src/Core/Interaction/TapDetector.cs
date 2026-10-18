namespace WheelConvt.Core.Interaction;

public enum ModifierKey
{
    Shift,
    Ctrl,
    Alt,
}

/// <summary>
/// Detects a "tap" of one modifier: pressed and released within <c>maxTap</c> with no other key
/// pressed in between. Holding the modifier longer is not a tap, so Explorer's own
/// hold-Shift-to-move / hold-Ctrl-to-copy gestures keep working untouched.
/// Feed it low-level keyboard events only while a drag is in progress, and call
/// <see cref="Reset"/> when a drag starts so a key already held before the drag never counts.
/// </summary>
public sealed class TapDetector
{
    // Win32 virtual-key codes (WinUser.h). Low-level hooks usually report the left/right variants.
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkLShift = 0xA0;
    private const int VkRShift = 0xA1;
    private const int VkLControl = 0xA2;
    private const int VkRControl = 0xA3;
    private const int VkLMenu = 0xA4;
    private const int VkRMenu = 0xA5;

    private readonly ModifierKey _key;
    private readonly long _maxTapMs;
    private bool _isDown;
    private bool _otherKeyPressed;
    private long _downAtMs;

    public TapDetector(ModifierKey key, TimeSpan maxTap)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxTap, TimeSpan.Zero);
        _key = key;
        _maxTapMs = (long)maxTap.TotalMilliseconds;
    }

    public ModifierKey Key => _key;

    public static bool IsModifier(ModifierKey key, int virtualKey) => key switch
    {
        ModifierKey.Shift => virtualKey is VkShift or VkLShift or VkRShift,
        ModifierKey.Ctrl => virtualKey is VkControl or VkLControl or VkRControl,
        ModifierKey.Alt => virtualKey is VkMenu or VkLMenu or VkRMenu,
        _ => false,
    };

    /// <summary>Returns true exactly when this event completes a tap.</summary>
    public bool OnKey(int virtualKey, bool isUp, long timestampMs)
    {
        var isOurs = IsModifier(_key, virtualKey);

        if (!isUp)
        {
            if (isOurs)
            {
                // Auto-repeat downs arrive while held; only the first one starts a tap.
                if (!_isDown)
                {
                    _isDown = true;
                    _otherKeyPressed = false;
                    _downAtMs = timestampMs;
                }
            }
            else if (_isDown)
            {
                _otherKeyPressed = true;
            }

            return false;
        }

        if (!isOurs || !_isDown)
        {
            return false;
        }

        _isDown = false;
        var held = timestampMs - _downAtMs;
        return !_otherKeyPressed && held >= 0 && held <= _maxTapMs;
    }

    public void Reset()
    {
        _isDown = false;
        _otherKeyPressed = false;
    }
}
