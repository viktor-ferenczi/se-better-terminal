using VRage.Input;

namespace ClientPlugin.Comms;

internal static class EnterKey
{
    // The game samples the keyboard once per frame, but typed characters come
    // from the window's message queue. An Enter tap that starts and ends inside
    // one long frame never shows as a new key press, yet its '\r' still arrives
    // and the multiline draft turns it into a line break instead of a send
    // (SE-2814). Count that character as the press when the key was not seen
    // down in this frame or the one before. Windows sends Enter as '\r' and
    // Ctrl+Enter as '\n'.
    internal static bool Pressed(IMyInput input)
    {
        if (input.IsNewKeyPressed(MyKeys.Enter))
            return true;
        return !Seen(input) && HasCharacter(input);
    }

    // An Enter character for a press already handled: one that arrives a frame
    // after the key-down, or the key repeat while Enter is held. Where Enter
    // sends, the draft must not get it as a line break.
    internal static bool Repeated(IMyInput input) =>
        !input.IsNewKeyPressed(MyKeys.Enter) && Seen(input) && HasCharacter(input);

    private static bool Seen(IMyInput input) =>
        input.IsKeyPress(MyKeys.Enter) || input.WasKeyPress(MyKeys.Enter);

    private static bool HasCharacter(IMyInput input)
    {
        foreach (var character in input.TextInput)
            if (character is '\r' or '\n')
                return true;
        return false;
    }
}
