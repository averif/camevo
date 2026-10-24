namespace WheelConvt.Core.Interaction;

public enum ModifierKey
{
    Shift,
    Ctrl,
    Alt,
}

/// <summary>
/// Detects a "tap" of one modifier: pressed and released within <c>maxTap</c> with no other key
/// pressed in between, and no other modifier already held when it went down (Ctrl+Shift during a drag
/// is Explorer's "create shortcut" gesture, never a tap; found in Phase 2 T8). Holding the modifier longer is not a tap, so Explorer's own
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
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;

    private readonly ModifierKey _key;
    private readonly long _maxTapMs;
    private bool _isDown;
    private bool _otherKeyPressed;
    private int _otherModifiersHeld;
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
        TrackOtherModifier(virtualKey, isUp, isOurs);

        if (!isUp)
        {
            if (isOurs)
            {
                // Auto-repeat downs arrive while held; only the first one starts a tap.
                if (!_isDown)
                {
                    _isDown = true;
                    _otherKeyPressed = _otherModifiersHeld != 0; // part of a chord: not a tap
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

        // Held modifiers are kept: a key still held when a drag starts still makes a chord.
    }

    // One bit per other modifier (Shift, Ctrl, Alt, Windows), so a chord is seen whichever key is first.
    private void TrackOtherModifier(int virtualKey, bool isUp, bool isOurs)
    {
        if (isOurs)
        {
            return;
        }

        var bit = virtualKey switch
        {
            VkShift or VkLShift or VkRShift => 1,
            VkControl or VkLControl or VkRControl => 2,
            VkMenu or VkLMenu or VkRMenu => 4,
            VkLWin or VkRWin => 8,
            _ => 0,
        };
        _otherModifiersHeld = isUp ? _otherModifiersHeld & ~bit : _otherModifiersHeld | bit;
    }
}
