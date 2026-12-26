using System;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using GOS2Improve.Modules;

namespace GOS2Improve
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class GOS2ImprovePlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.gos2improve.plugin";
        public const string PluginName = "GOS2 Improve";
        public const string PluginVersion = "1.3.0";

        internal static GOS2ImprovePlugin Instance;
        internal static ManualLogSource Log;
        internal static Harmony HarmonyInstance;

        // Stage 0: Save Isolation & Telemetry
        internal static ConfigEntry<bool> EnableSaveIsolation;
        internal static ConfigEntry<string> IsolatedSaveSubdir;
        internal static ConfigEntry<bool> EnableTelemetry;
        internal static ConfigEntry<string> TelemetryBuildTag;
        internal static ConfigEntry<string> TelemetryCaseId;
        internal static ConfigEntry<string> TelemetryOutputDir;

        // Stage 1: P0 Story Boundary & Callback Fixes
        internal static ConfigEntry<bool> EnableStoryBoundaryFix;
        internal static ConfigEntry<bool> FixScript00606Right2;
        internal static ConfigEntry<bool> FixScript00902OffMesageBacks;
        internal static ConfigEntry<bool> TrimVectorWhitespace;

        // Stage 2: P1 Sprite Cache, Preload & Typewriter
        internal static ConfigEntry<bool> EnableSpriteCache;
        internal static ConfigEntry<bool> EnablePreload;
        internal static ConfigEntry<int> SceneCacheBudgetMiB;
        internal static ConfigEntry<int> PreloadBudgetMiB;
        internal static ConfigEntry<int> PreloadLookaheadBlocks;
        internal static ConfigEntry<bool> EnableTypewriterOpt;
        internal static ConfigEntry<float> TypewriterCharInterval;

        // Stage 2b: Async Scene Load & Transition Speed Acceleration
        internal static ConfigEntry<bool> EnableSceneLoadOpt;
        internal static ConfigEntry<bool> EnableOpPreloadIntro;
        internal static ConfigEntry<bool> EnableTransitionSpeedOpt;
        internal static ConfigEntry<float> TransitionSpeedMultiplier;

        // Stage 4: High-Frequency Logic Optimizations
        internal static ConfigEntry<bool> EnablePlayerOpt;
        internal static ConfigEntry<bool> EnableCollisionOpt;
        internal static ConfigEntry<bool> EnableCursorOpt;
        internal static ConfigEntry<bool> EnableBoss011Opt;

        // Stage 4b: Gameplay QoL & Combat Input Fixes
        internal static ConfigEntry<bool> ShowPlayerHitbox;
        internal static ConfigEntry<bool> EnableShiftBurstFix;

        internal static string ActiveSwitchProfile;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            BindConfigs();
            ActiveSwitchProfile = BuildSwitchProfile();

            HarmonyInstance = new Harmony(PluginGuid);

            if (EnableSaveIsolation.Value)
            {
                SaveIsolationModule.Initialize(HarmonyInstance);
            }

            if (EnableTelemetry.Value)
            {
                TelemetryModule.Initialize(gameObject);
            }

            if (EnableStoryBoundaryFix.Value)
            {
                StoryBoundaryModule.Initialize(HarmonyInstance);
            }

            if (EnableSpriteCache.Value || EnablePreload.Value)
            {
                StoryCacheModule.Initialize(HarmonyInstance);
            }

            if (EnableTypewriterOpt.Value)
            {
                TypewriterModule.Initialize(HarmonyInstance);
            }

            if (EnableSceneLoadOpt.Value || EnableOpPreloadIntro.Value)
            {
                SceneLoadOptModule.Initialize(HarmonyInstance);
            }

            if (EnableTransitionSpeedOpt.Value)
            {
                TransitionSpeedModule.Initialize(HarmonyInstance);
            }

            if (EnablePlayerOpt.Value || EnableCollisionOpt.Value || EnableCursorOpt.Value || EnableBoss011Opt.Value)
            {
                LogicOptModule.Initialize(HarmonyInstance);
            }

            HitboxDisplayModule.Initialize(HarmonyInstance);

            if (EnableShiftBurstFix.Value)
            {
                ShiftBurstFixModule.Initialize(HarmonyInstance);
            }

            Log.LogInfo(string.Format("[GOS2Improve v{0}] Initialized. Profile: {1}", PluginVersion, ActiveSwitchProfile));
        }

        private void BindConfigs()
        {
            EnableSaveIsolation = Config.Bind("Stage0_Isolation", "EnableSaveIsolation", true,
                "Redirect EasySave3 persistentDataPath into a local isolated folder under the game directory.");
            IsolatedSaveSubdir = Config.Bind("Stage0_Isolation", "IsolatedSaveSubdir", "GOS2_IsolatedSave",
                "Subdirectory under the game root used for isolated test saves.");

            EnableTelemetry = Config.Bind("Stage0_Telemetry", "EnableTelemetry", false,
                "Enable low-overhead in-memory frame interval, load, GC, and memory recording.");
            TelemetryBuildTag = Config.Bind("Stage0_Telemetry", "BuildTag", "dev",
                "Version label written to benchmark CSV output.");
            TelemetryCaseId = Config.Bind("Stage0_Telemetry", "CaseId", "AUTO",
                "Acceptance test case ID (e.g. S01, P01, P02).");
            TelemetryOutputDir = Config.Bind("Stage0_Telemetry", "OutputDir", "GOS2_BenchLogs",
                "Directory (relative to game root or absolute) where benchmark CSVs are flushed on scene exit.");

            EnableStoryBoundaryFix = Config.Bind("Stage1_StoryBoundary", "EnableStoryBoundaryFix", true,
                "Fix empty-line Substring(0,1), EOF indexing, duplicate NextScene/GotoTitle transitions, and stale callbacks.");
            FixScript00606Right2 = Config.Bind("Stage1_StoryBoundary", "FixScript00606Right2", true,
                "Fix 01_intro/006_06 line 203 '@Right2:Delete' typo -> '@Vector:Right2'.");
            FixScript00902OffMesageBacks = Config.Bind("Stage1_StoryBoundary", "FixScript00902OffMesageBacks", true,
                "Map 01_intro/009_02 line 323 '@Event:OffMesageBacks' -> 'OffMesageBack'.");
            TrimVectorWhitespace = Config.Bind("Stage1_StoryBoundary", "TrimVectorWhitespace", true,
                "Trim trailing spaces (including fullwidth U+3000) in @Vector commands.");

            EnableSpriteCache = Config.Bind("Stage2_StoryCache", "EnableSpriteCache", true,
                "Cache Texture2D and created Sprites per scene with LRU eviction and pinned visible slots.");
            EnablePreload = Config.Bind("Stage2_StoryCache", "EnablePreload", true,
                "Asynchronously preload upcoming dialogue portraits within preload budget (never across branches).");
            SceneCacheBudgetMiB = Config.Bind("Stage2_StoryCache", "SceneCacheBudgetMiB", 64,
                "Soft memory budget in MiB for per-scene Texture/Sprite cache.");
            PreloadBudgetMiB = Config.Bind("Stage2_StoryCache", "PreloadBudgetMiB", 16,
                "Soft memory budget in MiB for lookahead preloaded textures.");
            PreloadLookaheadBlocks = Config.Bind("Stage2_StoryCache", "PreloadLookaheadBlocks", 2,
                "Number of upcoming dialogue blocks to scan for lookahead preload.");
            EnableTypewriterOpt = Config.Bind("Stage2_StoryCache", "EnableTypewriterOpt", true,
                "Replace per-character WaitForSeconds(0.03f) allocations with zero-GC deltaTime accumulator.");
            TypewriterCharInterval = Config.Bind("Stage2_StoryCache", "TypewriterCharInterval", 0.03f,
                "Seconds per character for typewriter display (matches original 0.03f).");

            EnableSceneLoadOpt = Config.Bind("Stage2_SceneLoad", "EnableSceneLoadOpt", true,
                "Raise backgroundLoadingPriority to High and uncap VSync during LoadData loading screens.");
            EnableOpPreloadIntro = Config.Bind("Stage2_SceneLoad", "EnableOpPreloadIntro", false,
                "Optional: pre-warm 003_Intro during 003_Op (disabled by default since AudioClip streaming makes scene loads fast without extra RAM).");
            EnableTransitionSpeedOpt = Config.Bind("Stage2_SceneLoad", "EnableTransitionSpeedOpt", true,
                "Accelerate fade-in / fade-out transition animations and paired Invoke delays synchronously.");
            TransitionSpeedMultiplier = Config.Bind("Stage2_SceneLoad", "TransitionSpeedMultiplier", 2.8f,
                "Speed multiplier for fade-in / fade-out transitions and victory/title-call waits (1.0 = stock, 2.8 = fast & crisp).");

            EnablePlayerOpt = Config.Bind("Stage4_LogicOpt", "EnablePlayerOpt", true,
                "Cache Transform.Find lookups and guard redundant SetActive/enabled calls in PlayerController.Update.");
            EnableCollisionOpt = Config.Bind("Stage4_LogicOpt", "EnableCollisionOpt", true,
                "Replace 66 Component.tag string allocations with CompareTag in PlayerCollisionController.OnTriggerStay2D.");
            EnableCursorOpt = Config.Bind("Stage4_LogicOpt", "EnableCursorOpt", true,
                "Cache active scene name and GameObject.Find('GameSystem') in CursorController.Update.");
            EnableBoss011Opt = Config.Bind("Stage4_LogicOpt", "EnableBoss011Opt", true,
                "Cache lookups in Boss011Controller.Update while strictly preserving RNG order and attack timings.");

            ShowPlayerHitbox = Config.Bind("Stage4_GameplayQoL", "ShowPlayerHitbox", true,
                "Display an orange exact hurtbox indicator on the player in battle (also toggleable in Option menu or F8).");
            EnableShiftBurstFix = Config.Bind("Stage4_GameplayQoL", "EnableShiftBurstFix", true,
                "Fix Shift burst (Skill): instant press trigger, 150ms input buffer, zero wasted charges, anti-softlock watchdog.");
        }

        private static string BuildSwitchProfile()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("iso=").Append(EnableSaveIsolation.Value ? "1" : "0");
            sb.Append(";tel=").Append(EnableTelemetry.Value ? "1" : "0");
            sb.Append(";story=").Append(EnableStoryBoundaryFix.Value ? "1" : "0");
            sb.Append(";cache=").Append(EnableSpriteCache.Value ? "1" : "0");
            sb.Append(";preload=").Append(EnablePreload.Value ? "1" : "0");
            sb.Append(";type=").Append(EnableTypewriterOpt.Value ? "1" : "0");
            sb.Append(";load=").Append(EnableSceneLoadOpt.Value ? "B" : "-").Append(EnableOpPreloadIntro.Value ? "P" : "-");
            sb.Append(";fade=").Append(EnableTransitionSpeedOpt.Value ? TransitionSpeedMultiplier.Value.ToString("F1") : "1.0");
            sb.Append(";logic=").Append(EnablePlayerOpt.Value ? "P" : "-")
              .Append(EnableCollisionOpt.Value ? "C" : "-")
              .Append(EnableCursorOpt.Value ? "U" : "-")
              .Append(EnableBoss011Opt.Value ? "B" : "-");
            sb.Append(";hb=").Append(ShowPlayerHitbox.Value ? "1" : "0");
            sb.Append(";shift=").Append(EnableShiftBurstFix.Value ? "1" : "0");
            return sb.ToString();
        }

        internal static string GetGameRootDir()
        {
            string dataPath = UnityEngine.Application.dataPath;
            DirectoryInfo parent = Directory.GetParent(dataPath);
            return parent != null ? parent.FullName : dataPath;
        }
    }
}
