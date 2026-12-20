using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace BeltOverpass
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency("xiaoye97.LDBTool", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "TatAkat153.BeltOverpass";
        public const string PluginName = "Belt Overpass";
        public const string PluginVersion = "1.5.0";
        public const string GameVersion = "0.10.35.29659";

        internal static Plugin Instance { get; private set; }
        internal static ManualLogSource Log { get; private set; }
        internal static ConfigEntry<KeyboardShortcut> SearchHotkey { get; private set; }
        internal static ConfigEntry<KeyboardShortcut> ClearHotkey { get; private set; }
        internal static ConfigEntry<bool> AutoTryOnCollision { get; private set; }
        internal static ConfigEntry<bool> PreferLower { get; private set; }
        internal static ConfigEntry<bool> LateralAvoidance { get; private set; }
        internal static ConfigEntry<float> MaxRaiseHeight { get; private set; }
        internal static ConfigEntry<float> MaxLowerHeight { get; private set; }
        internal static ConfigEntry<float> MaxSlope { get; private set; }
        internal static ConfigEntry<int> MaxLateralCells { get; private set; }
        internal static ConfigEntry<int> MaxColumnShift { get; private set; }
        internal static ConfigEntry<int> MaxCandidatesPerPath { get; private set; }
        internal static ConfigEntry<bool> ShowStatus { get; private set; }
        internal static ConfigEntry<bool> VerboseDiagnostics { get; private set; }

        private Harmony _harmony;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            SearchHotkey = Config.Bind("Controls", "Search hotkey",
                new KeyboardShortcut(KeyCode.C, KeyCode.LeftAlt),
                "快捷键：在传送带路径因建筑碰撞而无效时，寻找并应用局部升降立交。默认 LeftAlt+C。按一次先尝试垂直上下、必要时左右避障（已解锁垂直建造科技时），0.35 秒内连按两次强制使用斜坡。 / Hotkey: find a local bypass for a blocked belt path. One press tries a square vertical route, then a sideways bypass when the vertical construction tech is unlocked; a double press forces ramps.");
            ClearHotkey = Config.Bind("Controls", "Restore original height hotkey",
                new KeyboardShortcut(KeyCode.R, KeyCode.LeftAlt, KeyCode.LeftShift),
                "恢复当前路径的原始高度。默认 LeftAlt+LeftShift+R。 / Restore the original belt profile.");
            AutoTryOnCollision = Config.Bind("Behavior", "Auto try on collision", false,
                "开启后，检测到机器碰撞时自动尝试一次；失败后不会在同一路径上反复搜索。 / Automatically try once when a building collision is detected.");
            PreferLower = Config.Bind("Behavior", "Prefer lower on equal cost", false,
                "默认 false：先自动向上找，上升无解或成本明显更高时再尝试下降；开启后同代价优先下降。 / false starts with raising and tries lowering when needed; true prefers lowering on equal cost.");
            LateralAvoidance = Config.Bind("Behavior", "Try sideways avoidance", true,
                "垂直方案验证后继续尝试左右避障；只有左右偏移比垂直升高更短时才采用。 / After a verified vertical route, also try a sideways bypass and keep it only when its offset is shorter than the climb.");
            MaxRaiseHeight = Config.Bind("Limits", "Maximum raise (height levels)", 12f,
                new ConfigDescription("相对当前路径最多升高多少个原版高度格；支持半格，实际还受科技与游戏高度上限约束。", new AcceptableValueRange<float>(0.5f, 48f)));
            MaxLowerHeight = Config.Bind("Limits", "Maximum lower (height levels)", 6f,
                new ConfigDescription("相对当前路径最多降低多少个原版高度格；不能低于地表、地基或已有端口。", new AcceptableValueRange<float>(0.5f, 12f)));
            MaxSlope = Config.Bind("Limits", "Maximum slope", 0.78f,
                new ConfigDescription("规划器使用的保守坡度（高度差/水平距离）。原版未解锁陡坡时硬上限约为 0.8；解锁后仍以原版检查为准。", new AcceptableValueRange<float>(0.2f, 4f)));
            MaxLateralCells = Config.Bind("Limits", "Maximum sideways offset (cells)", 6,
                new ConfigDescription("左右避障最多偏移多少格。", new AcceptableValueRange<int>(1, 12)));
            MaxColumnShift = Config.Bind("Limits", "Maximum column shift (nodes)", 4,
                new ConfigDescription("升降位置被挡时，竖柱最多往外挪几格。", new AcceptableValueRange<int>(0, 8)));
            MaxCandidatesPerPath = Config.Bind("Performance", "Maximum candidates per path", 72,
                new ConfigDescription("同一路径最多验证多少个高度候选，每帧最多验证一个。", new AcceptableValueRange<int>(8, 240)));
            ShowStatus = Config.Bind("Interface", "Show compact status", true,
                "在传送带建造提示后显示 Belt Overpass 状态。 / Show a compact status on the belt build cursor.");
            VerboseDiagnostics = Config.Bind("Diagnostics", "Verbose logging", false,
                "仅在排查问题时记录详细候选失败原因。 / Log detailed candidate rejection reasons for troubleshooting.");

            _harmony = new Harmony(PluginGuid);
            _harmony.PatchAll(typeof(Plugin).Assembly);
            Log.LogInfo($"Belt Overpass {PluginVersion} loaded. Search: {SearchHotkey.Value}; restore: {ClearHotkey.Value}. LDBTool is optional.");
        }

        private void Update()
        {
            OverpassController.Update();
        }

        private void OnGUI()
        {
            OverpassController.OnGUI();
        }

        internal static void Diagnostic(string message)
        {
            if (VerboseDiagnostics != null && VerboseDiagnostics.Value)
                Log.LogDebug(message);
        }

        private void OnDestroy()
        {
            _harmony?.UnpatchSelf();
            OverpassController.ResetAll();
            if (Instance == this) Instance = null;
        }
    }
}
