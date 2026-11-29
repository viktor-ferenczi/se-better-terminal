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
        var card = new StackPanel { Parent = parent };
        var contents = new CardContents(stock);
        card.Children.Add(contents);
        var sortValue = new TextBlock
        {
            Name = "BetterTerminalContractSortValue",
            Margin = new Thickness(4f, 0f, 0f, 3f),
        };
        card.Children.Add(sortValue);

        void UpdateCard()
        {
            contents.Icons.Children.Clear();
            sortValue.Visibility = Visibility.Collapsed;
            if (!(card.DataContext is MyContractModel contract))
                return;

            foreach (var item in contract.Conditions.OfType<MyContractConditionDeliverItemModel>())
            {
                if (string.IsNullOrEmpty(item.Icon?.TextureAsset))
                    continue;

                contents.Icons.Children.Add(
                    new Image
                    {
                        Source = item.Icon,
                        Width = 36f,
                        Height = 36f,
                        Margin = new Thickness(2f, 1f, 2f, 1f),
                        Stretch = Stretch.Uniform,
                        ToolTip = $"{item.Name} × {item.ItemAmount:N0}",
                    }
                );
            }

            string text = getSortMode() switch
            {
                ContractSortMode.Distance when ContractSort.Distance(contract) is double distance =>
                    $"Distance: {FormatDistance(distance)}",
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

    private sealed class CardContents : Panel
    {
        private readonly UIElement stock;
        private bool iconsBesideStock;
        private float iconsStart;

        public WrapPanel Icons { get; } =
            new RightAnchoredWrapPanel
            {
                Name = "BetterTerminalRequiredItems",
                Orientation = Orientation.Horizontal,
            };

        public CardContents(DataTemplate template)
        {
            stock = template.CreateVisualTree(this);
            Children.Add(stock);
            Children.Add(Icons);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            if (Icons.Children.Count == 0)
            {
                stock.Measure(availableSize);
                return stock.DesiredSize;
            }

            // Leave room for the complete stock labels. A narrow card can put the item
            // block below them and still align it to the midpoint.
            stock.Measure(new Size(float.PositiveInfinity, availableSize.Height));
            float width = availableSize.Width;
            if (float.IsPositiveInfinity(width))
            {
                Icons.Measure(availableSize);
                width = 2f * Math.Max(stock.DesiredSize.Width, Icons.DesiredSize.Width);
            }

            float half = width * 0.5f;
            float besideStart = Math.Max(half, stock.DesiredSize.Width);
            iconsBesideStock = besideStart <= width * 0.65f;
            iconsStart = iconsBesideStock ? besideStart : half;
            stock.Measure(new Size(iconsBesideStock ? iconsStart : width, availableSize.Height));
            Icons.Measure(new Size(width - iconsStart, availableSize.Height));
            return new Size(
                width,
                iconsBesideStock
                    ? Math.Max(stock.DesiredSize.Height, Icons.DesiredSize.Height)
                    : stock.DesiredSize.Height + Icons.DesiredSize.Height
            );
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            float start = Math.Min(Math.Max(finalSize.Width * 0.5f, iconsStart), finalSize.Width);
            bool showIcons = Icons.Children.Count != 0;
            bool beside = showIcons && iconsBesideStock;
            stock.Arrange(
                new Rect(0f, 0f, beside ? start : finalSize.Width, stock.DesiredSize.Height)
            );
            if (showIcons)
            {
                float top = beside ? 0f : stock.DesiredSize.Height;
                Icons.Arrange(
                    new Rect(start, top, finalSize.Width - start, Icons.DesiredSize.Height)
                );
            }

            return finalSize;
        }
    }

    private sealed class RightAnchoredWrapPanel : WrapPanel
    {
        protected override Size ArrangeOverride(Size finalSize)
        {
            float right = finalSize.Width;
            float top = 0f;
            float rowHeight = 0f;

            foreach (var icon in Children)
            {
                var size = icon.DesiredSize;
                float width = Math.Min(size.Width, finalSize.Width);
                if (width > right && rowHeight > 0f)
                {
                    right = finalSize.Width;
                    top += rowHeight;
                    rowHeight = 0f;
                }

                right -= width;
                icon.Arrange(new Rect(right, top, width, size.Height));
                rowHeight = Math.Max(rowHeight, size.Height);
            }

            return finalSize;
        }
    }

    private static string FormatDistance(double distance) =>
        distance < 10_000 ? $"{distance:N0} m" : $"{distance / 1000:N1} km";

    private static string DangerLabel(MyContractModel contract) =>
        contract is MyContractModelDeliver delivery
            ? delivery.RiskLevel_Formatted
            : ((MyContractModelGridHauling)contract).RiskLevel_Formatted;
}
