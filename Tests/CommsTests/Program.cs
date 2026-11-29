using System.Reflection;
using System.Runtime.Loader;

if (args.Length != 2)
    throw new ArgumentException(
        "Pass the installed game Bin64 path and the built BetterTerminal.dll"
    );
string bin = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    string path = Path.Combine(bin, name.Name + ".dll");
    return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
};
var steam = Assembly.LoadFrom(Path.Combine(bin, "Steamworks.NET.dll"));
var id = steam.GetType("Steamworks.CSteamID", true)!;
var friends = steam.GetType("Steamworks.SteamFriends", true)!;
var utils = steam.GetType("Steamworks.SteamUtils", true)!;
var idConstructor =
    id.GetConstructor([typeof(ulong)])
    ?? throw new InvalidOperationException("Missing Steam ID constructor");
var demo = idConstructor.Invoke([76561198000000001UL]);
if (demo.GetType() != id)
    throw new InvalidOperationException("Incorrect Steam ID argument type.");

void Check(Type type, string name, Type returns, params Type[] arguments)
{
    var method = type.GetMethod(name, arguments);
    if (method == null || !method.IsStatic || method.ReturnType != returns)
        throw new InvalidOperationException($"Signature mismatch for {type.FullName}.{name}");
    Console.WriteLine($"PASS {type.FullName}.{method}");
}

Console.WriteLine($"Installed Steamworks.NET {steam.GetName().Version}");
Console.WriteLine("PASS Steamworks.CSteamID(ulong) constructor");
Check(friends, "RequestUserInformation", typeof(bool), id, typeof(bool));
Check(friends, "GetSmallFriendAvatar", typeof(int), id);
Check(friends, "GetMediumFriendAvatar", typeof(int), id);
Check(friends, "GetLargeFriendAvatar", typeof(int), id);
Check(
    utils,
    "GetImageSize",
    typeof(bool),
    typeof(int),
    typeof(uint).MakeByRefType(),
    typeof(uint).MakeByRefType()
);
Check(utils, "GetImageRGBA", typeof(bool), typeof(int), typeof(byte[]), typeof(int));

var plugin = Assembly.LoadFrom(Path.GetFullPath(args[1]));
var avatarType = plugin.GetType("ClientPlugin.Comms.ChatAvatars", true)!;
var bindings = avatarType.GetNestedType("SteamImages", BindingFlags.NonPublic)!;
_ = Activator.CreateInstance(bindings, nonPublic: true);
Console.WriteLine(
    "PASS Production SteamImages constructor resolved installed methods and created both delegates"
);
var sourceSize = avatarType.GetMethod(
    "SourceSizeFor",
    BindingFlags.Static | BindingFlags.NonPublic
)!;
foreach (
    var (pixels, wanted) in new[]
    {
        (22, 32),
        (32, 32),
        (34, 64),
        (38, 64),
        (64, 64),
        (65, 128),
        (100, 128),
    }
)
{
    var actual = (int)sourceSize.Invoke(null, [pixels])!;
    if (actual != wanted)
        throw new InvalidOperationException(
            $"Tile of {pixels} should choose {wanted}, got {actual}."
        );
    Console.WriteLine($"PASS tile {pixels}px chooses Steam tier {actual}px");
}
var options = plugin.GetType("ClientPlugin.Comms.ChatOptions", true)!;
var serializer = new System.Xml.Serialization.XmlSerializer(options);
void CheckOptions(object obj, bool interact, bool ctrlEnter)
{
    if (
        (bool)options.GetProperty("DirectMessageWithInteract")!.GetValue(obj)! != interact
        || (bool)options.GetProperty("CtrlEnter")!.GetValue(obj)! != ctrlEnter
    )
        throw new InvalidOperationException("Unexpected configuration defaults or saved options.");
}
CheckOptions(Activator.CreateInstance(options)!, true, false);
CheckOptions(serializer.Deserialize(new StringReader("<ChatOptions />"))!, true, false);
CheckOptions(
    serializer.Deserialize(
        new StringReader(
            "<ChatOptions><DirectMessageWithInteract>false</DirectMessageWithInteract><CtrlEnter>true</CtrlEnter></ChatOptions>"
        )
    )!,
    false,
    true
);
CheckOptions(
    serializer.Deserialize(
        new StringReader("<ChatOptions><CtrlEnter>true</CtrlEnter></ChatOptions>")
    )!,
    true,
    true
);
CheckOptions(
    serializer.Deserialize(
        new StringReader(
            "<ChatOptions><DirectMessageWithInteract>false</DirectMessageWithInteract></ChatOptions>"
        )
    )!,
    false,
    false
);
Console.WriteLine(
    "PASS fresh, missing, explicit old-default, and partially specified XML settings"
);
Console.WriteLine("Steam API requests were not invoked. Live retrieval belongs to human review.");

var art = plugin.GetType("ClientPlugin.Comms.ChatArt", true)!;
var rounded = art.GetMethod("RoundedAvatar", BindingFlags.Static | BindingFlags.NonPublic)!;
var transparent = Activator.CreateInstance(rounded.GetParameters()[0].ParameterType);
foreach (var size in new[] { 64, 128 })
{
    var rgba = new byte[size * size * 4];
    for (var y = 0; y < size; y++)
    for (var x = 0; x < size; x++)
    {
        var offset = 4 * (y * size + x);
        rgba[offset] = (byte)(x ^ y);
        rgba[offset + 1] = 76;
        rgba[offset + 2] = 120;
        rgba[offset + 3] = 255;
    }

    var masked = (byte[])rounded.Invoke(null, [transparent, size, rgba])!;
    if (
        !ReferenceEquals(masked, rgba)
        || masked.Length != size * size * 4
        || masked[3] != 0
        || masked[^1] != 0
    )
        throw new InvalidOperationException(
            $"The {size}px avatar did not round its original buffer."
        );
    var center = 4 * (size / 2 * size + size / 2);
    if (masked[center] != 0 || masked[center + 4] != 1 || masked[center + 7] != 255)
        throw new InvalidOperationException(
            $"The {size}px avatar lost native-resolution pixel detail."
        );
    Console.WriteLine(
        $"PASS {size}px RGBA is masked in place, with original interior pixels and transparent corners"
    );
}
