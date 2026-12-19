using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Sandbox.Game.Gui;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.Utils;

namespace ClientPlugin.Comms;

// Gives mods the text the player sends, as MyAPIUtilities.EnterMessage does
// for the stock chat, and tells whether a mod took it.
internal static class ModChatHooks
{
    // No mod command starts with a word joiner.
    private const string Probe = "\u2060";

    private const BindingFlags Field = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo Entered = typeof(MyAPIUtilities).GetField(
        "MessageEntered",
        Field
    );
    private static readonly FieldInfo EnteredSender = typeof(MyAPIUtilities).GetField(
        "MessageEnteredSender",
        Field
    );

    internal static bool Taken(ulong sender, string text)
    {
        if (!MyGuiScreenTerminal.IsOpen)
        {
            var sendToOthers = true;
            MyAPIUtilities.Static.EnterMessage(sender, text, ref sendToOthers);
            return !sendToOthers;
        }

        var (taken, ignored) = Claim(text, Hooks(sender));
        foreach (var name in ignored)
            MyLog.Default.WriteLine($"{Plugin.Name}: {name} takes every chat line, ignored");
        return taken;
    }

    // Some mods take every chat line while their HUD menu is open. No HUD menu
    // takes input under the Terminal, yet such a menu can stay open there:
    // Ctrl+Enter holds Ctrl, which opens Build Vision's peek on a nearby block,
    // then the Terminal comes up and Build Vision stops reading input, so its
    // menu stays open and its hook takes every message (SE-2884). A hook that
    // also takes a line no command matches takes everything, so its claim is
    // left out. Each hook gets a flag of its own for this, where the stock
    // chat passes one flag along the hooks.
    internal static (bool Taken, List<string> Ignored) Claim(
        string text,
        IEnumerable<(string Name, Func<string, bool> Takes)> hooks
    )
    {
        var claims = hooks.Where(hook => hook.Takes(text)).ToList();
        var ignored = claims.Where(hook => TakesAnything(hook.Takes)).Select(hook => hook.Name);
        var names = ignored.ToList();
        return (names.Count < claims.Count, names);
    }

    private static bool TakesAnything(Func<string, bool> takes)
    {
        try
        {
            return takes(Probe);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static IEnumerable<(string, Func<string, bool>)> Hooks(ulong sender)
    {
        var utilities = MyAPIUtilities.Static;
        foreach (MessageEnteredDel hook in List(Entered, utilities))
            yield return (
                Name(hook),
                text =>
                {
                    var sendToOthers = true;
                    hook(text, ref sendToOthers);
                    return !sendToOthers;
                }
            );
        foreach (MessageEnteredSenderDel hook in List(EnteredSender, utilities))
            yield return (
                Name(hook),
                text =>
                {
                    var sendToOthers = true;
                    hook(sender, text, ref sendToOthers);
                    return !sendToOthers;
                }
            );
    }

    private static Delegate[] List(FieldInfo field, MyAPIUtilities utilities) =>
        (field.GetValue(utilities) as Delegate)?.GetInvocationList() ?? Array.Empty<Delegate>();

    private static string Name(Delegate hook) =>
        $"{hook.Method.DeclaringType?.FullName}.{hook.Method.Name} in {hook.Method.DeclaringType?.Assembly.GetName().Name}";
}
