using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.Gui;
using Sandbox.Game.World;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Game.ModAPI;
using VRage.Input;
using VRage.Plugins;
using VRage.Utils;

namespace CrashProbe;

// Test hook of crash_rig.py (SE-2176). It replays the three Better Terminal
// crashes reported in DIS-0117 and DIS-0118 inside a running game. The rig
// writes a scenario name into CRASHPROBE_DIR/cmd, the probe runs it over a few
// frames and appends "<scenario> PASS|FAIL <detail>" to CRASHPROBE_DIR/out.
//
// comms      Comms roster: a click below the last row, which the game reports
//            as ItemSelected with RowIndex == RowsCount.
// inventory  Block context menu "Open Inventory" while the inventory
//            controller's right type group holds fewer than its two buttons.
// leak       A block that left the grid while the terminal was open stays
//            subscribed to the closed Control Panel. Toggling its
//            ShowInTerminal afterwards, as /bt organize does, runs the closed
//            panel's block search on the next frame. That one is not caught:
//            when it throws, the game crashes like it did for the reporter.
// search     The block search of an open Control Panel still filters the list.
// shipmode   DIS-0133: the game reinitializes the Control Panel without an
//            original block, as it does for a rotor head after the grid's
//            terminal system changed, then the player picks "This ship or
//            station only" and "This subgrid only" in the mode selector.
// pageopen   DIS-0134: opens the Control Panel with the block list and the
//            block properties each longer than two pages, both scrolled to the
//            top, for the rig to press Page Up and Page Down over them.
//            pagecheck reports both scroll positions, close closes the terminal.
public class Probe : IPlugin
{
    private const int Settle = 30;

    private string dir;
    private string scenario;
    private int frame;
    private string result;
    private MyTerminalBlock block;
    private bool shownInTerminal;

    public void Init(object gameInstance) =>
        dir = Environment.GetEnvironmentVariable("CRASHPROBE_DIR");

    public void Dispose() { }

    public void Update()
    {
        if (dir == null || MySession.Static?.LocalCharacter == null)
            return;

        if (scenario == null)
        {
            var cmd = Path.Combine(dir, "cmd");
            if (!File.Exists(cmd))
                return;
            scenario = File.ReadAllText(cmd).Trim();
            File.Delete(cmd);
            frame = 0;
            result = null;
            MyLog.Default.WriteLine($"CrashProbe: {scenario} starts");
        }

        try
        {
            if (!Step())
                return;
        }
        catch (Exception e)
        {
            result = $"ERROR {e.GetType().Name}: {e.Message}";
        }

        File.AppendAllText(Path.Combine(dir, "out"), $"{scenario} {result}\n");
        MyLog.Default.WriteLine($"CrashProbe: {scenario} {result}");
        scenario = null;
    }

    // One frame of the current scenario; true when it is finished
    private bool Step()
    {
        var at = frame++;
        switch (scenario)
        {
            case "comms":
                if (at == 0)
                    Open(MyTerminalPageEnum.Comms);
                else if (at == Settle)
                {
                    var table = Find<MyGuiControlTable>(Terminal, "BetterChatPlayers");
                    if (table == null)
                        return Finish("ERROR no Comms player table (is Enhanced Comms on?)");
                    var args = new MyGuiControlTable.EventArgs
                    {
                        RowIndex = table.RowsCount,
                        MouseButton = MyMouseButtonsEnum.Left,
                    };
                    result = Caught(() =>
                        AccessTools
                            .Method(typeof(MyGuiControlTable), "RaiseItemSelected")
                            .Invoke(table, new object[] { table, args })
                    );
                    MyGuiScreenTerminal.Hide();
                }
                return at >= 2 * Settle;

            case "inventory":
                if (at == 0)
                    Open(MyTerminalPageEnum.ControlPanel, cargo: true);
                else if (at == Settle)
                {
                    var controller = Traverse.Create(Terminal).Field("m_controllerInventory");
                    var group = controller
                        .Field("m_rightTypeGroup")
                        .GetValue<MyGuiControlRadioButtonGroup>();
                    var grid = controller
                        .Field("m_rightGridButton")
                        .GetValue<MyGuiControlRadioButton>();
                    group.Remove(grid);
                    result = Caught(() =>
                        AccessTools
                            .Method("ClientPlugin.Logic.ContextMenuLogic:OpenInventory")
                            .Invoke(null, new object[] { block })
                    );
                    group.Add(grid);
                    MyGuiScreenTerminal.Hide();
                }
                return at >= 2 * Settle;

            case "leak":
                if (at == 0)
                    Open(MyTerminalPageEnum.ControlPanel);
                else if (at == Settle)
                {
                    // What the game does to a block that leaves the grid's terminal
                    // system, for example when a docked ship undocks
                    var panel = Traverse
                        .Create(Terminal)
                        .Field("m_controllerControlPanel")
                        .GetValue();
                    AccessTools
                        .Method(panel.GetType(), "TerminalSystem_BlockRemoved")
                        .Invoke(panel, new object[] { block });
                    MyGuiScreenTerminal.Hide();
                }
                else if (at == 2 * Settle)
                {
                    if (Terminal != null)
                        return Finish("ERROR the terminal did not close");
                    shownInTerminal = block.ShowInTerminal;
                    block.ShowInTerminal = !shownInTerminal;
                }
                else if (at == 2 * Settle + 2)
                    block.ShowInTerminal = shownInTerminal;
                else if (at == 3 * Settle)
                    return Finish("PASS the closed panel's block search did not throw");
                return false;

            case "search":
                if (at == 0)
                    Open(MyTerminalPageEnum.ControlPanel);
                else if (at == Settle)
                {
                    var panel = Traverse
                        .Create(Terminal)
                        .Field("m_controllerControlPanel")
                        .GetValue();
                    var search = AccessTools.Method(
                        panel.GetType(),
                        "blockSearch_TextChanged",
                        new[] { typeof(string), typeof(bool) }
                    );
                    var list = Traverse
                        .Create(panel)
                        .Field("m_blockListbox")
                        .GetValue<MyGuiControlListbox>();
                    int Shown() =>
                        list.Items.Count(item => item.Visible && item.UserData is MyTerminalBlock);
                    search.Invoke(panel, new object[] { "", true });
                    var all = Shown();
                    search.Invoke(panel, new object[] { block.CustomName.ToString(), true });
                    var named = Shown();
                    search.Invoke(panel, new object[] { "no-such-block-2176", true });
                    var none = Shown();
                    search.Invoke(panel, new object[] { "", true });
                    result =
                        all > 0 && named > 0 && none == 0
                            ? $"PASS shown: all {all}, by name {named}, no match {none}"
                            : $"FAIL shown: all {all}, by name {named}, no match {none}";
                    MyGuiScreenTerminal.Hide();
                }
                return at >= 2 * Settle;

            case "shipmode":
                if (at == 0)
                    Open(MyTerminalPageEnum.ControlPanel);
                else if (at == Settle)
                {
                    // What MyGuiScreenTerminal.Update does when the interacted
                    // entity's terminal system changes and it is no terminal block
                    var terminal = Terminal;
                    var panel = Traverse
                        .Create(terminal)
                        .Field("m_controllerControlPanel")
                        .GetValue();
                    var page = Traverse
                        .Create(terminal)
                        .Field("m_terminalTabs")
                        .GetValue<MyGuiControlTabControl>()
                        .Controls.GetControlByName("PageControlPanel");
                    var colorHelper = Traverse.Create(terminal).Field("m_colorHelper").GetValue();
                    AccessTools.Method(panel.GetType(), "Close").Invoke(panel, null);
                    AccessTools
                        .Method(panel.GetType(), "Init")
                        .Invoke(
                            panel,
                            new object[]
                            {
                                page,
                                MySession.Static.LocalHumanPlayer,
                                block.CubeGrid,
                                null,
                                colorHelper,
                            }
                        );
                }
                else if (at == 2 * Settle)
                {
                    var modes = Find<MyGuiControlCombobox>(Terminal, "ModeSelector");
                    var list = Find<MyGuiControlListbox>(Terminal, "FunctionalBlockListbox");
                    if (modes == null || list == null)
                        return Finish(
                            "ERROR no mode selector or block list (is the block filter on?)"
                        );
                    int Shown() =>
                        list.Items.Count(item => item.Visible && item.UserData is MyTerminalBlock);
                    var shown = new List<int>();
                    // Keys 1 and 2: "This ship or station only", "This subgrid only"
                    result = Caught(() =>
                    {
                        foreach (var key in new long[] { 1, 2 })
                        {
                            modes.SelectItemByKey(key);
                            shown.Add(Shown());
                        }
                    });
                    Caught(() => modes.SelectItemByKey(0));
                    if (result.StartsWith("PASS"))
                        result = shown.All(n => n > 0)
                            ? $"PASS shown: ship {shown[0]}, subgrid {shown[1]}"
                            : $"FAIL shown: {string.Join(", ", shown)}";
                    MyGuiScreenTerminal.Hide();
                }
                return at >= 3 * Settle;

            case "pageopen":
                if (at == 0)
                    Open(MyTerminalPageEnum.ControlPanel);
                else if (at == Settle)
                {
                    var list = Find<MyGuiControlListbox>(Terminal, "FunctionalBlockListbox");
                    var props = Properties();
                    if (list == null || props == null)
                        return Finish("ERROR no block list or block properties");
                    var rows = list.VisibleRowsCount;
                    for (var i = list.Items.Count(item => item.Visible); i < 3 * rows + 2; i++)
                        list.Add(
                            new MyGuiControlListbox.Item(
                                new System.Text.StringBuilder($"Filler {i}")
                            )
                        );
                    list.FirstVisibleRow = 0;
                    // Remote hovers controls by name; the game leaves this one "ControlList"
                    props.Name = "PageProbeProperties";
                    var bar = props.GetScrollBar();
                    for (var i = 0; bar.MaxSize < 3 * bar.PageSize && i < 200; i++)
                        props.Controls.Add(new MyGuiControlLabel(text: $"Filler {i}"));
                    bar.Value = 0;
                    return Finish(
                        FormattableString.Invariant(
                            $"READY list page {list.ScrollBar.PageSize} props page {bar.PageSize}"
                        )
                    );
                }
                return false;

            case "pagecheck":
            {
                var list = Find<MyGuiControlListbox>(Terminal, "FunctionalBlockListbox");
                var props = Properties();
                if (list == null || props == null)
                    return Finish("ERROR no block list or block properties");
                return Finish(
                    FormattableString.Invariant(
                        $"cursor {MyGuiManager.MouseCursorPosition} list {list.ScrollBar.Value} props {props.GetScrollBar().Value}"
                    )
                );
            }

            case "close":
                if (at == 0)
                    MyGuiScreenTerminal.Hide();
                return at >= Settle;

            default:
                return Finish("ERROR unknown scenario");
        }
    }

    private bool Finish(string text)
    {
        result = text;
        return true;
    }

    private static MyGuiScreenTerminal Terminal =>
        Traverse
            .Create(typeof(MyGuiScreenTerminal))
            .Field("m_instance")
            .GetValue<MyGuiScreenTerminal>();

    // Opens the terminal on the nearest cargo container or, without one, the
    // nearest terminal block, and remembers that block
    private void Open(MyTerminalPageEnum page, bool cargo = false)
    {
        var character = MySession.Static.LocalCharacter;
        var position = character.PositionComp.GetPosition();
        block = MyEntities
            .GetEntities()
            .OfType<MyCubeGrid>()
            .SelectMany(grid => grid.GetFatBlocks<MyTerminalBlock>())
            .Where(b => b.IsFunctional && b.ShowInTerminal)
            .OrderByDescending(b => b is MyCargoContainer)
            .ThenBy(b => (b.PositionComp.GetPosition() - position).LengthSquared())
            .FirstOrDefault();
        if (block == null)
            throw new InvalidOperationException("no terminal block in the world");
        if (cargo && !(block is MyCargoContainer))
            throw new InvalidOperationException("no cargo container in the world");
        MyGuiScreenTerminal.Show(page, character, block);
    }

    // The list of the selected block's terminal controls in the Control Panel
    private static MyGuiControlList Properties() =>
        Find<MyGuiControlBase>(Terminal, "BlockProperties")
            ?.Elements.OfType<MyGuiControlList>()
            .FirstOrDefault();

    private static string Caught(Action action)
    {
        try
        {
            action();
            return "PASS no exception";
        }
        catch (Exception e)
        {
            var inner = e.InnerException ?? e;
            // The plugin's frame, which is not the top one when the game's code threw
            var frames = inner.StackTrace?.Split('\n').Select(f => f.Trim()).ToList() ?? new();
            var where =
                frames.FirstOrDefault(f => f.Contains("ClientPlugin.")) ?? frames.FirstOrDefault();
            return $"FAIL {inner.GetType().Name} {where}";
        }
    }

    private static T Find<T>(MyGuiScreenBase screen, string name)
        where T : MyGuiControlBase
    {
        var queue = new Queue<MyGuiControlBase>(screen.Controls);
        while (queue.Count > 0)
        {
            var control = queue.Dequeue();
            if (control is T found && found.Name == name)
                return found;
            var children = control is MyGuiControlParent parent
                ? parent.Controls.Concat(control.Elements)
                : control.Elements;
            foreach (var child in children ?? Enumerable.Empty<MyGuiControlBase>())
                queue.Enqueue(child);
        }
        return null;
    }
}
