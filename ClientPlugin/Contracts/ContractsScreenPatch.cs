using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.CompilerServices;
using EmptyKeys.UserInterface;
using EmptyKeys.UserInterface.Controls;
using EmptyKeys.UserInterface.Data;
using EmptyKeys.UserInterface.Generated;
using EmptyKeys.UserInterface.Input;
using HarmonyLib;
using Sandbox.Game.Screens.Models;
using Sandbox.Game.Screens.ViewModels;
using SpaceEngineers.Game.GUI;

namespace ClientPlugin.Contracts;

[HarmonyPatch]
internal static class ContractsScreenPatch
{
    private static readonly ConditionalWeakTable<MyContractsBlockViewModel, BrowserState> Browsers =
        new();

    private const float CompactOptionHeight = 34f;
    private static readonly string[] SortLabels =
    {
        "Default",
        "Distance (nearest)",
        "Contract value (highest)",
        "Danger level (highest)",
        "Reputation (highest)",
        "Time limit (shortest)",
        "Collateral (lowest)",
    };

    [HarmonyPostfix]
    [HarmonyPatch(typeof(MyGuiScreenContractsBlock), nameof(MyGuiScreenContractsBlock.CreateView))]
    private static void AddBrowserControls(MyGuiScreenContractsBlock __instance, UIRoot __result)
    {
        var viewModel = (MyContractsBlockViewModel)__instance.ViewModel;
        Browsers.Remove(viewModel);
        if (!Config.Current.EnableEnhancedContracts)
            return;

        // The desktop and controller layouts share this structure. Search the available
        // tab only, before the control templates and native bindings are applied.
        var tabs = FindInGrids<TabControl>(__result.Content as Grid);
        var available = tabs?.ItemsSource?.OfType<TabItem>().FirstOrDefault()?.Content as Grid;
        var filter = FindInGrids<ComboBox>(available);
        var list = FindInGrids<ListBox>(available);
        if (!(filter?.Parent is Grid filterGrid) || list == null)
            return;

        var state = Browsers.GetValue(viewModel, _ => new BrowserState());
        AddSortControls(
            filterGrid,
            filter,
            list,
            __result is ContractsBlockView_Gamepad,
            state,
            viewModel
        );
        ContractCard.AddTemplates(list, () => state.Mode);

        var details = FindInGrids<ContentPresenter>(available);
        if (details != null)
            ContractDetails.SetTemplate(details);
    }

    private static T FindInGrids<T>(Grid grid)
        where T : UIElement
    {
        if (grid == null)
            return null;

        foreach (var child in grid.Children)
        {
            if (child is T match)
                return match;
            if (child is Grid nested && FindInGrids<T>(nested) is T found)
                return found;
            if (child is Border border && border.Child is T content)
                return content;
        }

        return null;
    }

    private static void AddSortControls(
        Grid grid,
        ComboBox filter,
        ListBox list,
        bool gamepad,
        BrowserState state,
        MyContractsBlockViewModel viewModel
    )
    {
        var label = new TextBlock
        {
            Text = "Sort by:",
            VerticalAlignment = VerticalAlignment.Center,
            // Not on the ComboBox: EmptyKeys shows one popup at a time, so a tooltip
            // opening over the box would replace its drop-down.
            ToolTip = "Contracts with an unavailable sort value appear last.",
        };
        var optionTemplate = new DataTemplate(CreateCompactOption);
        filter.Margin = new Thickness(5f, 2f, 5f, 2f);
        filter.ItemTemplate = optionTemplate;
        var sort = new ComboBox
        {
            Name = "BetterTerminalContractSort",
            Margin = new Thickness(5f, 2f, 5f, 4f),
            VerticalAlignment = filter.VerticalAlignment,
            MaxDropDownHeight = SortLabels.Length * CompactOptionHeight + 6f,
            TabIndex = filter.TabIndex + 1,
        };
        list.TabIndex++;
        if (gamepad)
        {
            GamepadHelp.SetTargetName(sort, "SelectTypeHelp");
            GamepadHelp.SetTabIndexDown(filter, sort.TabIndex);
            GamepadHelp.SetTabIndexUp(sort, filter.TabIndex);
            GamepadHelp.SetTabIndexDown(sort, list.TabIndex);
            GamepadHelp.SetTabIndexUp(list, sort.TabIndex);
        }

        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(label, 1);
        Grid.SetRow(sort, 1);
        Grid.SetColumn(sort, 1);
        grid.Children.Add(label);
        grid.Children.Add(sort);
        // Let the view load the native ComboBox style before creating item containers.
        sort.Loaded += InitializeSort;
        void InitializeSort(object sender, RoutedEventArgs args)
        {
            sort.Loaded -= InitializeSort;
            sort.ItemTemplate = optionTemplate;
            sort.ItemsSource = SortLabels
                .Select(label => new MyContractTypeFilterItemModel { LocalizedName = label })
                .ToArray();
            sort.SelectedIndex = (int)state.Mode;
        }

        sort.SelectionChanged += (_, _) =>
        {
            int index = sort.SelectedIndex;
            if (index < 0 || index >= SortLabels.Length || state.Mode == (ContractSortMode)index)
                return;

            state.Mode = (ContractSortMode)index;
            var selected = viewModel.SelectedAvailableContract;
            viewModel.RefilterAvailableContracts();
            var contracts = viewModel.AvailableContracts;
            if (selected != null && contracts != null)
            {
                int selectedIndex = contracts.IndexOf(selected);
                if (selectedIndex >= 0)
                {
                    viewModel.SelectedAvailableContractIndex = selectedIndex;
                    viewModel.SelectedAvailableContract = selected;
                }
            }
        };
    }

    private static UIElement CreateCompactOption(UIElement parent)
    {
        // Leave the native selector, popup and focus styles in place. Their
        // content presenters already contribute different left insets.
        bool inPopup = parent is ComboBoxItem;
        var option = new Grid { Parent = parent };
        if (inPopup)
            option.MinHeight = CompactOptionHeight;

        var label = new TextBlock
        {
            Margin = new Thickness(inPopup ? 6f : 12f, 0f, 5f, 0f),
            VerticalAlignment = VerticalAlignment.Center,
        };
        option.Children.Add(label);
        label.SetBinding(
            TextBlock.TextProperty,
            new Binding(nameof(MyContractTypeFilterItemModel.LocalizedName))
            {
                UseGeneratedBindings = true,
            }
        );
        return option;
    }

    // The game calls this setter after filtering the list, including after a refresh.
    // Leave AvailableContractsComplete in its original order for the Default option.
    [HarmonyPrefix]
    [HarmonyPatch(
        typeof(MyContractsBlockViewModel),
        nameof(MyContractsBlockViewModel.AvailableContracts),
        MethodType.Setter
    )]
    private static void SortFilteredContracts(
        MyContractsBlockViewModel __instance,
        ObservableCollection<MyContractModel> value
    )
    {
        if (
            value == null
            || !Browsers.TryGetValue(__instance, out var state)
            || state.Mode == ContractSortMode.Default
        )
            return;

        // RefilterAvailableContracts also uses this collection to select its first card.
        var sorted = ContractSort.Apply(value, state.Mode).ToArray();
        value.Clear();
        foreach (var contract in sorted)
            value.Add(contract);
    }

    private sealed class BrowserState
    {
        public ContractSortMode Mode;
    }
}
