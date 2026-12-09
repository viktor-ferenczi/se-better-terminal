using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using HarmonyLib;
using Sandbox.Engine.Utils;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.Gui;
using Sandbox.Game.Screens.Terminal.Controls;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;

namespace ClientPlugin.Patches
{
    // The game clears and re-adds every control of the selected block's properties panel on each
    // PropertiesChanged of that block. A projector raises it after every projection update, so the
    // panel flickers while blocks get built from the projection (SE-2467). When the same controls
    // would come back, the rebuild is skipped; UpdateBlockControls still refreshes their values.
    [HarmonyPatch(typeof(MyGuiControlGenericFunctionalBlock))]
    [SuppressMessage("ReSharper", "UnusedMember.Local")]
    public static class MyGuiControlGenericFunctionalBlockPatch
    {
        private static readonly Dictionary<ITerminalControl, int> VisibleCounts = new();

        [HarmonyPrefix]
        [HarmonyPatch("RecreateBlockControls")]
        private static bool RecreateBlockControlsPrefix(
            MyGuiControlGenericFunctionalBlock __instance
        )
        {
            if (__instance.m_recreatingControls || __instance.m_currentControls.Count == 0)
                return true;

            try
            {
                return !ControlsWouldMatch(
                    __instance.m_currentBlocks,
                    __instance.m_currentControls
                );
            }
            finally
            {
                VisibleCounts.Clear();
            }
        }

        // Mirrors the control selection of RecreateBlockControls and AddControls
        private static bool ControlsWouldMatch(
            MyTerminalBlock[] blocks,
            List<ITerminalControl> currentControls
        )
        {
            foreach (var block in blocks)
            {
                Count(block, MyTerminalControls.Static.GetControls(block));
                foreach (var component in block.Components)
                {
                    if (component is IMyTerminalControlsProviderComponent)
                        Count(
                            block,
                            MyTerminalControlFactory
                                .GetControls(component.GetType())
                                .Cast<ITerminalControl>()
                        );
                }
            }

            if (MySession.Static.Settings.ScenarioEditMode && MyFakes.ENABLE_NEW_TRIGGERS)
            {
                foreach (
                    var control in MyTerminalControlFactory.GetControls(typeof(MyTerminalBlock))
                )
                    VisibleCounts[control] = blocks.Length;
            }

            var index = 0;
            foreach (var pair in VisibleCounts)
            {
                if (blocks.Length > 1 && !pair.Key.SupportsMultipleBlocks)
                    continue;
                if (pair.Value != blocks.Length || pair.Key.GetGuiControl() == null)
                    continue;
                if (index >= currentControls.Count || currentControls[index] != pair.Key)
                    return false;
                index++;
            }

            return index == currentControls.Count;
        }

        private static void Count(MyTerminalBlock block, IEnumerable<ITerminalControl> controls)
        {
            foreach (var control in controls)
            {
                if (control == null)
                    continue;
                VisibleCounts.TryGetValue(control, out var count);
                VisibleCounts[control] = count + (control.IsVisible(block) ? 1 : 0);
            }
        }
    }
}
