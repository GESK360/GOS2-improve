using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace GOS2Improve.Modules
{
    /// <summary>
    /// Accelerates ONLY dedicated black/white fade curtain animations and paired transition Invoke()
    /// delays synchronously by TransitionSpeedMultiplier (default 2.8x).
    /// Strictly excludes BackGroundAnim, StageSelect vortex (Spiral), Shop neon (Title/Noise),
    /// battle boss intros, character/boss animators, and bullet physics so all gameplay and
    /// scene background animations remain 100% stock speed.
    /// </summary>
    internal static class TransitionSpeedModule
    {
        private static readonly HashSet<string> FadeCurtainObjectNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "BlackOut",
            "BlackOut_Back",
            "BlackOut_Top",
            "BlackOpen",
            "BlackOpenTop",
            "BlackOpenBottom",
            "BlackClose",
            "BlackCloseTop",
            "BlackCloseBottom",
            "TitleBlackOut",
            "WhiteOut",
            "WhiteFlash",
            "Fade",
            "StartFade",
            "Flash"
        };

        private static readonly HashSet<string> FadeAnimStates = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "BlackOut",
            "BlackIn",
            "BlackOutIn",
            "BlackOutCutIn",
            "BlackInCutIn",
            "BlackBack",
            "BlackClose",
            "BlackCloseTop",
            "BlackCloseBottom",
            "BlackOpen",
            "BlackFade1",
            "BlackFade2",
            "BlackFade3",
            "BlackFlash",
            "TitleBlackOut",
            "FlashBlackOut",
            "WhiteOut",
            "WhiteIn",
            "WhiteBack",
            "FadeOut",
            "FadeIn",
            "StartFade",
            "BossTitleCall"
        };

        private static readonly Dictionary<string, HashSet<string>> AcceleratedInvokes =
            new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
            {
                {
                    "GameSystem",
                    new HashSet<string>(StringComparer.Ordinal) { "CallSceneLoad" }
                },
                {
                    "StageSelectSystem",
                    new HashSet<string>(StringComparer.Ordinal)
                    {
                        "LoadSceneShop", "LoadSceneOption", "LoadSceneDateSelect", "LoadSceneCGEvent"
                    }
                },
                {
                    "TitleCallManager",
                    new HashSet<string>(StringComparer.Ordinal)
                    {
                        "SE_WhiteNoise", "BossCallText", "BossCallText_P", "BossCallText_G",
                        "CallText", "BossTitleCall", "BossTitleCall_G", "BossTitleCall_P",
                        "Next_Text_P", "SE_Tone", "UpdNextFlg", "CallLoadScene"
                    }
                },
                {
                    "UIScript",
                    new HashSet<string>(StringComparer.Ordinal)
                    {
                        // Only pure fade-in curtain & post-victory wait before Save/Banish load
                        // (BossCutInFlash / CallBossBGM / OffStartUI006 kept 100% stock!)
                        "OffBlackOut", "PlayerWinText", "ClickContinued", "GameOverText", "NextSelect"
                    }
                },
                {
                    "Intro_LoadText",
                    new HashSet<string>(StringComparer.Ordinal)
                    {
                        "OffBlackOut", "OffWaitFlg", "LoadText", "BlackInCutIn",
                        "OnStageClearFlg", "OffChoiceText", "OffChoiceText_A", "OffChoiceText_C",
                        "SkipWindow", "Interval"
                    }
                },
                {
                    "OP_LoadText",
                    new HashSet<string>(StringComparer.Ordinal)
                    {
                        "OffBlackOut", "OffWaitFlg", "LoadText", "OffMesageBox", "OnMesageBox",
                        "OffImgColor", "OnImgColor", "Black_Out_In", "CallInterval", "Interval",
                        "SkipWindow", "SE_yokokudon"
                    }
                },
                {
                    "Event_LoadText",
                    new HashSet<string>(StringComparer.Ordinal)
                    {
                        "OffBlackOut", "OffWaitFlg", "LoadText", "SkipWindow", "Interval"
                    }
                }
            };

        private static readonly HashSet<int> _boostedAnimators = new HashSet<int>();

        public static void Initialize(Harmony harmony)
        {
            MethodInfo invokeMethod = AccessTools.Method(typeof(MonoBehaviour), "Invoke", new[] { typeof(string), typeof(float) });
            if (invokeMethod != null)
            {
                harmony.Patch(invokeMethod, prefix: new HarmonyMethod(typeof(TransitionSpeedModule), "InvokePrefix"));
            }

            MethodInfo play3 = AccessTools.Method(typeof(Animator), "Play", new[] { typeof(string), typeof(int), typeof(float) });
            if (play3 != null)
            {
                harmony.Patch(play3, postfix: new HarmonyMethod(typeof(TransitionSpeedModule), "AnimatorPlayPostfix"));
            }

            MethodInfo play1 = AccessTools.Method(typeof(Animator), "Play", new[] { typeof(string) });
            if (play1 != null)
            {
                harmony.Patch(play1, postfix: new HarmonyMethod(typeof(TransitionSpeedModule), "AnimatorPlayPostfix"));
            }

            Type blackOpenType = AccessTools.TypeByName("BlackOpenSystem");
            if (blackOpenType != null)
            {
                MethodInfo start = AccessTools.Method(blackOpenType, "Start");
                if (start != null)
                {
                    harmony.Patch(start, postfix: new HarmonyMethod(typeof(TransitionSpeedModule), "BlackOpenStartPostfix"));
                }
            }

            UnityEngine.SceneManagement.SceneManager.sceneUnloaded += delegate { _boostedAnimators.Clear(); };

            GOS2ImprovePlugin.Log.LogInfo(string.Format(
                "[TransitionSpeed] Active (curtain-only multiplier={0:F2}x)",
                GOS2ImprovePlugin.TransitionSpeedMultiplier.Value));
        }

        private static float GetSpeed()
        {
            float s = GOS2ImprovePlugin.TransitionSpeedMultiplier.Value;
            return s < 1.0f ? 1.0f : (s > 10.0f ? 10.0f : s);
        }

        private static bool IsDedicatedFadeCurtain(Animator anim)
        {
            if (anim == null || anim.gameObject == null) return false;
            // Never touch battle BackGroundAnim or any non-curtain animator!
            if (anim.GetComponent<BackGroundAnim>() != null) return false;
            return FadeCurtainObjectNames.Contains(anim.gameObject.name);
        }

        private static void InvokePrefix(MonoBehaviour __instance, string methodName, ref float time)
        {
            if (time <= 0.01f || __instance == null || string.IsNullOrEmpty(methodName))
            {
                return;
            }

            string typeName = __instance.GetType().Name;
            HashSet<string> allowed;
            if (!AcceleratedInvokes.TryGetValue(typeName, out allowed))
            {
                return;
            }

            if (allowed.Contains(methodName))
            {
                float speed = GetSpeed();
                time = time / speed;
                if (time < 0.02f) time = 0.02f;
            }
        }

        private static void AnimatorPlayPostfix(Animator __instance, string stateName)
        {
            if (__instance == null || string.IsNullOrEmpty(stateName))
            {
                return;
            }

            int id = __instance.GetInstanceID();
            if (FadeAnimStates.Contains(stateName) && IsDedicatedFadeCurtain(__instance))
            {
                __instance.speed = GetSpeed();
                _boostedAnimators.Add(id);
            }
            else if (_boostedAnimators.Remove(id))
            {
                __instance.speed = 1.0f;
            }
        }

        private static void BlackOpenStartPostfix(MonoBehaviour __instance)
        {
            if (__instance == null) return;
            Animator anim = __instance.GetComponent<Animator>();
            if (anim != null && IsDedicatedFadeCurtain(anim))
            {
                anim.speed = GetSpeed();
                _boostedAnimators.Add(anim.GetInstanceID());
            }
        }
    }
}
