using System;
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace GOS2Improve.Modules
{
    /// <summary>
    /// Accelerates Unity async scene transitions (especially 003_Op -> 003_Intro skip):
    ///   1. During any loading screen (LoadData), raises Application.backgroundLoadingPriority to High
    ///      (50ms/frame integration budget instead of Unity's default 2ms/frame) and temporarily disables
    ///      VSync so frames don't sleep while integrating sharedassets19.assets (3,048 textures).
    ///   2. In 003_Op, gently pre-warms 003_Intro in the background (allowSceneActivation=false at Low
    ///      priority) after OP settles, so clicking Shift -> Skip activates 003_Intro almost instantly.
    ///      Handles OP ReStartScene in-place if pre-warm is active (zero Unity async-queue deadlock).
    /// </summary>
    internal static class SceneLoadOptModule
    {
        private static bool _burstActive;
        private static int _savedVSyncCount = 1;
        private static ThreadPriority _savedBgPriority = ThreadPriority.BelowNormal;
        private static readonly Stopwatch _loadTimer = new Stopwatch();
        private static string _loadingTargetScene = string.Empty;
        private static bool _loadingUsedPreload;
        internal static double LastSceneLoadMs;

        // OP -> 003_Intro background pre-warm state
        private static AsyncOperation _preloadedIntroOp;
        private static bool _preloadingIntro;
        private static bool _sceneHooked;

        // OP_LoadText FieldRefs
        private static readonly FastField<OP_LoadText, AsyncOperation> OpAsync = new FastField<OP_LoadText, AsyncOperation>("async");
        private static readonly FastField<OP_LoadText, Slider> OpSlider = new FastField<OP_LoadText, Slider>("slider");
        private static readonly FastField<OP_LoadText, string> OpSceneName = new FastField<OP_LoadText, string>("SceneName");
        private static readonly FastField<OP_LoadText, GameObject> OpMenuWindowObj = new FastField<OP_LoadText, GameObject>("MenuWindowObj");
        private static readonly FastField<OP_LoadText, GameObject> OpLoadingObj = new FastField<OP_LoadText, GameObject>("LoadingObj");
        private static readonly FastField<OP_LoadText, GameObject> OpBlackOutObj = new FastField<OP_LoadText, GameObject>("BlackOutObj");
        private static readonly FastField<OP_LoadText, GameObject> OpWhiteFlashObj = new FastField<OP_LoadText, GameObject>("WhiteFlashObj");
        private static readonly FastField<OP_LoadText, GameObject> OpNameObj = new FastField<OP_LoadText, GameObject>("NameObj");
        private static readonly FastField<OP_LoadText, GameObject[]> OpSelectVectorObj = new FastField<OP_LoadText, GameObject[]>("SelectVectorObj");
        private static readonly FastField<OP_LoadText, IEnumerator> OpRe = new FastField<OP_LoadText, IEnumerator>("Re");
        private static readonly FastField<OP_LoadText, int> OpTextNum = new FastField<OP_LoadText, int>("TextNum");
        private static readonly FastField<OP_LoadText, int> OpWaitFlg = new FastField<OP_LoadText, int>("WaitFlg");
        private static readonly FastField<OP_LoadText, int> OpTextFinFlg = new FastField<OP_LoadText, int>("TextFinFlg");
        private static readonly FastField<OP_LoadText, int> OpMenuWindowFlg = new FastField<OP_LoadText, int>("MenuWindowFlg");
        private static readonly FastField<OP_LoadText, int> OpSelectFlg = new FastField<OP_LoadText, int>("SelectFlg");
        private static readonly FastField<OP_LoadText, float> OpAutoTimer = new FastField<OP_LoadText, float>("AutoTimer");
        private static readonly FastField<OP_LoadText, OpBGM> OpBgmField = new FastField<OP_LoadText, OpBGM>("OpBGM");
        private static readonly FastField<OP_LoadText, OpSE> OpSeField = new FastField<OP_LoadText, OpSE>("OpSE");
        private static readonly MethodInfo OpLoadTextMethod = AccessTools.Method(typeof(OP_LoadText), "LoadText");

        public static void Initialize(Harmony harmony)
        {
            if (!_sceneHooked)
            {
                _sceneHooked = true;
                SceneManager.sceneLoaded += OnSceneLoaded;
            }

            if (GOS2ImprovePlugin.EnableSceneLoadOpt.Value)
            {
                // Boost all LoadData() coroutines across the entire game
                string[] loaderTypes = new[]
                {
                    "OP_LoadText",
                    "Intro_LoadText",
                    "Event_LoadText",
                    "TitleCallManager",
                    "CGEventSystem",
                    "PauseScript",
                    "UIScript"
                };

                foreach (string typeName in loaderTypes)
                {
                    Type t = AccessTools.TypeByName(typeName);
                    if (t == null) continue;
                    MethodInfo loadData = AccessTools.Method(t, "LoadData");
                    if (loadData == null) continue;

                    if (typeName == "OP_LoadText")
                    {
                        harmony.Patch(loadData, prefix: new HarmonyMethod(typeof(SceneLoadOptModule), "OpLoadDataPrefix"));
                    }
                    else
                    {
                        harmony.Patch(loadData, prefix: new HarmonyMethod(typeof(SceneLoadOptModule), "GenericLoadDataPrefix"));
                    }
                }

                // Also boost SceneManager.LoadSceneAsync(string) priority automatically when burst is active
                MethodInfo loadAsync = AccessTools.Method(typeof(SceneManager), "LoadSceneAsync", new[] { typeof(string) });
                if (loadAsync != null)
                {
                    harmony.Patch(loadAsync, postfix: new HarmonyMethod(typeof(SceneLoadOptModule), "LoadSceneAsyncPostfix"));
                }
            }

            if (GOS2ImprovePlugin.EnableOpPreloadIntro.Value)
            {
                harmony.Patch(AccessTools.Method(typeof(OP_LoadText), "Start"),
                    postfix: new HarmonyMethod(typeof(SceneLoadOptModule), "OpStartPostfix"));
                HarmonyMethod restartPrefix = new HarmonyMethod(typeof(SceneLoadOptModule), "OpReStartScenePrefix");
                restartPrefix.priority = Priority.First;
                harmony.Patch(AccessTools.Method(typeof(OP_LoadText), "ReStartScene"), prefix: restartPrefix);
            }

            GOS2ImprovePlugin.Log.LogInfo(string.Format(
                "[SceneLoadOpt] Active (burst={0}, opPreloadIntro={1})",
                GOS2ImprovePlugin.EnableSceneLoadOpt.Value,
                GOS2ImprovePlugin.EnableOpPreloadIntro.Value));
        }

        private static void BeginLoadBurst(string targetScene, bool usedPreload)
        {
            _loadingTargetScene = targetScene ?? string.Empty;
            _loadingUsedPreload = usedPreload;
            _loadTimer.Reset();
            _loadTimer.Start();

            if (!_burstActive)
            {
                _burstActive = true;
                _savedVSyncCount = QualitySettings.vSyncCount;
                _savedBgPriority = Application.backgroundLoadingPriority;
                QualitySettings.vSyncCount = 0;
                Application.backgroundLoadingPriority = ThreadPriority.High;
            }
        }

        private static void EndLoadBurst(string loadedScene)
        {
            if (_loadTimer.IsRunning)
            {
                _loadTimer.Stop();
                LastSceneLoadMs = _loadTimer.Elapsed.TotalMilliseconds;
                GOS2ImprovePlugin.Log.LogInfo(string.Format(
                    "[SceneLoadOpt] Loaded '{0}' in {1:F1} ms (preloaded={2})",
                    loadedScene, LastSceneLoadMs, _loadingUsedPreload));
            }

            if (_burstActive)
            {
                _burstActive = false;
                QualitySettings.vSyncCount = _savedVSyncCount;
                Application.backgroundLoadingPriority = _savedBgPriority;
            }

            _preloadedIntroOp = null;
            _preloadingIntro = false;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (_burstActive || _loadTimer.IsRunning)
            {
                EndLoadBurst(scene.name);
            }
            else if (scene.name == "003_Intro")
            {
                _preloadedIntroOp = null;
                _preloadingIntro = false;
            }
        }

        private static void GenericLoadDataPrefix(object __instance)
        {
            string sceneName = string.Empty;
            try
            {
                FieldInfo f = AccessTools.Field(__instance.GetType(), "SceneName");
                if (f != null) sceneName = f.GetValue(__instance) as string;
            }
            catch { }

            BeginLoadBurst(sceneName, false);
        }

        private static void LoadSceneAsyncPostfix(AsyncOperation __result)
        {
            if (__result != null && _burstActive)
            {
                __result.priority = 100;
            }
        }

        // ==================== OP -> 003_Intro Pre-Warm ====================
        private static void OpStartPostfix(OP_LoadText __instance)
        {
            _preloadedIntroOp = null;
            _preloadingIntro = false;
            if (__instance != null)
            {
                __instance.StartCoroutine(PrewarmIntroCoroutine(__instance));
            }
        }

        private static IEnumerator PrewarmIntroCoroutine(OP_LoadText op)
        {
            // Let 003_Op complete initial frame/fade smoothly before background loading begins
            yield return new WaitForSecondsRealtime(0.5f);

            if (op == null || _preloadedIntroOp != null || _burstActive)
            {
                yield break;
            }
            if (SceneManager.GetActiveScene().name != "003_Op")
            {
                yield break;
            }

            _preloadingIntro = true;
            ThreadPriority prev = Application.backgroundLoadingPriority;
            Application.backgroundLoadingPriority = ThreadPriority.Low;
            try
            {
                AsyncOperation ao = SceneManager.LoadSceneAsync("003_Intro");
                if (ao != null)
                {
                    ao.allowSceneActivation = false;
                    ao.priority = 1;
                    _preloadedIntroOp = ao;
                    GOS2ImprovePlugin.Log.LogInfo("[SceneLoadOpt] Background pre-warming '003_Intro' while in 003_Op...");
                }
            }
            catch (Exception ex)
            {
                _preloadingIntro = false;
                Application.backgroundLoadingPriority = prev;
                GOS2ImprovePlugin.Log.LogWarning("[SceneLoadOpt] Pre-warm failed: " + ex.Message);
            }
        }

        private static bool OpLoadDataPrefix(OP_LoadText __instance, ref IEnumerator __result)
        {
            string target = OpSceneName.Get(__instance);
            bool hasPreload = (_preloadedIntroOp != null && string.Equals(target, "003_Intro", StringComparison.Ordinal));
            BeginLoadBurst(target, hasPreload);
            __result = RunOpFastLoadData(__instance, target, hasPreload);
            return false;
        }

        private static IEnumerator RunOpFastLoadData(OP_LoadText self, string targetScene, bool usePreload)
        {
            AsyncOperation ao;
            if (usePreload && _preloadedIntroOp != null)
            {
                ao = _preloadedIntroOp;
                ao.priority = 100;
                ao.allowSceneActivation = true;
            }
            else
            {
                ao = SceneManager.LoadSceneAsync(targetScene);
                if (ao != null) ao.priority = 100;
            }

            OpAsync.Set(self, ao);
            Slider slider = OpSlider.Get(self);

            if (ao == null)
            {
                EndLoadBurst(targetScene);
                yield break;
            }

            while (!ao.isDone)
            {
                if (slider != null)
                {
                    float progress = Mathf.Clamp01(ao.progress / 0.9f);
                    slider.value = progress - 0.2f;
                }
                yield return null;
            }

            if (slider != null)
            {
                slider.value = 1f;
            }
        }

        /// <summary>
        /// If 003_Intro is already queued via allowSceneActivation=false, Unity would hold a
        /// LoadSceneAsync("003_Op") call behind it. Reset OP_LoadText cleanly in-place instead
        /// (0 ms restart, zero deadlock, and keeps 003_Intro warm for when the player finishes/skips).
        /// </summary>
        private static bool OpReStartScenePrefix(OP_LoadText __instance)
        {
            if (!_preloadingIntro && _preloadedIntroOp == null)
            {
                return true; // No pending preload -> run normal ReStartScene
            }

            StoryBoundaryModule.ResetControllerState(__instance);
            __instance.CancelInvoke();
            IEnumerator re = OpRe.Get(__instance);
            if (re != null)
            {
                __instance.StopCoroutine(re);
                OpRe.Set(__instance, null);
            }

            OpBGM bgm = OpBgmField.Get(__instance);
            if (bgm != null) bgm.StopBGM();
            OpSE se = OpSeField.Get(__instance);
            if (se != null) se.StopSE();

            GameObject menu = OpMenuWindowObj.Get(__instance);
            if (menu != null) menu.SetActive(false);
            GameObject loading = OpLoadingObj.Get(__instance);
            if (loading != null) loading.SetActive(false);
            GameObject black = OpBlackOutObj.Get(__instance);
            if (black != null) black.SetActive(false);
            GameObject white = OpWhiteFlashObj.Get(__instance);
            if (white != null) white.SetActive(false);
            GameObject nameObj = OpNameObj.Get(__instance);
            if (nameObj != null) nameObj.SetActive(false);

            GameObject[] vecs = OpSelectVectorObj.Get(__instance);
            if (vecs != null)
            {
                for (int i = 0; i < vecs.Length; i++)
                {
                    if (vecs[i] != null) vecs[i].SetActive(false);
                }
            }

            OpTextNum.Set(__instance, 0);
            OpWaitFlg.Set(__instance, 0);
            OpTextFinFlg.Set(__instance, 1);
            OpMenuWindowFlg.Set(__instance, 0);
            OpSelectFlg.Set(__instance, 0);
            OpAutoTimer.Set(__instance, 0f);

            if (OpLoadTextMethod != null)
            {
                OpLoadTextMethod.Invoke(__instance, null);
            }

            GOS2ImprovePlugin.Log.LogInfo("[SceneLoadOpt] Instant in-place 003_Op restart (003_Intro stays pre-warmed).");
            return false;
        }
    }
}
