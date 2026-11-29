using System;
using System.Linq;
using EmptyKeys.UserInterface;
using EmptyKeys.UserInterface.Controls;
using EmptyKeys.UserInterface.Generated;
using EmptyKeys.UserInterface.Media;
using Sandbox.Game.Screens.Models;

namespace ClientPlugin.Contracts;

internal static class ContractCard
{
    public static void AddTemplates(ListBox list, Func<ContractSortMode> getSortMode)
    {
        // Override the compact contract templates for this list only. The original
        // templates still render all native card content, including status and rewards.
        foreach (var type in DataTemplatesContractsDataGrid.Instance.Keys.OfType<Type>())
        {
            if (list.FindResource(type) is DataTemplate stock)
                list.Resources[type] = new DataTemplate(
                    type,
                    parent => Create(parent, stock, getSortMode)
                );
        }
    }

    private static UIElement Create(
        UIElement parent,
        DataTemplate stock,
        Func<ContractSortMode> getSortMode
    )
    {
        var card = new Grid { Parent = parent, VerticalAlignment = VerticalAlignment.Center };
        card.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        card.ColumnDefinitions.Add(new ColumnDefinition());

        var icons = new StackPanel
        {
            Name = "BetterTerminalRequiredItems",
            VerticalAlignment = VerticalAlignment.Center,
        };
        card.Children.Add(icons);

        var details = new StackPanel();
        Grid.SetColumn(details, 1);
        card.Children.Add(details);
        details.Children.Add(stock.CreateVisualTree(details));

        var sortValue = new TextBlock { Margin = new Thickness(4f, 0f, 0f, 3f) };
        details.Children.Add(sortValue);

        void UpdateCard()
        {
            icons.Children.Clear();
            sortValue.Visibility = Visibility.Collapsed;
            if (!(card.DataContext is MyContractModel contract))
                return;

            foreach (var item in contract.Conditions.OfType<MyContractConditionDeliverItemModel>())
            {
                if (string.IsNullOrEmpty(item.Icon?.TextureAsset))
                    continue;

                icons.Children.Add(
                    new Image
                    {
                        Source = item.Icon,
                        Width = 36f,
                        Height = 36f,
                        Margin = new Thickness(3f, 1f, 0f, 1f),
                        Stretch = Stretch.Uniform,
                        ToolTip = $"{item.Name} × {item.ItemAmount:N0}",
                    }
                );
            }

            string text = getSortMode() switch
            {
                ContractSortMode.Distance => ContractSort.Distance(contract) is double distance
                    ? $"Distance: {FormatDistance(distance)}"
                    : "Distance: N/A",
                ContractSortMode.Danger => ContractSort.Danger(contract) is int
                    ? $"Danger: {DangerLabel(contract)}"
                    : "Danger: N/A",
                ContractSortMode.TimeLimit => $"Time limit: {contract.TimeLimit_Formated}",
                ContractSortMode.Collateral => $"Collateral: {contract.StartingDeposit:N0} SC",
                _ => null,
            };
            if (text != null)
            {
                sortValue.Text = text;
                sortValue.Visibility = Visibility.Visible;
            }
        }

        card.DataContextChanged += (_, _) => UpdateCard();
        UpdateCard();
        return card;
    }

    private static string FormatDistance(double distance) =>
        distance < 10_000 ? $"{distance:N0} m" : $"{distance / 1000:N1} km";

    private static string DangerLabel(MyContractModel contract) =>
        contract is MyContractModelDeliver delivery
            ? delivery.RiskLevel_Formatted
            : ((MyContractModelGridHauling)contract).RiskLevel_Formatted;
}
