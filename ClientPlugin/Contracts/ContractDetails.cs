using System.Linq;
using EmptyKeys.UserInterface;
using EmptyKeys.UserInterface.Controls;
using EmptyKeys.UserInterface.Data;
using Sandbox.Game.Screens.Models;

namespace ClientPlugin.Contracts;

internal static class ContractDetails
{
    public static void SetTemplate(ContentPresenter details)
    {
        // Use the original template for each model and adjust only this presenter
        // in the Available Contracts tab.
        details.ContentTemplate = new DataTemplate(parent =>
        {
            var contract = details.Content as MyContractModel;
            if (
                contract == null
                || !(details.FindResource(contract.GetType()) is DataTemplate stock)
            )
                return null;

            var view = stock.CreateVisualTree(parent);
            if (view is Grid layout && !ContractSort.Distance(contract).HasValue)
                CollapseUnavailableDistance(layout, contract);
            return view;
        });
    }

    private static void CollapseUnavailableDistance(Grid layout, MyContractModel contract)
    {
        string distanceProperty = contract switch
        {
            MyContractModelDeliver => nameof(MyContractModelDeliver.DeliverDistance_Formatted),
            MyContractModelEscort => nameof(MyContractModelEscort.PathLength_Formatted),
            MyContractModelGridHauling => nameof(
                MyContractModelGridHauling.DeliverDistance_Formatted
            ),
            MyContractModelPvEBounty => nameof(MyContractModelPvEBounty.TargetDistance_Formatted),
            MyContractModelSalvage => nameof(MyContractModelSalvage.GridDistance_Formatted),
            _ => null,
        };
        if (distanceProperty == null)
            return;

        // Find the row by the native value binding. Collapse the localized label
        // with the value so the rest of the details retain their normal layout.
        foreach (var grid in layout.Children.OfType<Grid>())
        {
            var distanceValue = grid
                .Children.OfType<TextBlock>()
                .FirstOrDefault(cell =>
                    BindingOperations
                        .GetAllBindings(cell)
                        .Any(binding => binding.ParentBinding.Path?.Path == distanceProperty)
                );
            if (distanceValue == null)
                continue;

            int row = Grid.GetRow(distanceValue);
            grid.RowDefinitions[row].Height = new GridLength(0f, GridUnitType.Pixel);
            foreach (var cell in grid.Children.Where(cell => Grid.GetRow(cell) == row))
                cell.Visibility = Visibility.Collapsed;
            return;
        }
    }
}
