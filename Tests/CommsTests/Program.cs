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
var terminalConfig = plugin.GetType("ClientPlugin.Config", true)!;
var configSerializer = new System.Xml.Serialization.XmlSerializer(terminalConfig);
foreach (
    var (xml, terminal, side) in new[]
    {
        ("", true, true),
        ("<EnableEnhancedComms>true</EnableEnhancedComms>", true, true),
        ("<EnableEnhancedComms>false</EnableEnhancedComms>", false, false),
        (
            "<EnableSideChat>true</EnableSideChat><EnableEnhancedComms>false</EnableEnhancedComms>",
            false,
            true
        ),
        (
            "<EnableTerminalComms>true</EnableTerminalComms><EnableEnhancedComms>false</EnableEnhancedComms>",
            true,
            false
        ),
        (
            "<EnableTerminalComms>false</EnableTerminalComms><SideChatBackgroundOpacity>65</SideChatBackgroundOpacity><EnableSideChat>true</EnableSideChat>",
            false,
            true
        ),
        ("<SideChatBackgroundOpacity>0</SideChatBackgroundOpacity>", true, true),
    }
)
{
    var config = configSerializer.Deserialize(new StringReader($"<Config>{xml}</Config>"))!;
    void CheckConfig(object value)
    {
        if (
            (bool)terminalConfig.GetProperty("EnableTerminalComms")!.GetValue(value)! != terminal
            || (bool)terminalConfig.GetProperty("EnableSideChat")!.GetValue(value)! != side
        )
            throw new InvalidOperationException($"Unexpected Comms options for {xml}");
    }

    CheckConfig(config);
    using var saved = new StringWriter();
    configSerializer.Serialize(saved, config);
    if (
        saved.ToString().Contains("<EnableEnhancedComms>")
        || saved.ToString().Contains("<SideChatBackgroundOpacity>")
    )
        throw new InvalidOperationException("Saved config still contains obsolete settings.");
    CheckConfig(configSerializer.Deserialize(new StringReader(saved.ToString()))!);
}
Console.WriteLine("PASS chat defaults, legacy migration, explicit overrides and obsolete opacity");

var latestReply = terminalConfig.GetProperty("SideChatReplyToLatest")!;
foreach (
    var (xml, expected) in new[]
    {
        ("<Config />", false),
        ("<Config><SideChatReplyToLatest>true</SideChatReplyToLatest></Config>", true),
    }
)
{
    var config = configSerializer.Deserialize(new StringReader(xml))!;
    using var saved = new StringWriter();
    configSerializer.Serialize(saved, config);
    var reloaded = configSerializer.Deserialize(new StringReader(saved.ToString()))!;
    if (
        (bool)latestReply.GetValue(config)! != expected
        || (bool)latestReply.GetValue(reloaded)! != expected
    )
        throw new InvalidOperationException("Unexpected Side Chat latest sender option.");
}
Console.WriteLine("PASS latest sender is off by default and the opt-in survives serialization");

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
string Gps(string xml)
{
    var obj = serializer.Deserialize(new StringReader(xml))!;
    return options.GetProperty("GlobalGps")!.GetValue(obj)
        + "/"
        + options.GetProperty("FactionGps")!.GetValue(obj);
}
void CheckGps(string xml, string wanted)
{
    if (Gps(xml) != wanted)
        throw new InvalidOperationException(
            $"GPS sharing of {xml} should be {wanted}, got {Gps(xml)}."
        );
}
CheckGps("<ChatOptions />", "Confirm/Confirm");
CheckGps(
    "<ChatOptions><GlobalGps>Allow</GlobalGps><FactionGps>Deny</FactionGps></ChatOptions>",
    "Allow/Deny"
);
Console.WriteLine("PASS GPS sharing defaults and saved rules");
bool ServerEverywhere(string xml) =>
    (bool)
        options
            .GetProperty("ServerMessagesInEveryTab")!
            .GetValue(serializer.Deserialize(new StringReader(xml))!)!;
if (
    ServerEverywhere("<ChatOptions />")
    || !ServerEverywhere(
        "<ChatOptions><ServerMessagesInEveryTab>true</ServerMessagesInEveryTab></ChatOptions>"
    )
)
    throw new InvalidOperationException("Server messages in every tab should default to off.");
Console.WriteLine("PASS server messages in every tab: off by default, saved when on");

var spans = plugin
    .GetType("ClientPlugin.Comms.GpsText", true)!
    .GetMethod("Spans", BindingFlags.Static | BindingFlags.NonPublic)!;
const string shared = "meet at GPS:Base:1:-2.5:3: or GPS:Mine:4:5:6:#FF75C9F1: ok";
var found = string.Join(
    "|",
    ((System.Collections.IEnumerable)spans.Invoke(null, [shared])!)
        .Cast<System.Runtime.CompilerServices.ITuple>()
        .Select(span => shared.Substring((int)span[0]!, (int)span[1]!))
);
if (found != "GPS:Base:1:-2.5:3:|GPS:Mine:4:5:6:#FF75C9F1:")
    throw new InvalidOperationException("Unexpected GPS highlights: " + found);
Console.WriteLine("PASS GPS coordinates to highlight, plain and colored");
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

// Steam's gray "?" stands for no avatar (SE-2102): NPC bots and players
// without one get the initials tile. Read Steam's own pictures, if installed.
var placeholder = avatarType.GetMethod(
    "IsSteamPlaceholder",
    BindingFlags.Static | BindingFlags.NonPublic
)!;
bool IsPlaceholder(byte[] rgba, int size) => (bool)placeholder.Invoke(null, [rgba, size])!;

var steamFolder = new[]
{
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".steam/steam"),
    @"C:\Program Files (x86)\Steam",
}.FirstOrDefault(folder => File.Exists(Path.Combine(folder, "graphics/avatar_184blank.png")));
if (steamFolder == null)
    Console.WriteLine("SKIP Steam's blank avatars: no Steam install found");
else
{
    foreach (var size in new[] { 32, 64, 184 })
    {
        var (rgba, width) = Png.Read(Path.Combine(steamFolder, $"graphics/avatar_{size}blank.png"));
        if (width != size || !IsPlaceholder(rgba, width))
            throw new InvalidOperationException(
                $"Steam's {size}px blank avatar was not recognized."
            );
        Console.WriteLine($"PASS Steam's {size}px blank avatar falls back to initials");
    }
    var cache = Path.Combine(steamFolder, "config/avatarcache");
    foreach (var file in Directory.Exists(cache) ? Directory.GetFiles(cache, "*.png") : [])
    {
        var (rgba, width) = Png.Read(file);
        if (IsPlaceholder(rgba, width))
            throw new InvalidOperationException($"Real avatar {file} was taken for Steam's blank.");
        Console.WriteLine($"PASS real avatar {Path.GetFileName(file)} is kept");
    }
}

foreach (var size in new[] { 32, 64, 184 })
{
    var plain = new byte[size * size * 4];
    for (var index = 0; index < plain.Length; index++)
        plain[index] = (byte)(index % 4 == 3 ? 255 : 34);
    if (IsPlaceholder(plain, size))
        throw new InvalidOperationException(
            $"A plain dark {size}px avatar was taken for Steam's blank."
        );
}
Console.WriteLine("PASS a plain dark gray avatar is kept");

// SE-2259: Side Chat input history (DIS-0131), HUD fade (DIS-0130) and
// replies to chat commands (DIS-0136).
var hidden = BindingFlags.Instance | BindingFlags.NonPublic;
var hiddenStatic = BindingFlags.Static | BindingFlags.NonPublic;
void Expect<T>(T actual, T wanted, string what)
{
    if (!EqualityComparer<T>.Default.Equals(actual, wanted))
        throw new InvalidOperationException($"{what}: got {actual}, wanted {wanted}");
}

var inputs = plugin.GetType("ClientPlugin.Comms.ChatInputHistory", true)!;
var history = Activator.CreateInstance(inputs, nonPublic: true)!;
void Push(string text) => inputs.GetMethod("Push", hidden)!.Invoke(history, [text]);
string? Older(string current) =>
    (string?)inputs.GetMethod("Older", hidden)!.Invoke(history, [current]);
string? Newer() => (string?)inputs.GetMethod("Newer", hidden)!.Invoke(history, []);
Expect(Older(""), null, "Up with nothing sent");
foreach (var text in new[] { "hello", "!help", "   ", "bye" })
    Push(text);
Expect(Older("typing"), "bye", "first Up");
Expect(Older("bye"), "!help", "second Up");
Expect(Older("!help"), "hello", "third Up");
Expect(Older("hello"), null, "Up at the oldest");
Expect(Newer(), "!help", "Down");
Expect(Newer(), "bye", "Down to the latest");
Expect(Newer(), "typing", "Down past the latest restores the draft");
Expect(Newer(), null, "Down while not browsing");
Older("x");
inputs.GetMethod("Edited", hidden)!.Invoke(history, []);
Expect(Older("edited"), "bye", "Up after editing a recalled message");
for (var index = 0; index < 25; index++)
    Push("m" + index);
string? oldest = null;
for (var step = 0; step < 30 && Older("") is { } text; step++)
    oldest = text;
Expect(oldest, "m5", "oldest of the last 20 messages");
Console.WriteLine("PASS Up and Down recall the last 20 sent messages and the unsent draft");

var fadeNext = plugin.GetType("ClientPlugin.Comms.HudFade", true)!.GetMethod("Next", hiddenStatic)!;
float Fade(float alpha, int idle) => (float)fadeNext.Invoke(null, [alpha, idle, 10000f])!;
Expect(Fade(1f, 9999), 1f, "alpha before the fade-out time");
Expect(Fade(1f, 10001), 0.99f, "alpha one frame into the fade");
Expect(Fade(0.005f, 20000), 0f, "alpha at the end of the fade");
Expect(Fade(0.4f, 0), 1f, "alpha after a new message");
Console.WriteLine("PASS the HUD transcript fades after the stock chat's fade-out time");

var entryType = plugin.GetType("ClientPlugin.Comms.ChatEntry", true)!;
var channelType = entryType.GetProperty("Channel")!.PropertyType;
var start = new DateTime(2026, 12, 4, 18, 0, 0, DateTimeKind.Utc);
object Entry(
    string channel,
    long sender,
    long target,
    string text,
    double seconds,
    bool local = false
)
{
    var entry = Activator.CreateInstance(entryType)!;
    entryType.GetProperty("Channel")!.SetValue(entry, Enum.Parse(channelType, channel));
    entryType.GetProperty("Sender")!.SetValue(entry, sender);
    entryType.GetProperty("Target")!.SetValue(entry, target);
    entryType.GetProperty("Text")!.SetValue(entry, text);
    entryType.GetProperty("Timestamp")!.SetValue(entry, start.AddSeconds(seconds));
    entryType.GetProperty("IsLocal", hidden)!.SetValue(entry, local);
    return entry;
}
string EntryText(object entry) => (string)entryType.GetProperty("Text")!.GetValue(entry)!;

var repliesType = plugin.GetType("ClientPlugin.Comms.CommandReplies", true)!;
var isCommand = repliesType.GetMethod("IsCommand", hiddenStatic)!;
foreach (
    var (text, wanted) in new[]
    {
        ("!help", true),
        ("/gps", true),
        ("  !oct status", true),
        ("hello", false),
        ("!", false),
        ("/w Bob hi", false),
        ("/g hi", false),
        ("/f", false),
    }
)
    Expect((bool)isCommand.Invoke(null, [text])!, wanted, $"IsCommand({text})");
Console.WriteLine("PASS commands are told from chat and from the game's channel commands");

// Quick Chat sent "/f secret" as it was typed, to everyone on the Global tab.
var channelCommand = plugin.GetType("ClientPlugin.Comms.ChannelCommand", true)!;
var parseChannel = channelCommand.GetMethod("TryParse", hiddenStatic)!;
foreach (
    var (text, wanted) in new[]
    {
        ("/f", "Faction:"),
        ("/f secret", "Faction:secret"),
        ("  /f  two words ", "Faction:two words"),
        ("/f\none\ntwo", "Faction:one\ntwo"),
        ("/f !help", "Faction:!help"),
        ("/g hi", "Global:hi"),
        ("/w Bob hi", "Direct:Bob hi"),
        ("/w", "Direct:"),
        ("/fly", ""),
        ("/F secret", ""),
        ("say /f hi", ""),
        ("hello", ""),
        ("  ", ""),
        ("", ""),
    }
)
{
    object?[] arguments = [text, null, null];
    var parsed = (bool)parseChannel.Invoke(null, arguments)!;
    Expect(parsed ? $"{arguments[1]}:{arguments[2]}" : "", wanted, $"channel command {text}");
}
var matchName = channelCommand.GetMethod("MatchName", hiddenStatic)!;
string[] online = ["Bob", "Bob Ross", "Nera"];
foreach (
    var (rest, wanted) in new[]
    {
        ("Bob hi", "Bob:hi"),
        ("Bob", "Bob:"),
        ("Bob Ross hi there", "Bob Ross:hi there"),
        ("Bob Rossi hi", "Bob:Rossi hi"),
        ("\"Bob\" Ross is late", "Bob:Ross is late"),
        ("\"Bob Ross\"", "Bob Ross:"),
        ("Bobby hi", ":"),
        ("bob hi", ":"),
        ("\"Bobby\" hi", ":hi"),
        ("", ":"),
    }
)
{
    object?[] arguments = [rest, online, null];
    var name = (string?)matchName.Invoke(null, arguments);
    Expect($"{name}:{arguments[2]}", wanted, $"/w {rest}");
}
Console.WriteLine("PASS /g, /f and /w name their channel, recipient and message");

// DIS-0172: a line break in a command hung Build Info's /bi parser.
var forSending = repliesType.GetMethod("ForSending", hiddenStatic)!;
foreach (
    var (text, wanted) in new[]
    {
        ("/bi cn", "/bi cn"),
        ("/bi cn\n", "/bi cn"),
        ("/bi cn\r\n", "/bi cn"),
        ("/bi\ncn", "/bi cn"),
        ("\n/bi cn", "/bi cn"),
        ("!oct\n\nstatus", "!oct status"),
        ("hello\nthere", "hello\nthere"),
        ("/w Bob hi\nthere", "/w Bob hi\nthere"),
    }
)
    Expect((string)forSending.Invoke(null, [text])!, wanted, $"ForSending({text})");
Console.WriteLine("PASS commands are sent on one line, chat keeps its line breaks");

// SE-2814: an Enter tap inside one long frame shows only as its '\r' character.
var inputType = Type.GetType("VRage.Input.IMyInput, VRage.Input", true)!;
var enterPressed = plugin
    .GetType("ClientPlugin.Comms.EnterKey", true)!
    .GetMethod("Pressed", hiddenStatic)!;
var textInputType = inputType.GetProperty("TextInput")!.PropertyType;
bool Enter(bool newPress, bool held, bool was, string text)
{
    var input = DispatchProxy.Create(inputType, typeof(FakeInput));
    var fake = (FakeInput)input;
    fake.Results["IsNewKeyPressed"] = newPress;
    fake.Results["IsKeyPress"] = held;
    fake.Results["WasKeyPress"] = was;
    fake.Results["get_TextInput"] = Activator.CreateInstance(textInputType, text.ToList())!;
    return (bool)enterPressed.Invoke(null, [input])!;
}
Expect(Enter(true, true, false, ""), true, "Enter key press");
Expect(Enter(false, false, false, "\r"), true, "Enter tap seen only as its character");
Expect(Enter(false, true, false, "\r"), false, "Enter character while the key is held");
Expect(Enter(false, false, true, "\r"), false, "Enter character after the key press frame");
Expect(Enter(false, false, false, "\n"), true, "Ctrl+Enter tap seen only as its character");
Expect(Enter(false, false, false, "a"), false, "other typed characters");
Expect(Enter(false, false, false, ""), false, "no input");
var enterRepeated = plugin
    .GetType("ClientPlugin.Comms.EnterKey", true)!
    .GetMethod("Repeated", hiddenStatic)!;
bool Repeat(bool newPress, bool held, bool was, string text)
{
    var input = DispatchProxy.Create(inputType, typeof(FakeInput));
    var fake = (FakeInput)input;
    fake.Results["IsNewKeyPressed"] = newPress;
    fake.Results["IsKeyPress"] = held;
    fake.Results["WasKeyPress"] = was;
    fake.Results["get_TextInput"] = Activator.CreateInstance(textInputType, text.ToList())!;
    return (bool)enterRepeated.Invoke(null, [input])!;
}
Expect(Repeat(false, true, true, "\r"), true, "key repeat while Enter is held");
Expect(Repeat(false, false, true, "\r"), true, "Enter character a frame after the press");
Expect(Repeat(true, true, false, "\r"), false, "the press itself");
Expect(Repeat(false, false, false, "\r"), false, "a missed press");
Expect(Repeat(false, true, true, "a"), false, "other characters while Enter is held");
Console.WriteLine("PASS Enter sends even when only its character reaches the frame");
Console.WriteLine("PASS late or repeated Enter characters are not line breaks where Enter sends");

object NewReplies() => Activator.CreateInstance(repliesType, nonPublic: true)!;
void Remember(object replies, object command) =>
    repliesType.GetMethod("Remember", hidden)!.Invoke(replies, [command]);
bool Pair(object replies, object reply) =>
    (bool)repliesType.GetMethod("TryPair", hidden)!.Invoke(replies, [reply])!;
object? CommandOf(object replies, object reply) =>
    repliesType.GetMethod("CommandOf", hidden)!.Invoke(replies, [reply]);
string Arrange(object replies, params object[] ordered)
{
    var list = Array.CreateInstance(entryType, ordered.Length);
    Array.Copy(ordered, list, ordered.Length);
    var arranged = (System.Collections.IEnumerable)
        repliesType.GetMethod("Arrange", hidden)!.Invoke(replies, [list])!;
    return string.Join(" | ", arranged.Cast<object>().Select(EntryText));
}

const long me = 1,
    mate = 2,
    faction = 77;
var replies = NewReplies();
var command = Entry("Faction", me, faction, "!grids", 0, local: true);
Remember(replies, command);
var mateLine = Entry("Faction", mate, faction, "on my way", 1);
var reply1 = Entry("GlobalScripted", 0, 0, "Grids: 3", 2);
var reply2 = Entry("GlobalScripted", 0, 0, "Total PCU: 1200", 3);
var late = Entry("GlobalScripted", 0, 0, "Restarting server in 5 minutes", 12);
Expect(Pair(replies, reply1), true, "reply 2 s after the command");
Expect(Pair(replies, reply2), true, "second reply line");
Expect(Pair(replies, late), false, "message 12 s after the command");
Expect(
    Arrange(replies, command, mateLine, reply1, reply2),
    "!grids | Grids: 3 | Total PCU: 1200 | on my way",
    "replies right below the command"
);
var echo = Entry("Faction", me, faction, "!grids", 0.4);
Expect(
    Arrange(replies, command, echo, mateLine, reply1, reply2),
    "!grids | Grids: 3 | Total PCU: 1200 | on my way",
    "the server's copy of the command replaces the local one"
);
Expect(
    Arrange(replies, mateLine, reply1),
    "on my way | Grids: 3",
    "a reply stays in place when its command is not in the view"
);

var two = NewReplies();
var first = Entry("Faction", me, faction, "!help", 0, local: true);
var second = Entry("Global", me, 0, "!motd", 5, local: true);
var toFirst = Entry("GlobalScripted", 0, 0, "Commands: ...", 3);
var toSecond = Entry("GlobalScripted", 0, 0, "Welcome", 6);
Remember(two, first);
Pair(two, toFirst);
Remember(two, second);
Pair(two, toSecond);
Expect(CommandOf(two, toFirst), first, "reply before the next command");
Expect(CommandOf(two, toSecond), second, "reply after the next command");
Console.WriteLine("PASS server replies follow the command they answer, in its conversation");

// SE-2884: Build Vision's hook took every chat line while its peek menu was
// stuck open under the Terminal, so a whisper with a GPS never went out.
var claim = plugin
    .GetType("ClientPlugin.Comms.ModChatHooks", true)!
    .GetMethod("Claim", hiddenStatic)!;
var calls = new List<string>();
(string, Func<string, bool>) Hook(string name, Func<string, bool> takes) =>
    (
        name,
        text =>
        {
            calls.Add($"{name}:{text}");
            return takes(text);
        }
    );
var stuckMenu = Hook("menu", _ => true);
var helpCommand = Hook("help", text => text == ".help");
var brokenProbe = Hook(
    "broken",
    text => text == "hi" ? true : throw new InvalidOperationException()
);
const string whisper = "I'm next to your ship: GPS:Viktor #1:1:2:3:#FF75C9F1:";
foreach (
    var (text, hooks, taken, ignored) in new[]
    {
        (whisper, new[] { stuckMenu }, false, "menu"),
        (whisper, new[] { helpCommand }, false, ""),
        (".help", new[] { helpCommand }, true, ""),
        (".help", new[] { stuckMenu, helpCommand }, true, "menu"),
        ("hi", new[] { brokenProbe }, true, ""),
    }
)
{
    calls.Clear();
    var result = claim.Invoke(null, [text, hooks.ToList()])!;
    var (gotTaken, gotIgnored) = ((bool, List<string>))result;
    Expect(gotTaken, taken, $"Claim({text}) taken");
    Expect(string.Join(",", gotIgnored), ignored, $"Claim({text}) ignored");
    Expect(
        calls.Count(call => call.EndsWith(":" + text)),
        hooks.Length,
        $"Claim({text}) runs every hook once"
    );
}
Console.WriteLine("PASS a hook that takes every chat line does not stop a message in the Terminal");

// Enough of PNG for Steam's avatars: 8 bits per channel, palette, gray,
// RGB or RGBA, not interlaced.
static class Png
{
    internal static (byte[] Rgba, int Width) Read(string path)
    {
        var data = File.ReadAllBytes(path);
        int Int(int at) => data[at] << 24 | data[at + 1] << 16 | data[at + 2] << 8 | data[at + 3];
        int width = 0,
            height = 0,
            type = 0;
        byte[] palette = [],
            alpha = [];
        var packed = new MemoryStream();
        for (var at = 8; at < data.Length; )
        {
            var length = Int(at);
            var chunk = System.Text.Encoding.ASCII.GetString(data, at + 4, 4);
            var body = data.AsSpan(at + 8, length);
            switch (chunk)
            {
                case "IHDR":
                    (width, height, type) = (Int(at + 8), Int(at + 12), body[9]);
                    if (body[8] != 8 || body[12] != 0)
                        throw new NotSupportedException($"{path}: not 8-bit, or interlaced");
                    break;
                case "PLTE":
                    palette = body.ToArray();
                    break;
                case "tRNS":
                    alpha = body.ToArray();
                    break;
                case "IDAT":
                    packed.Write(body);
                    break;
            }
            at += 12 + length;
        }

        var channels = type switch
        {
            0 or 3 => 1,
            2 => 3,
            6 => 4,
            _ => throw new NotSupportedException($"{path}: color type {type}"),
        };
        packed.Position = 0;
        var raw = new MemoryStream();
        new System.IO.Compression.ZLibStream(
            packed,
            System.IO.Compression.CompressionMode.Decompress
        ).CopyTo(raw);
        var bytes = raw.ToArray();
        var stride = width * channels;
        var pixels = new byte[height * stride];
        for (var y = 0; y < height; y++)
        {
            var filter = bytes[y * (stride + 1)];
            for (var x = 0; x < stride; x++)
            {
                var value = bytes[y * (stride + 1) + 1 + x];
                int left = x >= channels ? pixels[y * stride + x - channels] : 0,
                    up = y > 0 ? pixels[(y - 1) * stride + x] : 0,
                    corner = x >= channels && y > 0 ? pixels[(y - 1) * stride + x - channels] : 0;
                var p = left + up - corner;
                var paeth =
                    Math.Abs(p - left) <= Math.Abs(p - up)
                    && Math.Abs(p - left) <= Math.Abs(p - corner)
                        ? left
                    : Math.Abs(p - up) <= Math.Abs(p - corner) ? up
                    : corner;
                pixels[y * stride + x] = (byte)(
                    value
                    + filter switch
                    {
                        1 => left,
                        2 => up,
                        3 => (left + up) / 2,
                        4 => paeth,
                        _ => 0,
                    }
                );
            }
        }

        var rgba = new byte[width * height * 4];
        for (var index = 0; index < width * height; index++)
        {
            var source = pixels.AsSpan(index * channels, channels);
            var target = rgba.AsSpan(index * 4, 4);
            switch (type)
            {
                case 3:
                    palette.AsSpan(source[0] * 3, 3).CopyTo(target);
                    target[3] = source[0] < alpha.Length ? alpha[source[0]] : (byte)255;
                    break;
                case 0:
                    target[0] = target[1] = target[2] = source[0];
                    target[3] = 255;
                    break;
                case 2:
                    source.CopyTo(target);
                    target[3] = 255;
                    break;
                default:
                    source.CopyTo(target);
                    break;
            }
        }
        return (rgba, width);
    }
}

// Answers IMyInput calls from a table, default values for the rest.
public class FakeInput : DispatchProxy
{
    public Dictionary<string, object> Results { get; } = new();

    protected override object? Invoke(MethodInfo? method, object?[]? args) =>
        Results.TryGetValue(method!.Name, out var result) ? result
        : method.ReturnType.IsValueType && method.ReturnType != typeof(void)
            ? Activator.CreateInstance(method.ReturnType)
        : null;
}
