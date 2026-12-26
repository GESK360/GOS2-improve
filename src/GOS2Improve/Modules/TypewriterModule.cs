using System;
using System.Collections;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace GOS2Improve.Modules
{
    internal static class TypewriterModule
    {
        private static readonly FastField<OP_LoadText, TextMeshProUGUI> OpMsgText = new FastField<OP_LoadText, TextMeshProUGUI>("MsgText");
        private static readonly FastField<OP_LoadText, int> OpTextFinFlg = new FastField<OP_LoadText, int>("TextFinFlg");
        private static readonly FastField<OP_LoadText, int> OpMsgTextLength = new FastField<OP_LoadText, int>("MsgTextLength");
        private static readonly FastField<OP_LoadText, float> OpAutoTimer = new FastField<OP_LoadText, float>("AutoTimer");

        private static readonly FastField<Intro_LoadText, TextMeshProUGUI> IntroMsgText = new FastField<Intro_LoadText, TextMeshProUGUI>("MsgText");
        private static readonly FastField<Intro_LoadText, int> IntroTextFinFlg = new FastField<Intro_LoadText, int>("TextFinFlg");
        private static readonly FastField<Intro_LoadText, int> IntroMsgTextLength = new FastField<Intro_LoadText, int>("MsgTextLength");
        private static readonly FastField<Intro_LoadText, float> IntroAutoTimer = new FastField<Intro_LoadText, float>("AutoTimer");

        private static readonly FastField<Event_LoadText, TextMeshProUGUI> EventMsgText = new FastField<Event_LoadText, TextMeshProUGUI>("MsgText");
        private static readonly FastField<Event_LoadText, int> EventTextFinFlg = new FastField<Event_LoadText, int>("TextFinFlg");
        private static readonly FastField<Event_LoadText, int> EventMsgTextLength = new FastField<Event_LoadText, int>("MsgTextLength");
        private static readonly FastField<Event_LoadText, float> EventAutoTimer = new FastField<Event_LoadText, float>("AutoTimer");

        public static void Initialize(Harmony harmony)
        {
            harmony.Patch(
                AccessTools.Method(typeof(OP_LoadText), "CallMsgText", new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(TypewriterModule), "OpCallMsgTextPrefix"));
            harmony.Patch(
                AccessTools.Method(typeof(Intro_LoadText), "CallMsgText", new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(TypewriterModule), "IntroCallMsgTextPrefix"));
            harmony.Patch(
                AccessTools.Method(typeof(Event_LoadText), "CallMsgText", new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(TypewriterModule), "EventCallMsgTextPrefix"));

            GOS2ImprovePlugin.Log.LogInfo("[TypewriterOpt] Zero-GC deltaTime typewriter active.");
        }

        private static bool OpCallMsgTextPrefix(OP_LoadText __instance, string P_MsgText, ref IEnumerator __result)
        {
            __result = RunTypewriter(
                OpMsgText.Get(__instance),
                P_MsgText ?? string.Empty,
                delegate(int v) { OpTextFinFlg.Set(__instance, v); },
                delegate(int v) { OpMsgTextLength.Set(__instance, v); },
                delegate(float v) { OpAutoTimer.Set(__instance, v); });
            return false;
        }

        private static bool IntroCallMsgTextPrefix(Intro_LoadText __instance, string P_MsgText, ref IEnumerator __result)
        {
            __result = RunTypewriter(
                IntroMsgText.Get(__instance),
                P_MsgText ?? string.Empty,
                delegate(int v) { IntroTextFinFlg.Set(__instance, v); },
                delegate(int v) { IntroMsgTextLength.Set(__instance, v); },
                delegate(float v) { IntroAutoTimer.Set(__instance, v); });
            return false;
        }

        private static bool EventCallMsgTextPrefix(Event_LoadText __instance, string P_MsgText, ref IEnumerator __result)
        {
            __result = RunTypewriter(
                EventMsgText.Get(__instance),
                P_MsgText ?? string.Empty,
                delegate(int v) { EventTextFinFlg.Set(__instance, v); },
                delegate(int v) { EventMsgTextLength.Set(__instance, v); },
                delegate(float v) { EventAutoTimer.Set(__instance, v); });
            return false;
        }

        private static IEnumerator RunTypewriter(
            TextMeshProUGUI msgText,
            string text,
            Action<int> setFinFlg,
            Action<int> setMsgLen,
            Action<float> setAutoTimer)
        {
            if (msgText == null)
            {
                setFinFlg(1);
                setAutoTimer(0f);
                yield break;
            }

            msgText.text = text;
            msgText.maxVisibleCharacters = 0;
            msgText.ForceMeshUpdate();
            int totalVisible = (msgText.textInfo != null && msgText.textInfo.characterCount > 0)
                ? msgText.textInfo.characterCount
                : text.Length;
            int finishMax = Math.Max(totalVisible, text.Length);

            setFinFlg(0);
            setMsgLen(finishMax);

            float interval = Mathf.Max(0.001f, GOS2ImprovePlugin.TypewriterCharInterval.Value);
            float elapsed = 0f;
            int lastShown = -1;

            while (true)
            {
                int target = (int)(elapsed / interval);
                if (target > totalVisible) target = totalVisible;

                if (target != lastShown)
                {
                    msgText.maxVisibleCharacters = target;
                    lastShown = target;
                }

                if (target >= totalVisible)
                {
                    break;
                }

                yield return null;
                elapsed += Time.deltaTime;
            }

            msgText.maxVisibleCharacters = finishMax;
            setFinFlg(1);
            setAutoTimer(0f);
        }
    }
}
