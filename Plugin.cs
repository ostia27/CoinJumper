using BepInEx;
using HarmonyLib;
using CoinJumper.Patches;

namespace CoinJumper;

[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
[BepInDependency("com.eternalUnion.pluginConfigurator", BepInDependency.DependencyFlags.SoftDependency)]
public class Plugin : BaseUnityPlugin
{
    public static float BounceMultiplierValue = 1f;
    public static bool SoundOnValue = true;
    public static bool FlashOnValue = false;
    public static int MaxBouncesValue = 0; // 0 = unlimited
    
    
    private static readonly Harmony Harmony = new(MyPluginInfo.PLUGIN_GUID);

    private void Awake()
    {
        Harmony.PatchAll(typeof(CoinPatch));
        if (BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("com.eternalUnion.pluginConfigurator"))
            ConfigSetup.Init();
    }
}

internal static class ConfigSetup
{
    internal static void Init()
    {
        var config = PluginConfig.API.PluginConfigurator.Create(MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_GUID);

        var iconPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? string.Empty, "icon.png");
        config.SetIconWithURL($"file://{iconPath}");
        
        var bounce = new PluginConfig.API.Fields.FloatSliderField(config.rootPanel, "Bouncy", "bouncy", new(0, 2), 1f, 1);
        var sound = new PluginConfig.API.Fields.BoolField(config.rootPanel, "Sound", "sound_on", false);
        var maxBounces = new PluginConfig.API.Fields.IntField(config.rootPanel, "Max Bounces (0 = unlimited)", "max_bounces", 0);
        var flash = new PluginConfig.API.Fields.BoolField(config.rootPanel, "Flash", "flasg", true);
        
        bounce.onValueChange += e => Plugin.BounceMultiplierValue = e.newValue;
        sound.onValueChange += e => Plugin.SoundOnValue = e.value;
        maxBounces.onValueChange += e => Plugin.MaxBouncesValue = e.value;
        flash.onValueChange += e => Plugin.FlashOnValue = e.value;
        
        Plugin.FlashOnValue = flash.value;
        Plugin.BounceMultiplierValue = bounce.value;
        Plugin.SoundOnValue = sound.value;
        Plugin.MaxBouncesValue = maxBounces.value;
    }
}
