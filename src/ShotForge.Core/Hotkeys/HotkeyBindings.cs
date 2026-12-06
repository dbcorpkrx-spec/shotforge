namespace ShotForge.Core.Hotkeys;

public enum HotkeyFailure
{
    /// <summary>The text cannot be read as a key combination.</summary>
    Invalid,
    /// <summary>Windows refused the registration: another program (or Windows itself) already owns the combination.</summary>
    InUse,
}

public sealed record HotkeyBindingFailure(string Action, string Text, HotkeyFailure Reason);

/// <summary>
/// Keeps the set of registered hotkeys in step with the settings, so they can be changed while the program runs.
/// </summary>
public sealed class HotkeyBindings
{
    private readonly HotkeyManager _manager;
    private readonly IReadOnlyDictionary<string, Action> _actions;
    private readonly Dictionary<string, int> _registrationIds = new();
    private Dictionary<string, string> _active = new();

    // What the user asked for last, whether or not every entry could be registered. Used to restore after a
    // rejected change or after the settings window (which suspends the hotkeys) closes.
    private Dictionary<string, string> _desired = new();
    private bool _suspended;
    private IReadOnlyList<HotkeyBindingFailure> _failures = Array.Empty<HotkeyBindingFailure>();

    public HotkeyBindings(HotkeyManager manager, IReadOnlyDictionary<string, Action> actions)
    {
        _manager = manager;
        _actions = actions;
    }

    /// <summary>The hotkey text per action that is currently registered with Windows.</summary>
    public IReadOnlyDictionary<string, string> Active => _active;

    public bool IsSuspended => _suspended;

    /// <summary>What the most recent <see cref="Apply"/> could not register (empty when everything works).</summary>
    public IReadOnlyList<HotkeyBindingFailure> Failures => _failures;

    /// <summary>
    /// Registers everything it can and reports what it could not. Used at startup, where one bad entry
    /// should not stop the others from working.
    /// </summary>
    public IReadOnlyList<HotkeyBindingFailure> Apply(IReadOnlyDictionary<string, string> hotkeys)
    {
        _desired = new Dictionary<string, string>(hotkeys);
        _suspended = false;
        UnregisterAll();

        var failures = new List<HotkeyBindingFailure>();
        var active = new Dictionary<string, string>();

        foreach ((string action, Action run) in _actions)
        {
            if (!hotkeys.TryGetValue(action, out string? text) || string.IsNullOrWhiteSpace(text)) continue; // no hotkey

            if (!HotkeyGesture.TryParse(text, out HotkeyGesture gesture))
            {
                failures.Add(new HotkeyBindingFailure(action, text, HotkeyFailure.Invalid));
                continue;
            }

            if (_manager.Register(gesture, run) is not int id)
            {
                failures.Add(new HotkeyBindingFailure(action, text, HotkeyFailure.InUse));
                continue;
            }

            _registrationIds[action] = id;
            active[action] = text;
        }

        _active = active;
        _failures = failures;
        return failures;
    }

    /// <summary>
    /// All-or-nothing replacement: if any new hotkey cannot be registered, the previous set is registered again
    /// and the failures are returned, so a rejected change never leaves the user without working hotkeys.
    /// </summary>
    public IReadOnlyList<HotkeyBindingFailure> TryReplace(IReadOnlyDictionary<string, string> hotkeys)
    {
        Dictionary<string, string> previous = new(_desired);

        IReadOnlyList<HotkeyBindingFailure> failures = Apply(hotkeys);
        if (failures.Count == 0) return failures;

        Apply(previous);
        return failures;
    }

    /// <summary>
    /// Releases every hotkey without forgetting the settings. While a window is recording a new combination, an
    /// active hotkey would be swallowed by Windows (and trigger its action) before the window could see the keys.
    /// </summary>
    public void Suspend()
    {
        if (_suspended) return;
        UnregisterAll();
        _suspended = true;
    }

    /// <summary>Registers the settings again after <see cref="Suspend"/>. Does nothing if not suspended.</summary>
    public void Resume()
    {
        if (_suspended) Apply(_desired);
    }

    private void UnregisterAll()
    {
        foreach (int id in _registrationIds.Values) _manager.Unregister(id);
        _registrationIds.Clear();
        _active = new Dictionary<string, string>();
    }
}
