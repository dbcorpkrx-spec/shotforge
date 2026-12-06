using ShotForge.Core.Settings;

namespace ShotForge.Core.Hotkeys;

public sealed record HotkeyProblem(string Action, string Message);

/// <summary>
/// Checks a set of hotkeys for mistakes that can be caught without asking Windows: unreadable text, keys that would
/// break typing, and the same combination assigned twice. Whether another program already owns a combination is only
/// known by trying to register it (see <see cref="HotkeyBindings"/>).
/// </summary>
public static class HotkeyValidator
{
    /// <param name="hotkeys">Action name to hotkey text. Empty text means the action has no hotkey, which is allowed.</param>
    public static IReadOnlyList<HotkeyProblem> Validate(IReadOnlyDictionary<string, string> hotkeys)
    {
        var problems = new List<HotkeyProblem>();
        var seen = new Dictionary<HotkeyGesture, string>();

        foreach (string action in HotkeyActions.All)
        {
            if (!hotkeys.TryGetValue(action, out string? text) || string.IsNullOrWhiteSpace(text)) continue;

            if (!HotkeyGesture.TryParse(text, out HotkeyGesture gesture))
            {
                problems.Add(new HotkeyProblem(action, $"“{text}” não é um atalho válido."));
                continue;
            }

            if (!gesture.HasCommandModifier && !gesture.IsStandaloneKey)
            {
                problems.Add(new HotkeyProblem(action,
                    "Inclua Ctrl, Alt ou Win. Uma tecla comum (ou só com Shift) atrapalharia tudo que você digita."));
                continue;
            }

            if (seen.TryGetValue(gesture, out string? other))
            {
                problems.Add(new HotkeyProblem(action, $"Este atalho já é usado por “{HotkeyActions.Label(other)}”."));
                continue;
            }
            seen[gesture] = action;
        }

        return problems;
    }
}
