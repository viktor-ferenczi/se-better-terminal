using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Sandbox.Game.Gui;
using Sandbox.Game.GUI.HudViewers;
using Sandbox.Game.World;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.Plugins;
using VRage.Utils;
using VRageMath;

namespace ChatProbe;

// Test hook of chat_rig.py (SE-2259). It reads what the chat shows, with
// Better Terminal's Side Chat or with the stock chat when Better Terminal is
// not loaded. The rig writes a command into CHATPROBE_DIR/cmd, the probe
// appends "<command> <value>" to CHATPROBE_DIR/out.
//
// setup             Shortens the HUD chat's fade-out time to 3 s and puts the
//                   player into a faction of their own (waits for the server).
// show AUTHOR|TEXT  Shows a message on the HUD only, as a mod does with
//                   MyAPIGateway.Utilities.ShowMessage.
// scripted AUTHOR|TEXT
//                   Takes a scripted chat message as if the server sent it, the
//                   way Torch and Discord bridges relay other players' chat.
// option NAME=BOOL  Sets a Better Terminal Comms option (ChatOptions property).
// settings          Opens Terminal → Comms settings, for a screenshot.
// transcript        The texts of the open chat, oldest first, joined by " ¦ ".
//                   Without an open Side Chat: the stock HUD chat's messages.
// draft             The text in the open chat input.
// chatentry         MyAPIGateway.Gui.ChatEntryVisible, which mods read.
// fade              The alpha of the passive HUD transcript (1 = visible).
// screen            The focused screen.
// direct ID|NAME    Selects Side Chat's whisper conversation with identity ID,
//                   which needs no player online.
// global            Selects Side Chat's Global tab.
// rowfit            How far the open Side Chat's message texts reach below (+) or
//                   end above (-) their rows, in pixels, the largest difference:
//                   "<rows> rows, worst <px> px: <text>" (DIS-0145).
// window [on|off]   The Side Chat window style, as "<on|off> <opacity>%".
//                   With on or off, sets and saves it.
// shadow            Whether the open or passive Side Chat rows use text shadows:
//                   "True", "False", "mixed" or "0 rows".
// bounds [reset]    The open Side Chat bounds as "left top width height".
//                   With reset, restores the default bounds and saves them.
// bounds L T W H    Sets and saves the bounds for the next opening.
// scroll            The Side Chat history scroll position and maximum.
//
// From setup on, "!probe" sent from any chat is a mod command: the probe
// takes it in MessageEntered and answers "probe answer" on the HUD.
public class Probe : IPlugin
{
    private const BindingFlags All =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private string dir;
    private string command;
    private int frame;

    public void Init(object gameInstance) =>
        dir = Environment.GetEnvironmentVariable("CHATPROBE_DIR");

    public void Dispose() { }

    public void Update()
    {
        if (dir == null || MySession.Static?.LocalCharacter == null)
            return;

        if (command == null)
        {
            var cmd = Path.Combine(dir, "cmd");
            if (!File.Exists(cmd))
                return;
            command = File.ReadAllText(cmd).Trim();
            File.Delete(cmd);
            frame = 0;
        }

        string result;
        try
        {
            result = Step(++frame);
            if (result == null)
                return;
        }
        catch (Exception e)
        {
            result = $"ERROR {e.GetType().Name}: {e.Message}";
        }

        var name = command.Split(' ')[0];
        File.AppendAllText(Path.Combine(dir, "out"), $"{name} {result}\n");
        MyLog.Default.WriteLine($"ChatProbe: {name} {result}");
        command = null;
    }

    private string Step(int frame)
    {
        var name = command.Split(' ')[0];
        var argument = command.Length > name.Length ? command.Substring(name.Length + 1) : "";
        switch (name)
        {
            case "setup":
                return Setup(frame);
            case "show":
                var parts = argument.Split(new[] { '|' }, 2);
                MyAPIGateway.Utilities.ShowMessage(parts[0], parts[1]);
                return "done";
            case "scripted":
                var line = argument.Split(new[] { '|' }, 2);
                MyHud.Chat.multiplayer_ScriptedChatMessageReceived(
                    line[1],
                    line[0],
                    "White",
                    Color.White
                );
                return "done";
            case "option":
                var setting = argument.Split(new[] { '=' }, 2);
                var state = BetterTerminal("ClientPlugin.Comms.CommsFeature")
                    .GetProperty("State", All)
                    .GetValue(null);
                var options = state.GetType().GetProperty("Options", All).GetValue(state);
                var property = options.GetType().GetProperty(setting[0]);
                if (property == null)
                    return "no option " + setting[0];
                property.SetValue(options, bool.Parse(setting[1]));
                return "done";
            case "settings":
                return Settings(frame);
            case "transcript":
                return string.Join(" ¦ ", Transcript());
            case "draft":
                return Draft() ?? "(no input)";
            case "chatentry":
                return MyAPIGateway.Gui.ChatEntryVisible.ToString();
            case "fade":
                return Fade();
            case "screen":
                return MyScreenManager.GetScreenWithFocus()?.GetFriendlyName() ?? "(none)";
            case "direct":
                var peer = argument.Split(new[] { '|' }, 2);
                SideChatSession()
                    .GetType()
                    .GetMethod("SelectDirect", All)
                    .Invoke(SideChatSession(), new object[] { long.Parse(peer[0]), peer[1] });
                return "done";
            case "rowfit":
                return RowFit();
            case "window":
                return Window(argument);
            case "shadow":
                return Shadow();
            case "bounds":
                return Bounds(argument);
            case "scroll":
                return Scroll();
            case "global":
                var select = SideChatSession().GetType().GetMethod("Select", All);
                var audience = Enum.Parse(select.GetParameters()[0].ParameterType, "Global");
                select.Invoke(SideChatSession(), new[] { audience, (object)0L });
                return "done";
        }
        return "unknown command";
    }

    private static bool hooked;

    private static void Entered(string text, ref bool sendToOthers)
    {
        if (text != "!probe")
            return;
        sendToOthers = false;
        MyAPIGateway.Utilities.ShowMessage("Probe", "probe answer");
    }

    private static object SideChatSession()
    {
        var state = BetterTerminal("ClientPlugin.Comms.CommsFeature")
            .GetProperty("State", All)
            .GetValue(null);
        return state.GetType().GetProperty("SideChat", All).GetValue(state);
    }

    private static string Setup(int frame)
    {
        if (!hooked)
        {
            MyAPIGateway.Utilities.MessageEntered += Entered;
            hooked = true;
        }
        MyHudControlChat.FADE_OUT_TIME = 3000f;
        var factions = MyAPIGateway.Session.Factions;
        var player = MyAPIGateway.Session.Player.IdentityId;
        if (factions.TryGetPlayerFaction(player) is { } faction)
            return "faction " + faction.FactionId;
        if (frame == 1)
            factions.CreateFaction(player, "TST", "Chat Test", "", "");
        return frame > 600 ? "FAIL no faction after 10 s" : null;
    }

    private static string Settings(int frame)
    {
        if (frame == 1)
        {
            var character = MySession.Static.LocalCharacter;
            MyGuiScreenTerminal.Show(MyTerminalPageEnum.Comms, character, character);
            return null;
        }
        if (frame < 30)
            return null;
        if (MyGuiScreenGamePlay.ActiveGameplayScreen is not MyGuiScreenTerminal terminal)
            return "no terminal";
        var pages = BetterTerminal("ClientPlugin.Comms.CommsFeature+TerminalPage")
            .GetField("Pages", All)
            .GetValue(null);
        var arguments = new object[] { terminal, null };
        pages.GetType().GetMethod("TryGetValue").Invoke(pages, arguments);
        if (arguments[1] == null)
            return "no Comms page";
        arguments[1].GetType().GetMethod("OpenSettings", All).Invoke(arguments[1], null);
        return "done";
    }

    private static Type BetterTerminal(string name) =>
        AppDomain
            .CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(name, false))
            .FirstOrDefault(type => type != null);

    private static object SideChat()
    {
        var type = BetterTerminal("ClientPlugin.Comms.SideChatScreen");
        return type == null
            ? null
            : MyScreenManager.Screens.LastOrDefault(screen => type.IsInstanceOfType(screen));
    }

    private static object PassiveSideChat()
    {
        var feature = BetterTerminal("ClientPlugin.Comms.CommsFeature");
        return feature?.GetField("passiveSideChat", All)?.GetValue(null);
    }

    private static string Window(string argument)
    {
        var config = BetterTerminal("ClientPlugin.Config");
        if (config == null)
            return "(no Better Terminal)";
        var current = config.GetField("Current", All).GetValue(null);
        var style = config.GetProperty("SideChatWindow", All);
        var opacity = config.GetProperty("SideChatWindowOpacity", All);
        if (argument == "on" || argument == "off")
        {
            style.SetValue(current, argument == "on");
            var storage = BetterTerminal("ClientPlugin.Settings.ConfigStorage");
            storage?.GetMethod("Save", All)?.Invoke(null, new[] { current });
        }
        var state = (bool)style.GetValue(current) ? "on" : "off";
        return $"{state} {opacity.GetValue(current)}%";
    }

    private static string Bounds(string argument)
    {
        var side = SideChat();
        if (side == null)
            return "(no Side Chat)";
        if (argument.Length == 0)
        {
            var size = (Vector2)side.GetType().GetProperty("Size", All).GetValue(side);
            var topLeft = (Vector2)
                side.GetType().GetMethod("GetPositionAbsoluteTopLeft", All).Invoke(side, null);
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} {1} {2} {3}",
                topLeft.X,
                topLeft.Y,
                size.X,
                size.Y
            );
        }

        var config = BetterTerminal("ClientPlugin.Config");
        if (config == null)
            return "(no Better Terminal)";
        var current = config.GetField("Current", All).GetValue(null);
        if (argument == "reset")
        {
            config.GetProperty("SideChatLeft").SetValue(current, -1f);
            config.GetProperty("SideChatTop").SetValue(current, -1f);
            config.GetProperty("SideChatWidth").SetValue(current, 0f);
            config.GetProperty("SideChatHeight").SetValue(current, 0f);
        }
        else
        {
            var parts = argument.Split(' ');
            if (parts.Length != 4)
                return "usage: bounds [reset|left top width height]";
            config
                .GetProperty("SideChatLeft")
                .SetValue(current, float.Parse(parts[0], CultureInfo.InvariantCulture));
            config
                .GetProperty("SideChatTop")
                .SetValue(current, float.Parse(parts[1], CultureInfo.InvariantCulture));
            config
                .GetProperty("SideChatWidth")
                .SetValue(current, float.Parse(parts[2], CultureInfo.InvariantCulture));
            config
                .GetProperty("SideChatHeight")
                .SetValue(current, float.Parse(parts[3], CultureInfo.InvariantCulture));
        }

        var storage = BetterTerminal("ClientPlugin.Settings.ConfigStorage");
        storage?.GetMethod("Save", All)?.Invoke(null, new[] { current });
        return "done";
    }

    private static string Scroll()
    {
        var side = SideChat();
        if (side == null)
            return "(no Side Chat)";
        var scroll = side.GetType().GetField("scroll", All)?.GetValue(side);
        if (scroll == null)
            return "(no scroll)";
        var position = scroll.GetType().GetProperty("ScrollbarVPosition", All).GetValue(scroll);
        var size = (Vector2)scroll.GetType().GetProperty("Size", All).GetValue(scroll);
        var content = scroll.GetType().GetProperty("ScrolledControl", All).GetValue(scroll);
        var contentSize = (Vector2)content.GetType().GetProperty("Size", All).GetValue(content);
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0} {1} {2}",
            position,
            Math.Max(0f, contentSize.Y - size.Y),
            size.Y
        );
    }

    private static string Shadow()
    {
        var side = SideChat() ?? PassiveSideChat();
        if (side == null)
            return "(no Side Chat)";
        var transcript = Descendants(side)
            .FirstOrDefault(control => control.Name == "BetterSideChatTranscript");
        var rows = Descendants(transcript)
            .OfType<MyGuiControlMultilineText>()
            .Where(control => control.GetType().GetProperty("Entry", All) != null)
            .ToList();
        if (rows.Count == 0)
            return "0 rows";
        var label = typeof(MyGuiControlMultilineText).GetField("m_label", All);
        var values = rows
            .Select(control =>
            {
                var rich = label.GetValue(control);
                return (bool)rich.GetType().GetProperty("ShowTextShadow", All).GetValue(rich);
            })
            .Distinct()
            .ToList();
        return values.Count == 1 ? values[0].ToString() : "mixed";
    }

    private static IEnumerable<string> Transcript()
    {
        var side = SideChat();
        if (side == null)
            return MyHud.Chat.Messages.Select(message => message.Message).ToList();
        var controls = Descendants(side).ToList();
        var transcript = controls.FirstOrDefault(control =>
            control.Name == "BetterSideChatTranscript"
        );
        return Descendants(transcript)
            .Select(control => control.GetType().GetProperty("Entry", All)?.GetValue(control))
            .Where(entry => entry != null)
            .Select(entry => (string)entry.GetType().GetProperty("Text").GetValue(entry))
            .ToList();
    }

    // A row draws its text clipped to its own size: text taller than the row is cut off.
    private static string RowFit()
    {
        var side = SideChat();
        if (side == null)
            return "(no Side Chat)";
        var transcript = Descendants(side)
            .FirstOrDefault(control => control.Name == "BetterSideChatTranscript");
        var label = typeof(MyGuiControlMultilineText).GetField("m_label", All);
        var rows = Descendants(transcript)
            .OfType<MyGuiControlMultilineText>()
            .Where(control => control.GetType().GetProperty("Entry", All) != null)
            .Select(control =>
                (
                    Text: control.Text.ToString(),
                    Overflow: ((MyRichLabel)label.GetValue(control)).Size.Y - control.Size.Y
                )
            )
            .ToList();
        if (rows.Count == 0)
            return "0 rows";
        var worst = rows.OrderByDescending(row => Math.Abs(row.Overflow)).First();
        var pixels = MyGuiManager
            .GetScreenSizeFromNormalizedSize(new VRageMath.Vector2(0, worst.Overflow))
            .Y;
        return $"{rows.Count} rows, worst {pixels:0.0} px: {worst.Text}";
    }

    private static string Draft()
    {
        var side = SideChat();
        if (side != null)
            return Descendants(side)
                .OfType<MyGuiControlMultilineText>()
                .FirstOrDefault(control => control.Name == "BetterSideChatDraft")
                ?.Text.ToString();
        var chat = typeof(MyHudChat).Assembly.GetType("Sandbox.Game.Gui.MyGuiScreenChat");
        var stock = chat.GetField("Static", All).GetValue(null);
        return stock == null
            ? null
            : ((MyGuiControlTextbox)chat.GetProperty("ChatTextbox", All).GetValue(stock)).Text;
    }

    private static string Fade()
    {
        var feature = BetterTerminal("ClientPlugin.Comms.CommsFeature");
        if (feature == null)
            return typeof(MyHudControlChat)
                .GetField("m_fadeOut", All)
                .GetValue(MyHud.Chat.ChatControl)
                .ToString();
        var passive = feature.GetField("passiveSideChat", All).GetValue(null);
        if (passive == null)
            return "(no passive Side Chat)";
        var fade = passive.GetType().GetField("fade", All);
        return fade == null ? "(Side Chat does not fade)" : fade.GetValue(passive).ToString();
    }

    // A control can be reachable through more than one member: each one once, in order.
    private static List<MyGuiControlBase> Descendants(object root)
    {
        var ordered = new List<MyGuiControlBase>();
        if (root != null)
            Collect(root, new HashSet<MyGuiControlBase>(), ordered);
        return ordered;
    }

    private static void Collect(
        object parent,
        HashSet<MyGuiControlBase> seen,
        List<MyGuiControlBase> ordered
    )
    {
        foreach (var child in Children(parent).ToList())
            if (seen.Add(child))
            {
                ordered.Add(child);
                Collect(child, seen, ordered);
            }
    }

    private static IEnumerable<MyGuiControlBase> Children(object parent)
    {
        foreach (var member in new[] { "Controls", "Elements" })
            if (parent.GetType().GetProperty(member, All)?.GetValue(parent) is IEnumerable items)
                foreach (var item in items)
                    if (item is MyGuiControlBase control)
                        yield return control;
        if (
            parent.GetType().GetProperty("ScrolledControl", All)?.GetValue(parent)
            is MyGuiControlBase scrolled
        )
            yield return scrolled;
    }
}
