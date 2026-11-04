using System.Globalization;

namespace WheelConvt.Core.Interaction;

/// <summary>Modifiers of a hotkey. The values are Windows' MOD_ALT, MOD_CONTROL and MOD_SHIFT.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Ctrl = 0x2,
    Shift = 0x4,
}

/// <summary>Why a hotkey can't be used (T10 decision B). Each maps to a short message.</summary>
public enum HotkeyError
{
    None,

    /// <summary>Ctrl or Alt (or both) must be part of it, so typing never triggers it.</summary>
    NeedsCtrlOrAlt,

    /// <summary>Only letters, digits, F1–F24 (not F12), Space and the navigation keys.</summary>
    KeyNotAllowed,

    /// <summary>Windows or most apps already use it (Alt+Space, Alt+F4, Ctrl+Alt+Delete).</summary>
    Reserved,
}

/// <summary>
/// The "open the wheel for the selected files" shortcut (PHASE2_PLAN.md section 7, T10). Pure: parsing,
/// display text and the rules of decision B. Registering it is done by Native.
/// </summary>
public readonly record struct Hotkey(HotkeyModifiers Modifiers, int Key)
{
    private const int VkSpace = 0x20;
    private const int VkF4 = 0x73;
    private const int VkF12 = 0x7B;
    private const int VkDelete = 0x2E;

    private static readonly (int Vk, string Name)[] NamedKeys =
    [
        (VkSpace, "Space"), (0x21, "PageUp"), (0x22, "PageDown"), (0x23, "End"), (0x24, "Home"), (0x2D, "Insert"), (VkDelete, "Delete"),
    ];

    /// <summary>Ctrl+Alt+Space (Q6, approved default).</summary>
    public static Hotkey Default { get; } = new(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, VkSpace);

    /// <summary>Ctrl+Alt+Shift+Space: used when another app already has the default (owner decision
    /// 2026-11-04, option C). Rarely taken, and types nothing on any keyboard layout.</summary>
    public static Hotkey Fallback { get; } = new(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Shift, VkSpace);

    public HotkeyError Validate()
    {
        if ((Modifiers & ~(HotkeyModifiers.Alt | HotkeyModifiers.Ctrl | HotkeyModifiers.Shift)) != 0)
        {
            return HotkeyError.KeyNotAllowed;
        }

        if ((Modifiers & (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt)) == 0)
        {
            return HotkeyError.NeedsCtrlOrAlt;
        }

        if (KeyName(Key) is null)
        {
            return HotkeyError.KeyNotAllowed;
        }

        var alt = Modifiers.HasFlag(HotkeyModifiers.Alt);
        var ctrl = Modifiers.HasFlag(HotkeyModifiers.Ctrl);
        return (alt && !ctrl && Key == VkSpace)    // the window menu
            || (alt && Key == VkF4)                // close window
            || (alt && ctrl && Key == VkDelete)    // the secure attention sequence
            ? HotkeyError.Reserved
            : HotkeyError.None;
    }

    /// <summary>"Ctrl+Alt+Space" (always in this modifier order).</summary>
    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(HotkeyModifiers.Ctrl))
        {
            parts.Add("Ctrl");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        parts.Add(KeyName(Key) ?? string.Create(CultureInfo.InvariantCulture, $"0x{Key:X2}"));
        return string.Join('+', parts);
    }

    /// <summary>Parses "Ctrl+Alt+Space" (any case, any modifier order). Returns false for anything
    /// that isn't modifiers plus exactly one allowed key; validity rules are <see cref="Validate"/>.</summary>
    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 40)
        {
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        int? key = null;
        foreach (var raw in text.Split('+'))
        {
            var part = raw.Trim();
            HotkeyModifiers? m = part.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" => HotkeyModifiers.Ctrl,
                "ALT" => HotkeyModifiers.Alt,
                "SHIFT" => HotkeyModifiers.Shift,
                _ => null,
            };
            if (m is { } mod)
            {
                if (modifiers.HasFlag(mod))
                {
                    return false;
                }

                modifiers |= mod;
            }
            else if (key is null && KeyFromName(part) is { } k)
            {
                key = k;
            }
            else
            {
                return false;
            }
        }

        if (key is not { } found)
        {
            return false;
        }

        hotkey = new Hotkey(modifiers, found);
        return true;
    }

    /// <summary>The display name of an allowed key, or null if the key isn't allowed (F12 is reserved
    /// for debuggers by Windows).</summary>
    public static string? KeyName(int vk) => vk switch
    {
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        VkF12 => null,
        >= 0x70 and <= 0x87 => string.Create(CultureInfo.InvariantCulture, $"F{vk - 0x6F}"),
        _ => NamedKeys.FirstOrDefault(k => k.Vk == vk).Name,
    };

    private static int? KeyFromName(string name)
    {
        if (name.Length == 1 && char.ToUpperInvariant(name[0]) is var c and (>= 'A' and <= 'Z' or >= '0' and <= '9'))
        {
            return c;
        }

        if (name.Length is 2 or 3 && (name[0] is 'F' or 'f') && int.TryParse(name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var f) && f is >= 1 and <= 24 && f != 12)
        {
            return 0x6F + f;
        }

        foreach (var (vk, n) in NamedKeys)
        {
            if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
            {
                return vk;
            }
        }

        return null;
    }
}

/// <summary>The selection hotkey setting: on by default, Ctrl+Alt+Space (PHASE2_PLAN.md section 8).</summary>
public sealed record SelectionHotkeySetting(bool Enabled, Hotkey Keys)
{
    public static SelectionHotkeySetting Default { get; } = new(true, Hotkey.Default);

    /// <summary>The shortcuts to try, in order: the default falls back to <see cref="Hotkey.Fallback"/>
    /// when another app has it; a shortcut the user chose is never swapped for another.</summary>
    public IReadOnlyList<Hotkey> Candidates => !Enabled ? [] : Keys == Hotkey.Default ? [Hotkey.Default, Hotkey.Fallback] : [Keys];
}
