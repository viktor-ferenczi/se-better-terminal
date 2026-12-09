using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.Graphics.GUI;
using VRageMath;

namespace ClientPlugin.Settings;

internal class SettingsScreen : MyGuiScreenBase
{
    public readonly string FriendlyName;
    public Func<List<MyGuiControlBase>> GetControls;

    // Optional side panel contributed by a feature, like the Side Chat preview.
    public Func<MyGuiControlBase> SidePanelFactory;
    public static bool ShowChatPreview;

    private MyGuiControlBase sidePanel;
    private MyGuiControlLabel caption;
    private bool sidePanelVisible;

    public override string GetFriendlyName() => FriendlyName;

    public SettingsScreen(
        string friendlyName,
        Func<List<MyGuiControlBase>> getControls,
        Vector2? position = null,
        Vector2? size = null
    )
        : base(
            position ?? new Vector2(0.5f, 0.5f),
            MyGuiConstants.SCREEN_BACKGROUND_COLOR,
            size ?? new Vector2(0.3f, 0.42f),
            false,
            null,
            MySandboxGame.Config.UIBkOpacity,
            MySandboxGame.Config.UIOpacity
        )
    {
        FriendlyName = friendlyName;
        GetControls = getControls;

        EnabledBackgroundFade = true;
        m_closeOnEsc = true;
        m_drawEvenWithoutFocus = true;
        CanHideOthers = true;
        CanBeHidden = true;
        CloseButtonEnabled = true;
    }

    public void UpdateSize(Vector2 screenSize)
    {
        Size = screenSize;
        CloseButtonEnabled = CloseButtonEnabled; // Force close button to update
    }

    public override void LoadContent()
    {
        base.LoadContent();
        RecreateControls(true);
    }

    public override void OnRemoved()
    {
        ConfigStorage.Save(Config.Current);
        base.OnRemoved();
    }

    public override void RecreateControls(bool constructor)
    {
        base.RecreateControls(constructor);
        caption = AddCaption(Name);

        foreach (var item in GetControls())
        {
            Controls.Add(item);
        }

        sidePanel = SidePanelFactory?.Invoke();
        if (sidePanel == null)
            return;
        Controls.Add(sidePanel);
        ApplySidePanelLayout(ShowChatPreview);
    }

    public override bool Update(bool hasFocus)
    {
        if (!base.Update(hasFocus))
            return false;

        if (sidePanel != null && ShowChatPreview != sidePanelVisible)
            ApplySidePanelLayout(ShowChatPreview);
        return true;
    }

    // Keep the settings panel at its normal place and extend the window only to the right.
    private void ApplySidePanelLayout(bool show)
    {
        var width = show ? 0.69f : 0.5f;
        UpdateSize(new Vector2(width, 0.7f));
        m_position = new Vector2(show ? 0.25f + width / 2f : 0.5f, 0.5f);
        var offset = show ? -(width - 0.5f) / 2f : 0f;

        foreach (var control in Controls)
            if (control is MyGuiControlScrollablePanel panel)
                panel.Position = new Vector2(offset, panel.Position.Y);

        if (caption != null)
            caption.Position = new Vector2(offset, caption.Position.Y);

        if (sidePanel != null)
        {
            // Leave a margin between the panel and the dialog's right border.
            const float panelWidth = 0.17f;
            const float panelGap = 0.012f;
            sidePanel.Size = new Vector2(panelWidth, sidePanel.Size.Y);
            sidePanel.Position = new Vector2(width / 2f - panelGap - panelWidth / 2f, -0.04f);
            sidePanel.Visible = show;
        }
        sidePanelVisible = show;
    }
}
