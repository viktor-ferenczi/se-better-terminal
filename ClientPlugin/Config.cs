using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Xml.Serialization;
using ClientPlugin.Comms;
using ClientPlugin.Logic;
using ClientPlugin.Settings;
using ClientPlugin.Settings.Elements;
using VRageMath;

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
        private bool sideChatWindow;
        private int sideChatWindowOpacity = 65;
        private bool sideChatResize;
        private int sideChatHistory = 192;
        private bool sideChatBorder = true;
        private bool sideChatRounded = true;
        private Color sideChatBackgroundColor = new(16, 26, 32);
        private Color sideChatBorderColor = new(92, 112, 124);
        private Color sideChatScrollbarColor = new(154, 182, 197);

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

        [Separator("Chat")]
        [Checkbox(
            label: "Better Comms",
            description: "Use the enhanced Comms tab in the Terminal."
        )]
        public bool EnableTerminalComms
        {
            get => enableTerminalComms ?? legacyEnableEnhancedComms ?? true;
            set => SetField(ref enableTerminalComms, value);
        }

        [Checkbox(label: "Better Quick Chat", description: "Use the Quick Chat HUD and composer.")]
        public bool EnableSideChat
        {
            get => enableSideChat ?? legacyEnableEnhancedComms ?? true;
            set => SetField(ref enableSideChat, value);
        }

        [Checkbox(
            label: "Quick Reply",
            description: "Open a private reply to the latest available sender."
        )]
        public bool SideChatReplyToLatest
        {
            get => sideChatReplyToLatest;
            set => SetField(ref sideChatReplyToLatest, value);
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
            label: "Quick Whisper",
            description: "Use Interact while looking at a player to open their conversation."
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

        [Separator("Side Chat Appearance")]
        [Checkbox(
            label: "Side Chat window",
            description: "Draw Side Chat on a semi-transparent window instead of using shadowed text."
        )]
        public bool SideChatWindow
        {
            get => sideChatWindow;
            set => SetField(ref sideChatWindow, value);
        }

        [Slider(
            min: 20,
            max: 100,
            step: 5,
            type: SliderAttribute.SliderType.Integer,
            label: "Window opacity (%)",
            description: "Opacity of the Side Chat window in percent. Used when the Side Chat window is on."
        )]
        public int SideChatWindowOpacity
        {
            get => sideChatWindowOpacity;
            set => SetField(ref sideChatWindowOpacity, Math.Max(20, Math.Min(100, value)));
        }

        [Checkbox(
            label: "Enable resizing",
            description: "Show resize handles on the Side Chat window edges."
        )]
        public bool SideChatResize
        {
            get => sideChatResize;
            set => SetField(ref sideChatResize, value);
        }

        [Slider(
            min: 24,
            max: 1000,
            step: 24,
            type: SliderAttribute.SliderType.Integer,
            label: "History messages",
            description: "Number of recent messages shown in Side Chat."
        )]
        public int SideChatHistory
        {
            get => sideChatHistory;
            set => SetField(ref sideChatHistory, Math.Max(24, Math.Min(1000, value)));
        }

        [Checkbox(
            label: "Show window border",
            description: "Draw a border around the Side Chat window."
        )]
        public bool SideChatBorder
        {
            get => sideChatBorder;
            set => SetField(ref sideChatBorder, value);
        }

        [Checkbox(
            label: "Rounded corners",
            description: "Draw the Side Chat window with rounded corners."
        )]
        public bool SideChatRounded
        {
            get => sideChatRounded;
            set => SetField(ref sideChatRounded, value);
        }

        [XmlIgnore]
        [Checkbox(
            label: "Show chat preview",
            description: "Expand the settings and preview the Side Chat window."
        )]
        // UI state only, owned by the settings dialog and never saved.
        public bool ShowChatPreview
        {
            get => SettingsScreen.ShowChatPreview;
            set => SettingsScreen.ShowChatPreview = value;
        }

        [Color(label: "Window background", description: "Background color of the Side Chat window.")]
        public Color SideChatBackgroundColor
        {
            get => sideChatBackgroundColor;
            set => SetField(ref sideChatBackgroundColor, value);
        }

        [Color(label: "Window border", description: "Border color of the Side Chat window.")]
        public Color SideChatBorderColor
        {
            get => sideChatBorderColor;
            set => SetField(ref sideChatBorderColor, value);
        }

        [Color(label: "Scrollbar", description: "Color of the Side Chat scrollbar.")]
        public Color SideChatScrollbarColor
        {
            get => sideChatScrollbarColor;
            set => SetField(ref sideChatScrollbarColor, value);
        }

        // Normalized screen bounds, saved when the user resizes Side Chat.
        public float SideChatLeft { get; set; } = -1f;
        public float SideChatTop { get; set; } = -1f;
        public float SideChatWidth { get; set; }
        public float SideChatHeight { get; set; }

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
