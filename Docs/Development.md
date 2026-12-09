# Development

Based on the [client plugin template](https://github.com/CometWorks/client-plugin-template).
Run `setup.py` once to detect the game folder, then build the solution. Load the working copy
through a Pulsar development folder: start Pulsar with `-sources` and add the repository with
the Sources button. Builds deploy into Pulsar's `Local` plugin folder only if `Pulsar` is set
in `Directory.Build.props.user` or passed as `-p:Pulsar=...`, see the template's README for
the details.

## Tests of the ship organizer

The rules of the organizer are in `ClientPlugin/Organizer/Planner.cs` and `Naming.cs`, which
do not depend on the game. `dotnet run --project Tests/PlannerTests` checks them on a small
made up ship and prints `PASS`. Given the game's `Content/Data` folder and a blueprint folder
as arguments, it prints what the organizer would do to that blueprint instead.

`Tests/InGame/organizer_rig.py` tests the whole feature in a running game through the
[Remote](https://github.com/CometWorks/remote) plugin: it pastes a blueprint, organizes
it, checks the result, reverts and compares the ship to its state before. See the top of the file.

## Unit tests on both target frameworks

On Windows both test projects target `net48` and `net10.0`. Run the .NET build with
`dotnet run --project Tests/PlannerTests -f net10.0`, or run
`Tests/PlannerTests/bin/Release/net48/PlannerTests.exe` directly. `Tests/CommsTests`
takes the game `Bin64` path and the matching `BetterTerminal.dll`; use its `net48` or
`net10.0` output with the same target framework's plugin build. On Linux only the
`net10.0` target is built.
