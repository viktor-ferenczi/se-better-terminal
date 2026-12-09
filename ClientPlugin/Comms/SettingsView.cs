using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Graphics.GUI;
using VRage.Input;
using static ClientPlugin.Comms.CommsSurface;

namespace ClientPlugin.Comms;

internal sealed partial class CommsPage
{
    private OpeningView openingDraft;
    private bool ctrlEnterDraft;
    private bool compactTranscriptDraft;
    private bool showUnreadDraft;
    private bool serverEverywhereDraft;
    private GpsSharing globalGpsDraft;
    private GpsSharing factionGpsDraft;
    private bool logDraft;
    private MyKeys quickChatDraft;
    private bool clearOnSave;

    private void OpenSettings()
    {
        openingDraft = state.Options.Opening;
        ctrlEnterDraft = state.Options.CtrlEnter;
        compactTranscriptDraft = state.Options.CompactTranscript;
        showUnreadDraft = state.Options.ShowUnreadDots;
        serverEverywhereDraft = state.Options.ServerMessagesInEveryTab;
        globalGpsDraft = state.Options.GlobalGps;
        factionGpsDraft = state.Options.FactionGps;
        logDraft = state.LogsEnabled;
        quickChatDraft = state.Options.QuickChatKey;
        awaitingKey = false;
        clearOnSave = false;
        settings = true;
        BuildSettingsPage();
    }

    private void BuildSettingsPage()
    {
        root.Controls.Clear();
        root.Heading("Comms settings", 0, 0, Width);
        root.Divide(522, 58, Bottom);
        const float column = 493;
        const float privacy = 549;
        const float checkWidth = 43;

        root.Heading("Conversation", 0, 58, column);
        root.Label("Open Comms to", 0, 113, 252);
        root.Combo(
            "CommsOpeningView",
            261,
            106,
            232,
            (long)openingDraft,
            key => openingDraft = (OpeningView)key,
            "Most recent conversation",
            "Global",
            "Faction",
            "Remember last"
        );
        root.Label("Send with", 0, 164, 247);
        root.Combo(
            "CommsSendShortcut",
            261,
            157,
            232,
            ctrlEnterDraft ? 1 : 0,
            key => ctrlEnterDraft = key == 1,
            "Enter",
            "Ctrl+Enter"
        );
        root.Label("Compact transcript", 0, 216, 275);
        root.Check(
            "Compact transcript",
            column - checkWidth,
            211,
            compactTranscriptDraft,
            value => compactTranscriptDraft = value
        );
        root.Label("Show the author and message on the same line.", 0, 245, 477, 0.63f);

        root.Label("Show unread dots", 0, 281, 275);
        root.Check(
            "Show unread dots",
            column - checkWidth,
            275,
            showUnreadDraft,
            value => showUnreadDraft = value
        );

        root.Heading("Keybinds", 0, 338, column);
        root.Label("Open Side Chat", 0, 395, 286);
        root.Label(CommsFeature.ChatBindingLabel, 354, 395, 139);
        root.Label("Uses the game’s Chat Screen binding in Controls.", 0, 422, column, 0.63f);
        root.Label("Open HUD quick chat", 0, 471, 286);
        var quickChatButton = root.Button(
            "Shift+" + quickChatDraft,
            354,
            460,
            139,
            37,
            BeginRebind,
            scale: 0.67f
        );
        quickChatButton.Name = "BetterChatHudShortcut";

        root.Heading("Privacy and history", privacy, 58, Width - privacy);
        const float gpsWidth = 150;
        root.Label("GPS coordinates in Global", privacy, 113, Width - privacy - gpsWidth - 10);
        root.Combo(
            "CommsGlobalGps",
            Width - gpsWidth,
            106,
            gpsWidth,
            (long)globalGpsDraft,
            key => globalGpsDraft = (GpsSharing)key,
            "Allow",
            "Deny",
            "Confirm"
        );
        root.Label("GPS coordinates in Faction", privacy, 164, Width - privacy - gpsWidth - 10);
        root.Combo(
            "CommsFactionGps",
            Width - gpsWidth,
            157,
            gpsWidth,
            (long)factionGpsDraft,
            key => factionGpsDraft = (GpsSharing)key,
            "Allow",
            "Deny",
            "Confirm"
        );
        root.Label(
            "Confirm asks before sending each message with coordinates.",
            privacy,
            193,
            Width - privacy,
            0.63f
        );
        root.Label("Keep chat logs for this server", privacy, 241, 425);
        root.Check(
            "Keep chat logs for this server",
            Width - checkWidth,
            235,
            logDraft,
            value => logDraft = value
        ).Enabled = state.CanPersist;
        root.Label(
            state.CanPersist
                ? "Save chat locally across rejoins to " + state.ServerName + "."
                : "A stable server identity is unavailable.",
            privacy,
            270,
            Width - privacy,
            0.63f
        );
        root.Label("Local history", privacy, 331, 246);
        root.Label(
            "Clear saved messages for this server and account.",
            privacy,
            360,
            Width - privacy,
            0.63f
        );
        var clear = root.Button(
            "Clear saved history",
            Width - 190,
            321,
            190,
            37,
            () =>
            {
                clearOnSave = !clearOnSave;
                settingsStatus.Text = clearOnSave ? "Save settings to clear saved history." : "";
            },
            scale: 0.67f
        );
        clear.Enabled = state.CanPersist;

        root.Heading("Side Chat", privacy, 418, Width - privacy);
        root.Label("Server messages in every tab", privacy, 473, 425);
        root.Check(
            "Server messages in every tab",
            Width - checkWidth,
            467,
            serverEverywhereDraft,
            value => serverEverywhereDraft = value
        );
        root.Label(
            "Off: server and broadcast messages show in Global only.",
            privacy,
            502,
            Width - privacy,
            0.63f
        );

        settingsStatus = root.Label("", 180, Bottom - 26, Width - 448, 0.63f);
        root.Button(
            "Back to Comms",
            0,
            Bottom - 37,
            170,
            37,
            () => Defer(LeaveSettings),
            scale: 0.67f
        );
        root.Button(
            "Cancel",
            Width - 252,
            Bottom - 37,
            112,
            37,
            () => Defer(LeaveSettings),
            scale: 0.67f
        );
        root.Button(
            "Save settings",
            Width - 131,
            Bottom - 37,
            131,
            37,
            () => Defer(SaveSettings),
            scale: 0.67f
        );
        screen.FocusedControl = null;
    }

    private void BeginRebind()
    {
        awaitingKey = true;
        settingsStatus.Text = "Press the key to use with Shift, or Esc to cancel.";
    }

    private void CaptureKey(IMyInput input)
    {
        var pressed = new List<MyKeys>();
        input.GetPressedKeys(pressed);
        var key = pressed.FirstOrDefault(value =>
            input.IsNewKeyPressed(value)
            && value != MyKeys.LeftShift
            && value != MyKeys.RightShift
            && value != MyKeys.LeftControl
            && value != MyKeys.RightControl
            && value != MyKeys.LeftAlt
            && value != MyKeys.RightAlt
        );
        if (key == MyKeys.None)
            return;

        awaitingKey = false;
        settingsStatus.Text = "";
        if (key == MyKeys.Escape)
            return;
        quickChatDraft = key;
        var button = (MyGuiControlButton)root.Controls.GetControlByName("BetterChatHudShortcut");
        button.Text = "Shift+" + key;
    }

    private void SaveSettings()
    {
        if (clearOnSave && !state.ClearSaved())
        {
            settingsStatus.Text = "Could not clear saved history.";
            return;
        }
        state.Options.Opening = openingDraft;
        state.Options.CtrlEnter = ctrlEnterDraft;
        state.Options.CompactTranscript = compactTranscriptDraft;
        state.Options.ShowUnreadDots = showUnreadDraft;
        state.Options.ServerMessagesInEveryTab = serverEverywhereDraft;
        state.Options.GlobalGps = globalGpsDraft;
        state.Options.FactionGps = factionGpsDraft;
        state.Options.QuickChatKey = quickChatDraft;
        state.SetLogging(logDraft);
        if (!state.SaveOptions())
        {
            settingsStatus.Text = "Could not save settings.";
            return;
        }
        state.Remember(channel, target);
        LeaveSettings();
    }

    private void LeaveSettings()
    {
        settings = false;
        awaitingKey = false;
        BuildConversationPage(true);
    }
}
