using System;
using System.Reflection;
using ClientPlugin.Comms;
using ClientPlugin.Organizer;
using ClientPlugin.Settings;
using ClientPlugin.Settings.Layouts;
using HarmonyLib;
using Sandbox.Graphics.GUI;
using VRage.Plugins;

// Define assembly version when compiled by Pulsar
#if !LOCAL_BUILD
[assembly: AssemblyVersion("1.4.5")]
[assembly: AssemblyFileVersion("1.4.5")]

#endif

namespace ClientPlugin
{
    // ReSharper disable once UnusedType.Global
    // ReSharper disable once ClassNeverInstantiated.Global
    public class Plugin : IPlugin
    {
        public const string Name = "BetterTerminal";
        public static Plugin Instance { get; private set; }
        private SettingsGenerator settingsGenerator;

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining
        )]
        public void Init(object gameInstance)
        {
            Instance = this;
            CommsFeature.Initialize();
            Instance.settingsGenerator = new SettingsGenerator();

            Harmony harmony = new Harmony(Name);
            harmony.PatchAll(Assembly.GetExecutingAssembly());
        }

        public void Dispose()
        {
            CommsFeature.Shutdown();
            Instance = null;
        }

        public void Update()
        {
            OrganizerCommands.Update();
            CommsFeature.Update();
        }

        // ReSharper disable once UnusedMember.Global
        public void OpenConfigDialog()
        {
            Instance.settingsGenerator.SetLayout<Simple>();
            MyGuiSandbox.AddScreen(Instance.settingsGenerator.Dialog);
        }

        //TODO: Uncomment and use this method to load asset files
        /*public void LoadAssets(string folder)
        {

        }*/
    }
}
