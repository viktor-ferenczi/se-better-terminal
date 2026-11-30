using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Xml.Serialization;
using ClientPlugin.Comms;
using ClientPlugin.Logic;
using ClientPlugin.Settings;
using ClientPlugin.Settings.Elements;

namespace ClientPlugin
{
    public class Config : INotifyPropertyChanged
    {
        #region Options

        private bool enableEnhancedContracts = true;
        private string defaultSearchText = "";
        private bool enableGroupRenaming = true;
        private bool enableBlockFilter = true;
        private bool enableExtendedTooltips = true;
        private bool enableContextMenu = true;
        private bool contextMenuShowInventory = true;
        private bool contextMenuShowTerminal = true;
        private bool contextMenuShowOnOff = true;
        private bool contextMenuShowHud = true;
        private bool contextMenuShowActions = true;
        private bool contextMenuShowToggles = true;
        private DoubleClickAction doubleClickAction = DoubleClickAction.None;
        private bool enableShipOrganizer = true;
        private bool organizerPrefixShipName = true;
        private bool? legacyEnableEnhancedComms;
        private bool? enableTerminalComms;
        private bool? enableSideChat;
        private bool sideChatReplyToLatest;
        private int sideChatBackgroundOpacity = 10;

        #endregion

        #region User interface

        public readonly string Title = "Better Terminal";

        [Separator("Contracts")]
        [Checkbox(
            label: "Enable enhanced Contracts",
            description: "Enable the enhanced Contracts screen"
        )]
        public bool EnableEnhancedContracts
        {
            get => enableEnhancedContracts;
            set => SetField(ref enableEnhancedContracts, value);
        }

        [Separator("Search")]
        [Textbox(description: "Enter this search text by default every time I open the Terminal")]
        public string DefaultSearchText
        {
            get => defaultSearchText;
            set => SetField(ref defaultSearchText, value);
        }

        [Separator("Comms")]
        [Checkbox(
            label: "Enhanced Terminal Comms",
            description: "Uncheck to restore the stock Comms tab in the Terminal"
        )]
        public bool EnableTerminalComms
        {
            get => enableTerminalComms ?? legacyEnableEnhancedComms ?? true;
            set => SetField(ref enableTerminalComms, value);
        }

        [Checkbox(label: "Side Chat", description: "Uncheck to restore the stock HUD chat")]
        public bool EnableSideChat
        {
            get => enableSideChat ?? legacyEnableEnhancedComms ?? true;
            set => SetField(ref enableSideChat, value);
        }

        [Checkbox(
            label: "Side Chat opens latest sender",
            description: "Open a private reply to the latest available sender when using Chat Screen"
        )]
        public bool SideChatReplyToLatest
        {
            get => sideChatReplyToLatest;
            set => SetField(ref sideChatReplyToLatest, value);
        }

        [Slider(
            0,
            100,
            type: SliderAttribute.SliderType.Integer,
            label: "Side Chat background (%)",
            description: "Opacity of the Side Chat HUD background"
        )]
        public int SideChatBackgroundOpacity
        {
            get => sideChatBackgroundOpacity;
            set => SetField(ref sideChatBackgroundOpacity, Math.Clamp(value, 0, 100));
        }

        // Read the old shared switch as a fallback for either missing setting.
        [XmlElement("EnableEnhancedComms")]
        public bool LegacyEnableEnhancedComms
        {
            get => legacyEnableEnhancedComms ?? true;
            set => legacyEnableEnhancedComms = value;
        }

        public bool ShouldSerializeLegacyEnableEnhancedComms() => false;

        [XmlIgnore]
        [Checkbox(
            description: "Look at a nearby player and use the game's Interact binding to open their conversation"
        )]
        public bool OpenDirectMessagesWithInteract
        {
            get => CommsFeature.State?.Options.DirectMessageWithInteract ?? true;
            set
            {
                var state = CommsFeature.State;
                if (state == null || state.Options.DirectMessageWithInteract == value)
                    return;
                state.Options.DirectMessageWithInteract = value;
                if (!state.SaveOptions())
                    state.Options.DirectMessageWithInteract = !value;
                OnPropertyChanged(nameof(OpenDirectMessagesWithInteract));
            }
        }

        [Separator("Control Panel")]
        [Checkbox(description: "Allow renaming groups")]
        public bool EnableGroupRenaming
        {
            get => enableGroupRenaming;
            set => SetField(ref enableGroupRenaming, value);
        }

        [Checkbox(description: "Allow block filtering and showing default names")]
        public bool EnableBlockFilter
        {
            get => enableBlockFilter;
            set => SetField(ref enableBlockFilter, value);
        }

        [Checkbox(description: "Show extended tooltips over blocks")]
        public bool EnableExtendedTooltips
        {
            get => enableExtendedTooltips;
            set => SetField(ref enableExtendedTooltips, value);
        }

        [Separator("Context Menu")]
        [Checkbox(description: "Enable right-click context menu on blocks")]
        public bool EnableContextMenu
        {
            get => enableContextMenu;
            set => SetField(ref enableContextMenu, value);
        }

        [Checkbox(description: "Context menu: Show inventory options")]
        public bool ContextMenuShowInventory
        {
            get => contextMenuShowInventory;
            set => SetField(ref contextMenuShowInventory, value);
        }

        [Checkbox(description: "Context menu: Show terminal visibility toggle")]
        public bool ContextMenuShowTerminal
        {
            get => contextMenuShowTerminal;
            set => SetField(ref contextMenuShowTerminal, value);
        }

        [Checkbox(description: "Context menu: Show ON/OFF toggle")]
        public bool ContextMenuShowOnOff
        {
            get => contextMenuShowOnOff;
            set => SetField(ref contextMenuShowOnOff, value);
        }

        [Checkbox(description: "Context menu: Show HUD visibility toggle")]
        public bool ContextMenuShowHud
        {
            get => contextMenuShowHud;
            set => SetField(ref contextMenuShowHud, value);
        }

        [Checkbox(description: "Context menu: Show block actions")]
        public bool ContextMenuShowActions
        {
            get => contextMenuShowActions;
            set => SetField(ref contextMenuShowActions, value);
        }

        [Checkbox(description: "Context menu: Show block toggles")]
        public bool ContextMenuShowToggles
        {
            get => contextMenuShowToggles;
            set => SetField(ref contextMenuShowToggles, value);
        }

        [Separator("Double Click")]
        [Dropdown(description: "Double-click action")]
        public DoubleClickAction DoubleClickAction
        {
            get => doubleClickAction;
            set => SetField(ref doubleClickAction, value);
        }

        [Separator("Ship Organizer")]
        [Checkbox(
            description: "Enable organizing ships from the block context menu and by the /bt chat command"
        )]
        public bool EnableShipOrganizer
        {
            get => enableShipOrganizer;
            set => SetField(ref enableShipOrganizer, value);
        }

        [Checkbox(description: "Start the block and group names with the name of the ship")]
        public bool OrganizerPrefixShipName
        {
            get => organizerPrefixShipName;
            set => SetField(ref organizerPrefixShipName, value);
        }

        #endregion

        #region Property change notification boilerplate

        public static readonly Config Default = new Config();
        public static readonly Config Current = ConfigStorage.Load();

        public event PropertyChangedEventHandler PropertyChanged;

        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private bool SetField<T>(
            ref T field,
            T value,
            [CallerMemberName] string propertyName = null
        )
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
                return false;
            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }

        #endregion
    }
}
