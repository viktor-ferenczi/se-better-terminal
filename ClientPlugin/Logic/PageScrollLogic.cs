using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Sandbox.Graphics.GUI;
using VRage.Input;
using VRage.Utils;

namespace ClientPlugin.Logic
{
    // Page Up and Page Down scroll the list, table, text or panel under the mouse
    // by one page, the same control the mouse wheel scrolls (DIS-0134). That
    // includes the block properties of the Control Panel and the inventory
    // panes, which are MyGuiControlLists.
    public static class PageScrollLogic
    {
        private static readonly AccessTools.FieldRef<
            MyGuiControlScrollablePanel,
            MyVScrollbar
        > PanelScrollbar = AccessTools.FieldRefAccess<MyGuiControlScrollablePanel, MyVScrollbar>(
            "m_scrollbarV"
        );

        public static void HandleInput(MyGuiScreenBase screen)
        {
            var up = MyInput.Static.IsNewKeyPressed(MyKeys.PageUp);
            if (!up && !MyInput.Static.IsNewKeyPressed(MyKeys.PageDown))
                return;

            var scrollbar = FindScrollbarUnderMouse(screen.Controls);
            if (scrollbar == null)
                return;

            if (up)
                scrollbar.PageUp();
            else
                scrollbar.PageDown();
        }

        // The scrollbar of the innermost visible control under the mouse that can scroll
        public static MyScrollbar FindScrollbarUnderMouse(IEnumerable<MyGuiControlBase> controls)
        {
            foreach (var control in controls)
            {
                // The Terminal's tab control is hidden while its selected page is
                // shown; the pages' own visibility tells which one is open
                if (control == null || !(control.Visible || control is MyGuiControlTabControl))
                    continue;

                var inner = FindScrollbarUnderMouse(Children(control));
                if (inner != null)
                    return inner;

                var scrollbar = ScrollbarOf(control);
                if (
                    scrollbar != null
                    && scrollbar.Visible
                    && scrollbar.MaxSize > scrollbar.PageSize
                    && MyGuiControlBase.CheckMouseOver(
                        control.Size,
                        control.GetPositionAbsoluteCenter(),
                        MyGuiDrawAlignEnum.HORISONTAL_CENTER_AND_VERTICAL_CENTER
                    )
                )
                    return scrollbar;
            }

            return null;
        }

        private static IEnumerable<MyGuiControlBase> Children(MyGuiControlBase control)
        {
            var elements = control.Elements ?? Enumerable.Empty<MyGuiControlBase>();
            return control is IMyGuiControlsParent parent && parent.Controls != null
                ? parent.Controls.Concat(elements)
                : elements;
        }

        private static MyScrollbar ScrollbarOf(MyGuiControlBase control)
        {
            switch (control)
            {
                case MyGuiControlListbox listbox:
                    return listbox.ScrollBar;
                case MyGuiControlTable table:
                    return table.ScrollBar;
                case MyGuiControlMultilineText text:
                    return text.ScrollbarV;
                case MyGuiControlScrollablePanel panel:
                    return PanelScrollbar(panel);
                case MyGuiControlList list:
                    return list.GetScrollBar();
                default:
                    return null;
            }
        }
    }
}
