using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Game.Screens.Models;

namespace ClientPlugin.Contracts;

internal enum ContractSortMode
{
    Default,
    Distance,
    Value,
    Danger,
    Reputation,
    TimeLimit,
    Collateral,
}

internal static class ContractSort
{
    public static IEnumerable<MyContractModel> Apply(
        IEnumerable<MyContractModel> contracts,
        ContractSortMode mode
    ) =>
        mode switch
        {
            ContractSortMode.Distance => contracts.OrderBy(c =>
                Distance(c) ?? double.PositiveInfinity
            ),
            ContractSortMode.Value => contracts.OrderByDescending(c => c.RewardMoney),
            ContractSortMode.Danger => contracts.OrderByDescending(c => Danger(c) ?? -1),
            ContractSortMode.Reputation => contracts.OrderByDescending(c => c.RewardReputation),
            ContractSortMode.TimeLimit => contracts.OrderBy(c =>
                Positive(c.RemainingTime) ?? double.PositiveInfinity
            ),
            ContractSortMode.Collateral => contracts.OrderBy(c => c.StartingDeposit),
            _ => contracts,
        };

    public static double? Distance(MyContractModel contract)
    {
        double distance = contract switch
        {
            MyContractModelDeliver c => c.DeliverDistance,
            MyContractModelGridHauling c => c.DeliverDistance,
            MyContractModelEscort c => c.PathLength,
            MyContractModelFind c => c.GpsDistance,
            MyContractModelPvEBounty c => c.TargetDistance,
            MyContractModelSalvage c => c.GridDistance,
            _ => double.NaN,
        };
        return distance >= 0 && !double.IsInfinity(distance) ? distance : (double?)null;
    }

    public static int? Danger(MyContractModel contract) =>
        contract switch
        {
            MyContractModelDeliver { RiskLevel: >= 1 and <= 3 } c => c.RiskLevel,
            MyContractModelGridHauling { ShowRiskDetails: true, RiskLevel: >= 1 and <= 3 } c =>
                c.RiskLevel,
            _ => null,
        };

    private static double? Positive(double value) =>
        value > 0 && !double.IsInfinity(value) ? value : (double?)null;
}
