using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using HarmonyLib;
using Sandbox.Definitions;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.Gui;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ObjectBuilders;
using VRage.Plugins;
using VRage.Utils;
using VRageMath;

namespace FlashProbe;

// Test hook of flash_rig.py (SE-2467). It counts how often the Control Panel
// rebuilds its middle panel (the selected block's properties) and its block
// list while blocks get built on the grid. The rig writes a command into
// FLASHPROBE_DIR/cmd, the probe runs it over a few frames and appends
// "<command> <result>" to FLASHPROBE_DIR/out.
//
// open ID    Moves the character next to block ID, opens the Control Panel on
//            it and resets the counters.
// stock      Fills the character's inventory with the components of a few
//            blocks, so it can start and weld projected blocks in survival.
// weld GRID STEPS
//            Welds every unfinished terminal block of grid GRID to full in
//            STEPS steps, one step a frame, the way a hand welder raises the
//            integrity bit by bit.
// count      Reports the counters since open, whether the panel shown at
//            open is still the same control, the selected blocks and the
//            number of blocks in the list. The first stacks of each rebuild
//            go into FLASHPROBE_DIR/trace.
// toggle     Shows or hides a probe label among the controls of batteries and
//            raises PropertiesChanged on the selected block. PASS when the
//            properties panel follows, so a real change of the control set
//            still rebuilds the panel.
// close      Closes the terminal.
public class Probe : IPlugin
{
    private const int Settle = 30;

    private static readonly Dictionary<string, int> Counts = new();
    private static readonly List<string> Traces = new();

    private string dir;
    private string command;
    private string[] args;
    private int frame;
    private string result;
    private MyTerminalBlock block;
    private object panelAtOpen;
    private List<MySlimBlock> welding;
    private static IMyTerminalControlLabel label;
    private static bool labelShown;

    public void Init(object gameInstance)
    {
        dir = Environment.GetEnvironmentVariable("FLASHPROBE_DIR");
        if (dir == null)
            return;

        var harmony = new Harmony("FlashProbe");
        var props = AccessTools.TypeByName(
            "Sandbox.Graphics.GUI.MyGuiControlGenericFunctionalBlock"
        );
        Count(
            harmony,
            AccessTools.Constructor(props, new[] { typeof(MyTerminalBlock[]) }),
            nameof(PanelCreated)
        );
        // RecreateBlockControls starts the real rebuild with ClearControlTargets; counting the
        // call itself would also count the calls a prefix skips
        Count(harmony, AccessTools.Method(props, "ClearControlTargets"), nameof(ControlsRebuilt));
        Count(harmony, AccessTools.Method(props, "OnPropertiesChanged"), nameof(PropertiesChanged));
        var panel = AccessTools.TypeByName("Sandbox.Game.Gui.MyTerminalControlPanel");
        Count(harmony, AccessTools.Method(panel, "PopulateBlockList"), nameof(ListReloaded));
        Count(harmony, AccessTools.Method(panel, "Init"), nameof(PanelInit));
    }

    private static void Count(Harmony harmony, System.Reflection.MethodBase method, string postfix)
    {
        if (method == null)
            throw new MissingMethodException($"FlashProbe: no target for {postfix}");
        harmony.Patch(method, postfix: new HarmonyMethod(typeof(Probe), postfix));
    }

    private static void PanelCreated() => Hit("panel");

    private static void ControlsRebuilt() => Hit("controls");

    private static void PropertiesChanged() => Hit("props");

    private static void ListReloaded() => Hit("reload");

    private static void PanelInit() => Hit("init");

    private static void Hit(string what)
    {
        Counts[what] = Counts.GetValueOrDefault(what) + 1;
        if (Traces.Count(t => t.StartsWith(what + " ")) >= (what == "props" ? 8 : 3))
            return;
        var frames = new StackTrace(2, false)
            .GetFrames()
            ?.Select(f => f.GetMethod())
            .Where(m => m != null)
            .Take(14)
            .Select(m => $"{m.DeclaringType?.Name}.{m.Name}");
        Traces.Add($"{what} {string.Join(" < ", frames ?? Enumerable.Empty<string>())}");
    }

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
            args = File.ReadAllText(cmd).Trim().Split(' ');
            File.Delete(cmd);
            command = args[0];
            frame = 0;
            result = null;
            MyLog.Default.WriteLine($"FlashProbe: {string.Join(" ", args)} starts");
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

        File.AppendAllText(Path.Combine(dir, "out"), $"{command} {result}\n");
        MyLog.Default.WriteLine($"FlashProbe: {command} {result}");
        command = null;
    }

    // One frame of the current command; true when it is finished
    private bool Step()
    {
        var at = frame++;
        switch (command)
        {
            case "open":
                if (at == 0)
                {
                    block = (MyTerminalBlock)MyEntities.GetEntityById(long.Parse(args[1]));
                    var character = MySession.Static.LocalCharacter;
                    var up = block.CubeGrid.WorldMatrix.Up;
                    character.PositionComp.SetPosition(block.PositionComp.GetPosition() + 3 * up);
                    character.Physics?.ClearSpeed();
                    MyGuiScreenTerminal.Show(MyTerminalPageEnum.ControlPanel, character, block);
                }
                else if (at == Settle)
                {
                    if (Terminal == null)
                        return Finish("ERROR the terminal did not open");
                    Counts.Clear();
                    Traces.Clear();
                    panelAtOpen = PropertiesPanel;
                    return Finish(
                        panelAtOpen == null ? "ERROR no block properties" : $"READY {Report()}"
                    );
                }
                return false;

            case "stock":
            {
                // stock TYPE/SUBTYPE COUNT: the components of COUNT such blocks
                var definition = MyDefinitionManager.Static.GetCubeBlockDefinition(
                    MyDefinitionId.Parse(args[1])
                );
                var count = int.Parse(args[2]);
                var inventory = MySession.Static.LocalCharacter.GetInventory();
                var needed = definition
                    .Components.GroupBy(c => c.Definition.Id)
                    .ToDictionary(g => g.Key, g => g.Sum(c => c.Count) * count);
                foreach (var (id, amount) in needed)
                    inventory.AddItems(amount, MyObjectBuilderSerializer.CreateNewObject(id));
                var missing = needed
                    .Where(kv => inventory.GetItemAmount(kv.Key) < kv.Value)
                    .Select(kv => kv.Key.SubtypeName)
                    .ToList();
                return Finish(
                    missing.Count == 0
                        ? $"PASS volume {(float)inventory.CurrentVolume * 1000:0} L"
                        : $"FAIL no room for {string.Join(", ", missing)}"
                );
            }

            case "weld":
            {
                var steps = int.Parse(args[2]);
                if (at == 0)
                {
                    var grid = (MyCubeGrid)MyEntities.GetEntityById(long.Parse(args[1]));
                    welding = grid.GetBlocks()
                        .Where(b => b.FatBlock is MyTerminalBlock && !b.IsFullIntegrity)
                        .ToList();
                    if (welding.Count == 0)
                        return Finish("ERROR nothing to weld");
                }
                var inventory = MySession.Static.LocalCharacter.GetInventory();
                var welder = MySession.Static.LocalPlayerId;
                var ratio = Math.Min(1f, (at + 1f) / steps);
                foreach (var slim in welding)
                {
                    slim.MoveItemsToConstructionStockpile(inventory);
                    slim.IncreaseMountLevelToDesiredRatio(ratio, welder);
                }
                if (at + 1 < steps)
                    return false;
                var full = welding.Count(b => b.IsFullIntegrity);
                return Finish(
                    $"{(full == welding.Count ? "PASS" : "FAIL")} welded {full}/{welding.Count} blocks in {steps} steps"
                );
            }

            case "count":
                File.WriteAllLines(Path.Combine(dir, "trace"), Traces);
                return Finish(Report());

            case "toggle":
                if (at == 0)
                {
                    if (label == null)
                    {
                        label = MyAPIGateway.TerminalControls.CreateControl<
                            IMyTerminalControlLabel,
                            IMyBatteryBlock
                        >("FlashProbeLabel");
                        label.Label = MyStringId.GetOrCompute("Flash probe");
                        label.Visible = _ => labelShown;
                        MyAPIGateway.TerminalControls.AddControl<IMyBatteryBlock>(label);
                    }
                    labelShown = !labelShown;
                    block.RaisePropertiesChanged();
                    return false;
                }
                if (at < Settle)
                    return false;
                var listed = Traverse
                    .Create(PropertiesPanel)
                    .Field("m_currentControls")
                    .GetValue<List<ITerminalControl>>()
                    .Contains((ITerminalControl)label);
                return Finish(
                    $"{(listed == labelShown ? "PASS" : "FAIL")} label shown {labelShown} listed {listed}"
                );

            case "close":
                if (at == 0)
                    MyGuiScreenTerminal.Hide();
                return at >= Settle;

            default:
                return Finish("ERROR unknown command");
        }
    }

    private string Report()
    {
        var panel = ControlPanel;
        if (panel == null)
            return "ERROR no Control Panel";
        var list = Traverse.Create(panel).Field("m_blockListbox").GetValue<MyGuiControlListbox>();
        var selected = list
            ?.SelectedItems.Select(item => item.UserData)
            .OfType<MyTerminalBlock>()
            .Select(b => b.EntityId)
            .ToList();
        var blocks = list?.Items.Where(item => item.UserData is MyTerminalBlock).ToList();
        var shown = blocks?.Count(item => item.Visible);
        var order =
            blocks == null
                ? ""
                : string.Join(
                    ",",
                    blocks.Select(item => ((MyTerminalBlock)item.UserData).EntityId)
                );
        return $"panel {Counts.GetValueOrDefault("panel")}"
            + $" controls {Counts.GetValueOrDefault("controls")}"
            + $" props {Counts.GetValueOrDefault("props")}"
            + $" reload {Counts.GetValueOrDefault("reload")}"
            + $" init {Counts.GetValueOrDefault("init")}"
            + $" same_panel {(PropertiesPanel != null && PropertiesPanel == panelAtOpen ? 1 : 0)}"
            + $" selected {string.Join(",", selected ?? new List<long>())}"
            + $" listed {blocks?.Count ?? -1} shown {shown ?? -1}"
            + $" order {order}";
    }

    private static MyGuiScreenTerminal Terminal =>
        Traverse
            .Create(typeof(MyGuiScreenTerminal))
            .Field("m_instance")
            .GetValue<MyGuiScreenTerminal>();

    private static object ControlPanel =>
        Terminal == null
            ? null
            : Traverse.Create(Terminal).Field("m_controllerControlPanel").GetValue();

    private static object PropertiesPanel =>
        ControlPanel == null
            ? null
            : Traverse.Create(ControlPanel).Field("blockControl").GetValue();

    private bool Finish(string text)
    {
        result = text;
        return true;
    }
}
