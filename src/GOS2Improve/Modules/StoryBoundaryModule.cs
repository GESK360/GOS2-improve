using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace GOS2Improve.Modules
{
    internal static class StoryBoundaryModule
    {
        internal enum LineKind
        {
            EndOfFile,
            Empty,
            Command,
            Dialogue
        }

        private sealed class ControllerState
        {
            public bool IsTransitioning;
            public readonly Dictionary<string, Transform> ChildCache = new Dictionary<string, Transform>(StringComparer.Ordinal);
            public readonly Dictionary<string, bool> MethodExistsCache = new Dictionary<string, bool>(StringComparer.Ordinal);
        }

        private static readonly Dictionary<int, ControllerState> _states = new Dictionary<int, ControllerState>();

        // OP_LoadText fields
        private static readonly FastField<OP_LoadText, TextMeshProUGUI> OpMsgText = new FastField<OP_LoadText, TextMeshProUGUI>("MsgText");
        private static readonly FastField<OP_LoadText, IEnumerator> OpRe = new FastField<OP_LoadText, IEnumerator>("Re");
        private static readonly FastField<OP_LoadText, GameObject> OpNameObj = new FastField<OP_LoadText, GameObject>("NameObj");
        private static readonly FastField<OP_LoadText, Image> OpBackImage = new FastField<OP_LoadText, Image>("BackImage");
        private static readonly FastField<OP_LoadText, Image> OpNameImg = new FastField<OP_LoadText, Image>("NameImg");
        private static readonly FastField<OP_LoadText, Texture2D> OpTexture = new FastField<OP_LoadText, Texture2D>("texture");
        private static readonly FastField<OP_LoadText, string[]> OpSplitText = new FastField<OP_LoadText, string[]>("SplitText");
        private static readonly FastField<OP_LoadText, string[]> OpImgChgInfo = new FastField<OP_LoadText, string[]>("ImgChgInfo");
        private static readonly FastField<OP_LoadText, int> OpTextNum = new FastField<OP_LoadText, int>("TextNum");
        private static readonly FastField<OP_LoadText, string> OpWkSplitText = new FastField<OP_LoadText, string>("WkSplitText");
        private static readonly FastField<OP_LoadText, int> OpWaitFlg = new FastField<OP_LoadText, int>("WaitFlg");
        private static readonly FastField<OP_LoadText, float> OpAutoInterval = new FastField<OP_LoadText, float>("AutoInterval");
        private static readonly FastField<OP_LoadText, string> OpAutoText = new FastField<OP_LoadText, string>("AutoText");
        private static readonly FastField<OP_LoadText, int> OpAutoCnt = new FastField<OP_LoadText, int>("AutoCnt");
        private static readonly MethodInfo OpCallMsgTextMethod = AccessTools.Method(typeof(OP_LoadText), "CallMsgText", new[] { typeof(string) });

        // Intro_LoadText fields
        private static readonly FastField<Intro_LoadText, TextMeshProUGUI> IntroMsgText = new FastField<Intro_LoadText, TextMeshProUGUI>("MsgText");
        private static readonly FastField<Intro_LoadText, IEnumerator> IntroRe = new FastField<Intro_LoadText, IEnumerator>("Re");
        private static readonly FastField<Intro_LoadText, GameObject> IntroCharaPos = new FastField<Intro_LoadText, GameObject>("CharaPos");
        private static readonly FastField<Intro_LoadText, GameObject> IntroIconPos = new FastField<Intro_LoadText, GameObject>("IconPos");
        private static readonly FastField<Intro_LoadText, GameObject> IntroNameObj = new FastField<Intro_LoadText, GameObject>("NameObj");
        private static readonly FastField<Intro_LoadText, GameObject> IntroMesageBoxObj = new FastField<Intro_LoadText, GameObject>("MesageBoxObj");
        private static readonly FastField<Intro_LoadText, GameObject> IntroVectorParentObj = new FastField<Intro_LoadText, GameObject>("VectorParentObj");
        private static readonly FastField<Intro_LoadText, GameObject> IntroSpImageObj = new FastField<Intro_LoadText, GameObject>("SpImageObj");
        private static readonly FastField<Intro_LoadText, GameObject> IntroSpImageOnBackObj = new FastField<Intro_LoadText, GameObject>("SpImageOnBackObj");
        private static readonly FastField<Intro_LoadText, Animator> IntroIconAnim = new FastField<Intro_LoadText, Animator>("IconAnim");
        private static readonly FastField<Intro_LoadText, Animator> IntroCharacterAnim = new FastField<Intro_LoadText, Animator>("CharacterAnim");
        private static readonly FastField<Intro_LoadText, Image> IntroCharaImg = new FastField<Intro_LoadText, Image>("CharaImg");
        private static readonly FastField<Intro_LoadText, Image> IntroNameImg = new FastField<Intro_LoadText, Image>("NameImg");
        private static readonly FastField<Intro_LoadText, Image> IntroMesageBox = new FastField<Intro_LoadText, Image>("MesageBox");
        private static readonly FastField<Intro_LoadText, Image> IntroSpImage = new FastField<Intro_LoadText, Image>("SpImage");
        private static readonly FastField<Intro_LoadText, Image> IntroSpImageOnBack = new FastField<Intro_LoadText, Image>("SpImageOnBack");
        private static readonly FastField<Intro_LoadText, Texture2D> IntroTexture = new FastField<Intro_LoadText, Texture2D>("texture");
        private static readonly FastField<Intro_LoadText, string[]> IntroSplitText = new FastField<Intro_LoadText, string[]>("SplitText");
        private static readonly FastField<Intro_LoadText, string[]> IntroImgChgInfo = new FastField<Intro_LoadText, string[]>("ImgChgInfo");
        private static readonly FastField<Intro_LoadText, int> IntroTextNum = new FastField<Intro_LoadText, int>("TextNum");
        private static readonly FastField<Intro_LoadText, string> IntroWkSplitText = new FastField<Intro_LoadText, string>("WkSplitText");
        private static readonly FastField<Intro_LoadText, int> IntroWaitFlg = new FastField<Intro_LoadText, int>("WaitFlg");
        private static readonly FastField<Intro_LoadText, string> IntroSpImageName = new FastField<Intro_LoadText, string>("SpImageName");
        private static readonly FastField<Intro_LoadText, float> IntroAutoInterval = new FastField<Intro_LoadText, float>("AutoInterval");
        private static readonly FastField<Intro_LoadText, string> IntroAutoText = new FastField<Intro_LoadText, string>("AutoText");
        private static readonly FastField<Intro_LoadText, int> IntroAutoCnt = new FastField<Intro_LoadText, int>("AutoCnt");
        private static readonly MethodInfo IntroCallMsgTextMethod = AccessTools.Method(typeof(Intro_LoadText), "CallMsgText", new[] { typeof(string) });
        private static readonly MethodInfo[] IntroOnBackMethods = new MethodInfo[9];

        // Event_LoadText fields
        private static readonly FastField<Event_LoadText, TextMeshProUGUI> EventMsgText = new FastField<Event_LoadText, TextMeshProUGUI>("MsgText");
        private static readonly FastField<Event_LoadText, IEnumerator> EventRe = new FastField<Event_LoadText, IEnumerator>("Re");
        private static readonly FastField<Event_LoadText, GameObject> EventNameObj = new FastField<Event_LoadText, GameObject>("NameObj");
        private static readonly FastField<Event_LoadText, Image> EventBackImage = new FastField<Event_LoadText, Image>("BackImage");
        private static readonly FastField<Event_LoadText, Image> EventNameImg = new FastField<Event_LoadText, Image>("NameImg");
        private static readonly FastField<Event_LoadText, Texture2D> EventTexture = new FastField<Event_LoadText, Texture2D>("texture");
        private static readonly FastField<Event_LoadText, string[]> EventSplitText = new FastField<Event_LoadText, string[]>("SplitText");
        private static readonly FastField<Event_LoadText, string[]> EventImgChgInfo = new FastField<Event_LoadText, string[]>("ImgChgInfo");
        private static readonly FastField<Event_LoadText, int> EventTextNum = new FastField<Event_LoadText, int>("TextNum");
        private static readonly FastField<Event_LoadText, string> EventWkSplitText = new FastField<Event_LoadText, string>("WkSplitText");
        private static readonly FastField<Event_LoadText, int> EventWaitFlg = new FastField<Event_LoadText, int>("WaitFlg");
        private static readonly FastField<Event_LoadText, float> EventAutoInterval = new FastField<Event_LoadText, float>("AutoInterval");
        private static readonly FastField<Event_LoadText, string> EventAutoText = new FastField<Event_LoadText, string>("AutoText");
        private static readonly FastField<Event_LoadText, int> EventAutoCnt = new FastField<Event_LoadText, int>("AutoCnt");
        private static readonly MethodInfo EventCallMsgTextMethod = AccessTools.Method(typeof(Event_LoadText), "CallMsgText", new[] { typeof(string) });

        public static void Initialize(Harmony harmony)
        {
            for (int i = 1; i <= 8; i++)
            {
                IntroOnBackMethods[i] = AccessTools.Method(typeof(Intro_LoadText), "OnBack" + i);
            }

            SceneManager.sceneUnloaded += delegate { _states.Clear(); };

            harmony.Patch(AccessTools.Method(typeof(OP_LoadText), "LoadText"),
                prefix: new HarmonyMethod(typeof(StoryBoundaryModule), "OpLoadTextPrefix"));
            harmony.Patch(AccessTools.Method(typeof(Intro_LoadText), "LoadText"),
                prefix: new HarmonyMethod(typeof(StoryBoundaryModule), "IntroLoadTextPrefix"));
            harmony.Patch(AccessTools.Method(typeof(Event_LoadText), "LoadText"),
                prefix: new HarmonyMethod(typeof(StoryBoundaryModule), "EventLoadTextPrefix"));

            harmony.Patch(AccessTools.Method(typeof(OP_LoadText), "NextScene"),
                prefix: new HarmonyMethod(typeof(StoryBoundaryModule), "OpTransitionPrefix"));
            harmony.Patch(AccessTools.Method(typeof(OP_LoadText), "ReStartScene"),
                prefix: new HarmonyMethod(typeof(StoryBoundaryModule), "OpTransitionPrefix"));

            harmony.Patch(AccessTools.Method(typeof(Intro_LoadText), "NextScene"),
                prefix: new HarmonyMethod(typeof(StoryBoundaryModule), "IntroTransitionPrefix"));
            harmony.Patch(AccessTools.Method(typeof(Intro_LoadText), "GotoTitle"),
                prefix: new HarmonyMethod(typeof(StoryBoundaryModule), "IntroTransitionPrefix"));
            harmony.Patch(AccessTools.Method(typeof(Intro_LoadText), "ReStartScene"),
                prefix: new HarmonyMethod(typeof(StoryBoundaryModule), "IntroTransitionPrefix"));

            harmony.Patch(AccessTools.Method(typeof(Event_LoadText), "NextScene"),
                prefix: new HarmonyMethod(typeof(StoryBoundaryModule), "EventTransitionPrefix"));
            harmony.Patch(AccessTools.Method(typeof(Event_LoadText), "ReStartScene"),
                prefix: new HarmonyMethod(typeof(StoryBoundaryModule), "EventTransitionPrefix"));

            harmony.Patch(AccessTools.Method(typeof(Intro_LoadText), "OnImage"),
                prefix: new HarmonyMethod(typeof(StoryBoundaryModule), "IntroOnImagePrefix"));
            harmony.Patch(AccessTools.Method(typeof(Intro_LoadText), "OnImageOnBack"),
                prefix: new HarmonyMethod(typeof(StoryBoundaryModule), "IntroOnImageOnBackPrefix"));

            GOS2ImprovePlugin.Log.LogInfo("[StoryBoundary] P0 safe reader, transition guard, and script fixes active.");
        }

        internal static LineKind SafeReadLine(string[] lines, int index, out string normalizedLine)
        {
            normalizedLine = string.Empty;
            if (lines == null || index < 0 || index >= lines.Length)
            {
                return LineKind.EndOfFile;
            }
            string raw = lines[index];
            if (string.IsNullOrEmpty(raw))
            {
                return LineKind.Empty;
            }
            normalizedLine = raw.IndexOf('\r') >= 0 ? raw.Replace("\r", string.Empty) : raw;
            if (normalizedLine.Length == 0)
            {
                return LineKind.Empty;
            }
            return normalizedLine[0] == '@' ? LineKind.Command : LineKind.Dialogue;
        }

        internal static void ResetControllerState(MonoBehaviour mb)
        {
            if (mb == null) return;
            ControllerState s;
            if (_states.TryGetValue(mb.GetInstanceID(), out s))
            {
                s.IsTransitioning = false;
            }
        }

        private static ControllerState GetState(MonoBehaviour mb)
        {
            int id = mb.GetInstanceID();
            ControllerState s;
            if (!_states.TryGetValue(id, out s))
            {
                s = new ControllerState();
                _states[id] = s;
            }
            return s;
        }

        private static Transform FindChildCached(MonoBehaviour mb, ControllerState state, string path)
        {
            Transform t;
            if (state.ChildCache.TryGetValue(path, out t) && t != null)
            {
                return t;
            }
            t = mb.transform.Find(path);
            if (t != null)
            {
                state.ChildCache[path] = t;
            }
            return t;
        }

        private static bool HasCallbackMethod(MonoBehaviour mb, ControllerState state, string methodName)
        {
            if (string.IsNullOrEmpty(methodName)) return false;
            bool exists;
            if (state.MethodExistsCache.TryGetValue(methodName, out exists))
            {
                return exists;
            }
            MethodInfo mi = AccessTools.Method(mb.GetType(), methodName);
            exists = (mi != null);
            state.MethodExistsCache[methodName] = exists;
            return exists;
        }

        private static bool IsTerminalEvent(string eventName)
        {
            return eventName == "NextScene" || eventName == "GotoTitle";
        }

        private static bool TryCommitTransition(MonoBehaviour mb, Action<int> setWait, Func<IEnumerator> getRe, Action<IEnumerator> setRe)
        {
            ControllerState state = GetState(mb);
            if (state.IsTransitioning)
            {
                return false;
            }
            state.IsTransitioning = true;
            setWait(1);
            mb.CancelInvoke();
            IEnumerator re = getRe();
            if (re != null)
            {
                mb.StopCoroutine(re);
                setRe(null);
            }
            StoryCacheModule.InvalidatePreloads();
            return true;
        }

        private static bool OpTransitionPrefix(OP_LoadText __instance)
        {
            return TryCommitTransition(__instance,
                delegate(int v) { OpWaitFlg.Set(__instance, v); },
                delegate { return OpRe.Get(__instance); },
                delegate(IEnumerator v) { OpRe.Set(__instance, v); });
        }

        private static bool IntroTransitionPrefix(Intro_LoadText __instance)
        {
            return TryCommitTransition(__instance,
                delegate(int v) { IntroWaitFlg.Set(__instance, v); },
                delegate { return IntroRe.Get(__instance); },
                delegate(IEnumerator v) { IntroRe.Set(__instance, v); });
        }

        private static bool EventTransitionPrefix(Event_LoadText __instance)
        {
            return TryCommitTransition(__instance,
                delegate(int v) { EventWaitFlg.Set(__instance, v); },
                delegate { return EventRe.Get(__instance); },
                delegate(IEnumerator v) { EventRe.Set(__instance, v); });
        }

        private static bool IntroOnImagePrefix(Intro_LoadText __instance)
        {
            string spName = IntroSpImageName.Get(__instance);
            string path = "Image/01_Scenario/" + spName;
            Texture2D tex = StoryCacheModule.ApplyTextureToImage(
                IntroSpImage.Get(__instance), path, Vector2.zero, 100f, "Intro.OnImage:" + spName);
            if (tex != null) IntroTexture.Set(__instance, tex);
            GameObject obj = IntroSpImageObj.Get(__instance);
            if (obj != null) obj.SetActive(true);
            __instance.Invoke("OffWaitFlg", 0f);
            __instance.Invoke("LoadText", 0f);
            return false;
        }

        private static bool IntroOnImageOnBackPrefix(Intro_LoadText __instance)
        {
            string spName = IntroSpImageName.Get(__instance);
            string path = "Image/01_Scenario/" + spName;
            Texture2D tex = StoryCacheModule.ApplyTextureToImage(
                IntroSpImageOnBack.Get(__instance), path, Vector2.zero, 100f, "Intro.OnImageOnBack:" + spName);
            if (tex != null) IntroTexture.Set(__instance, tex);
            GameObject obj = IntroSpImageOnBackObj.Get(__instance);
            if (obj != null) obj.SetActive(true);
            __instance.Invoke("OffWaitFlg", 0f);
            __instance.Invoke("LoadText", 0f);
            return false;
        }

        // ==================== OP_LoadText.LoadText ====================
        private static bool OpLoadTextPrefix(OP_LoadText __instance)
        {
            ControllerState state = GetState(__instance);
            if (state.IsTransitioning) return false;

            string[] lines = OpSplitText.Get(__instance);
            string eventNo = GameSystem.EventNo ?? string.Empty;
            string scriptId = "03_other/" + eventNo;
            TelemetryModule.ActiveScriptId = scriptId;

            int textNum = OpTextNum.Get(__instance);
            string line;
            LineKind kind = SafeReadLine(lines, textNum, out line);

            if (kind == LineKind.EndOfFile) return false;

            if (kind == LineKind.Empty)
            {
                TextMeshProUGUI msg = OpMsgText.Get(__instance);
                if (msg != null) msg.text = string.Empty;
                OpTextNum.Set(__instance, textNum + 1);
                return false;
            }

            bool processedCommand = false;
            if (kind == LineKind.Command)
            {
                processedCommand = true;
                while (kind == LineKind.Command)
                {
                    string wk = line.Replace("@", string.Empty);
                    OpWkSplitText.Set(__instance, wk);
                    string[] info = wk.Split(':');
                    OpImgChgInfo.Set(__instance, info);

                    bool scheduledTerminal = false;
                    if (info.Length >= 2)
                    {
                        string op = info[0];
                        if (op == "Img")
                        {
                            string path = "Image/02_CG/" + eventNo + "/" + info[1];
                            Texture2D tex = StoryCacheModule.ApplyTextureToImage(
                                OpBackImage.Get(__instance), path, Vector2.zero, 100f, scriptId + ":" + (textNum + 1));
                            if (tex != null)
                            {
                                OpTexture.Set(__instance, tex);
                                Image back = OpBackImage.Get(__instance);
                                if (back != null) back.color = new Color(255f, 255f, 255f, 1f);
                            }
                        }
                        else if (op == "Name")
                        {
                            GameObject nameObj = OpNameObj.Get(__instance);
                            if (info[1] == "Delete")
                            {
                                if (nameObj != null) nameObj.SetActive(false);
                                StoryCacheModule.ClearSlot(OpNameImg.Get(__instance));
                            }
                            else
                            {
                                string path = "Image/04_Name/" + info[1];
                                if (nameObj != null) nameObj.SetActive(true);
                                Image nameImg = OpNameImg.Get(__instance);
                                if (nameImg != null)
                                {
                                    Color c = nameImg.color;
                                    nameImg.color = new Color(c.r, c.g, c.b, 1f);
                                }
                                Texture2D tex = StoryCacheModule.ApplyTextureToImage(
                                    nameImg, path, Vector2.zero, 100f, scriptId + ":" + (textNum + 1));
                                if (tex != null) OpTexture.Set(__instance, tex);
                            }
                        }
                        else if (op == "Event")
                        {
                            string evName = info[1];
                            if (HasCallbackMethod(__instance, state, evName))
                            {
                                __instance.Invoke(evName, 0f);
                                OpWaitFlg.Set(__instance, 1);
                                if (IsTerminalEvent(evName)) scheduledTerminal = true;
                            }
                            else
                            {
                                GOS2ImprovePlugin.Log.LogWarning(string.Format(
                                    "[StoryBoundary] {0}:{1} missing OP Event callback '{2}'", scriptId, textNum + 1, evName));
                            }
                        }
                        else if (op == "BGM")
                        {
                            string cb = "BGM_" + info[1];
                            if (HasCallbackMethod(__instance, state, cb))
                                __instance.Invoke(cb, 0f);
                            else
                                GOS2ImprovePlugin.Log.LogWarning(string.Format("[StoryBoundary] {0}:{1} missing '{2}'", scriptId, textNum + 1, cb));
                        }
                        else if (op == "SE")
                        {
                            string cb = "SE_" + info[1];
                            if (HasCallbackMethod(__instance, state, cb))
                                __instance.Invoke(cb, 0f);
                            else
                                GOS2ImprovePlugin.Log.LogWarning(string.Format("[StoryBoundary] {0}:{1} missing '{2}'", scriptId, textNum + 1, cb));
                        }
                    }

                    textNum++;
                    OpTextNum.Set(__instance, textNum);
                    if (scheduledTerminal || state.IsTransitioning) return false;
                    kind = SafeReadLine(lines, textNum, out line);
                }

                if (OpWaitFlg.Get(__instance) != 0 || state.IsTransitioning)
                {
                    if (!state.IsTransitioning) StoryCacheModule.ScheduleLookaheadPreload(lines, textNum, "OP", eventNo);
                    return false;
                }
            }

            if (kind == LineKind.EndOfFile) return false;

            if (kind == LineKind.Empty)
            {
                TextMeshProUGUI msg = OpMsgText.Get(__instance);
                if (msg != null) msg.text = string.Empty;
                OpTextNum.Set(__instance, textNum + 1);
                return false;
            }

            string formatted = line.Replace("<>", "\n");
            OpAutoText.Set(__instance, formatted);
            IEnumerator prevRe = OpRe.Get(__instance);
            if (prevRe != null) __instance.StopCoroutine(prevRe);
            IEnumerator nextRe = (IEnumerator)OpCallMsgTextMethod.Invoke(__instance, new object[] { formatted });
            OpRe.Set(__instance, nextRe);
            if (nextRe != null) __instance.StartCoroutine(nextRe);

            int len = processedCommand ? formatted.Replace("<sprite=0>", "♡").Length : formatted.Length;
            int autoCnt = Math.Max(1, OpAutoCnt.Get(__instance));
            float interval = (float)(len / autoCnt);
            if (interval < 3f) interval = 3f;
            OpAutoInterval.Set(__instance, interval);

            OpTextNum.Set(__instance, textNum + 1);
            StoryCacheModule.ScheduleLookaheadPreload(lines, textNum + 1, "OP", eventNo);
            return false;
        }

        // ==================== Intro_LoadText.LoadText ====================
        private static bool IntroLoadTextPrefix(Intro_LoadText __instance)
        {
            ControllerState state = GetState(__instance);
            if (state.IsTransitioning) return false;

            string[] lines = IntroSplitText.Get(__instance);
            string eventNo = GameSystem.EventNo ?? string.Empty;
            string scriptId = "01_intro/" + eventNo;
            TelemetryModule.ActiveScriptId = scriptId;

            int textNum = IntroTextNum.Get(__instance);
            string line;
            LineKind kind = SafeReadLine(lines, textNum, out line);

            if (kind == LineKind.EndOfFile) return false;

            if (kind == LineKind.Empty)
            {
                TextMeshProUGUI msg = IntroMsgText.Get(__instance);
                if (msg != null) msg.text = string.Empty;
                IntroTextNum.Set(__instance, textNum + 1);
                return false;
            }

            bool processedCommand = false;
            if (kind == LineKind.Command)
            {
                processedCommand = true;
                while (kind == LineKind.Command)
                {
                    string wk = line.Replace("@", string.Empty);
                    if (GOS2ImprovePlugin.FixScript00606Right2.Value
                        && string.Equals(eventNo, "006_06", StringComparison.OrdinalIgnoreCase)
                        && (textNum + 1) == 203
                        && string.Equals(wk, "Right2:Delete", StringComparison.Ordinal))
                    {
                        wk = "Vector:Right2";
                    }

                    IntroWkSplitText.Set(__instance, wk);
                    string[] info = wk.Split(':');
                    IntroImgChgInfo.Set(__instance, info);

                    bool scheduledTerminal = false;
                    if (info.Length >= 2)
                    {
                        string op = info[0];
                        if (op == "Img" && info.Length >= 3)
                        {
                            Transform t = FindChildCached(__instance, state, "Character/" + info[1]);
                            if (t != null)
                            {
                                GameObject posObj = t.gameObject;
                                IntroCharaPos.Set(__instance, posObj);
                                if (info[2] == "Delete")
                                {
                                    IntroCharacterAnim.Set(__instance, posObj.GetComponent<Animator>());
                                    StoryCacheModule.ClearSlot(posObj.GetComponent<Image>());
                                    posObj.SetActive(false);
                                }
                                else
                                {
                                    Image chImg = posObj.GetComponent<Image>();
                                    IntroCharaImg.Set(__instance, chImg);
                                    string path = "Image/01_Scenario/" + info[2];
                                    Texture2D tex = StoryCacheModule.ApplyTextureToImage(
                                        chImg, path, Vector2.zero, 100f, scriptId + ":" + (textNum + 1));
                                    if (tex != null) IntroTexture.Set(__instance, tex);
                                    if (chImg != null)
                                    {
                                        Color c = chImg.color;
                                        chImg.color = new Color(c.r, c.g, c.b, 1f);
                                    }
                                    Animator anim = posObj.GetComponent<Animator>();
                                    IntroCharacterAnim.Set(__instance, anim);
                                    posObj.SetActive(true);
                                    if (anim != null) anim.Play("On", 0, 0f);
                                }
                            }
                        }
                        else if (op == "Name")
                        {
                            if (info[1] == "Delete")
                            {
                                Transform nameRoot = FindChildCached(__instance, state, "Name");
                                if (nameRoot != null)
                                {
                                    int childCount = nameRoot.childCount;
                                    for (int ci = 0; ci < childCount; ci++)
                                    {
                                        GameObject childGo = nameRoot.GetChild(ci).gameObject;
                                        StoryCacheModule.ClearSlot(childGo.GetComponent<Image>());
                                        childGo.SetActive(false);
                                    }
                                }
                            }
                            else if (info.Length >= 3)
                            {
                                Transform t = FindChildCached(__instance, state, "Name/" + info[1]);
                                if (t != null)
                                {
                                    GameObject nameObj = t.gameObject;
                                    IntroNameObj.Set(__instance, nameObj);
                                    if (info[2] == "Delete")
                                    {
                                        StoryCacheModule.ClearSlot(nameObj.GetComponent<Image>());
                                        nameObj.SetActive(false);
                                    }
                                    else
                                    {
                                        nameObj.SetActive(true);
                                        Image nameImg = nameObj.GetComponent<Image>();
                                        IntroNameImg.Set(__instance, nameImg);
                                        string path = "Image/04_Name/" + info[2];
                                        Texture2D tex = StoryCacheModule.ApplyTextureToImage(
                                            nameImg, path, Vector2.zero, 100f, scriptId + ":" + (textNum + 1));
                                        if (tex != null) IntroTexture.Set(__instance, tex);
                                        if (nameImg != null)
                                        {
                                            Color c = nameImg.color;
                                            nameImg.color = new Color(c.r, c.g, c.b, 1f);
                                        }
                                    }
                                }
                            }
                        }
                        else if (op == "FontSize")
                        {
                            int fs;
                            if (int.TryParse(info[1], out fs))
                            {
                                TextMeshProUGUI msg = IntroMsgText.Get(__instance);
                                if (msg != null) msg.fontSize = (float)fs;
                            }
                        }
                        else if (op == "Vector")
                        {
                            string target = info[1];
                            if (GOS2ImprovePlugin.TrimVectorWhitespace.Value && target != null)
                            {
                                target = target.Trim(' ', '\t', '\u3000');
                            }
                            GameObject vecParent = IntroVectorParentObj.Get(__instance);
                            GameObject msgBoxObj = IntroMesageBoxObj.Get(__instance);
                            TextMeshProUGUI msg = IntroMsgText.Get(__instance);

                            if (target == "Delete")
                            {
                                if (vecParent != null)
                                {
                                    Transform vt = vecParent.transform;
                                    for (int ci = 0; ci < vt.childCount; ci++)
                                    {
                                        vt.GetChild(ci).gameObject.SetActive(false);
                                    }
                                }
                                if (msg != null) msg.color = new Color(255f, 255f, 255f, 1f);
                                if (msgBoxObj != null) msgBoxObj.SetActive(false);
                            }
                            else
                            {
                                if (msgBoxObj != null) msgBoxObj.SetActive(true);
                                if (msg != null) msg.color = new Color(0f, 0f, 0f, 1f);
                                Image boxImg = IntroMesageBox.Get(__instance);
                                if (boxImg != null)
                                {
                                    Color c = boxImg.color;
                                    boxImg.color = new Color(c.r, c.g, c.b, 1f);
                                }
                                if (vecParent != null)
                                {
                                    Transform vt = vecParent.transform;
                                    bool bothLeft = (target == "Left1_2");
                                    for (int ci = 0; ci < vt.childCount; ci++)
                                    {
                                        GameObject childGo = vt.GetChild(ci).gameObject;
                                        string cn = childGo.name;
                                        bool active = bothLeft ? (cn == "Left1" || cn == "Left2") : (cn == target);
                                        childGo.SetActive(active);
                                    }
                                }
                            }
                        }
                        else if (op == "Back")
                        {
                            int backIdx;
                            if (int.TryParse(info[1], out backIdx) && backIdx >= 1 && backIdx <= 8 && IntroOnBackMethods[backIdx] != null)
                            {
                                IntroOnBackMethods[backIdx].Invoke(__instance, null);
                            }
                        }
                        else if (op == "Event")
                        {
                            string evName = info[1];
                            if (GOS2ImprovePlugin.FixScript00902OffMesageBacks.Value && evName == "OffMesageBacks")
                            {
                                evName = "OffMesageBack";
                            }
                            if (info.Length >= 3)
                            {
                                IntroSpImageName.Set(__instance, info[2]);
                            }
                            if (HasCallbackMethod(__instance, state, evName))
                            {
                                IntroWaitFlg.Set(__instance, 1);
                                __instance.Invoke(evName, 0f);
                                if (IsTerminalEvent(evName)) scheduledTerminal = true;
                            }
                            else
                            {
                                GOS2ImprovePlugin.Log.LogWarning(string.Format(
                                    "[StoryBoundary] {0}:{1} missing Intro Event callback '{2}' (WaitFlg not locked)",
                                    scriptId, textNum + 1, evName));
                            }
                        }
                        else if (op == "BGM")
                        {
                            string cb = "BGM_" + info[1];
                            if (HasCallbackMethod(__instance, state, cb))
                                __instance.Invoke(cb, 0f);
                            else
                                GOS2ImprovePlugin.Log.LogWarning(string.Format("[StoryBoundary] {0}:{1} missing '{2}'", scriptId, textNum + 1, cb));
                        }
                        else if (op == "SE")
                        {
                            string cb = "SE_" + info[1];
                            if (HasCallbackMethod(__instance, state, cb))
                                __instance.Invoke(cb, 0f);
                            else
                                GOS2ImprovePlugin.Log.LogWarning(string.Format("[StoryBoundary] {0}:{1} missing '{2}'", scriptId, textNum + 1, cb));
                        }
                        else if (op == "Anim" && info.Length >= 3)
                        {
                            Transform t = FindChildCached(__instance, state, "Character/" + info[1]);
                            if (t != null)
                            {
                                IntroCharaPos.Set(__instance, t.gameObject);
                                Animator anim = t.gameObject.GetComponent<Animator>();
                                IntroCharacterAnim.Set(__instance, anim);
                                if (anim != null) anim.Play(info[2], 0, 0f);
                            }
                        }
                        else if (op == "Icon" && info.Length >= 4)
                        {
                            Transform posT = FindChildCached(__instance, state, "AnimIcon/" + info[1]);
                            Transform iconT = FindChildCached(__instance, state, "AnimIcon/" + info[1] + "/Icon");
                            if (posT != null && iconT != null)
                            {
                                GameObject iconPos = posT.gameObject;
                                IntroIconPos.Set(__instance, iconPos);
                                Animator iconAnim = iconT.GetComponent<Animator>();
                                IntroIconAnim.Set(__instance, iconAnim);
                                Vector3 lp = iconPos.transform.localPosition;
                                if (info[2] == "Top") iconPos.transform.localPosition = new Vector3(lp.x, 300f, lp.z);
                                else if (info[2] == "Mid") iconPos.transform.localPosition = new Vector3(lp.x, 200f, lp.z);
                                else if (info[2] == "Btm") iconPos.transform.localPosition = new Vector3(lp.x, 100f, lp.z);
                                if (iconAnim != null) iconAnim.Play(info[3], 0, 0f);
                            }
                        }
                        else
                        {
                            GOS2ImprovePlugin.Log.LogWarning(string.Format(
                                "[StoryBoundary] {0}:{1} unrecognized Intro command '{2}'", scriptId, textNum + 1, line));
                        }
                    }

                    textNum++;
                    IntroTextNum.Set(__instance, textNum);
                    if (scheduledTerminal || state.IsTransitioning) return false;
                    kind = SafeReadLine(lines, textNum, out line);
                }

                if (IntroWaitFlg.Get(__instance) != 0 || state.IsTransitioning)
                {
                    if (!state.IsTransitioning) StoryCacheModule.ScheduleLookaheadPreload(lines, textNum, "Intro", eventNo);
                    return false;
                }
            }

            if (kind == LineKind.EndOfFile) return false;

            if (kind == LineKind.Empty)
            {
                TextMeshProUGUI msg = IntroMsgText.Get(__instance);
                if (msg != null) msg.text = string.Empty;
                IntroTextNum.Set(__instance, textNum + 1);
                return false;
            }

            string formatted = line.Replace("<>", "\n");
            IntroAutoText.Set(__instance, formatted);
            IEnumerator prevRe = IntroRe.Get(__instance);
            if (prevRe != null) __instance.StopCoroutine(prevRe);
            IEnumerator nextRe = (IEnumerator)IntroCallMsgTextMethod.Invoke(__instance, new object[] { formatted });
            IntroRe.Set(__instance, nextRe);
            if (nextRe != null) __instance.StartCoroutine(nextRe);

            int len = processedCommand ? formatted.Replace("<sprite=0>", "♡").Length : formatted.Length;
            int autoCnt = Math.Max(1, IntroAutoCnt.Get(__instance));
            float interval = (float)(len / autoCnt);
            if (interval < 3f) interval = 3f;
            IntroAutoInterval.Set(__instance, interval);

            IntroTextNum.Set(__instance, textNum + 1);
            StoryCacheModule.ScheduleLookaheadPreload(lines, textNum + 1, "Intro", eventNo);
            return false;
        }

        // ==================== Event_LoadText.LoadText ====================
        private static bool EventLoadTextPrefix(Event_LoadText __instance)
        {
            ControllerState state = GetState(__instance);
            if (state.IsTransitioning) return false;

            string[] lines = EventSplitText.Get(__instance);
            string eventNo = GameSystem.EventNo ?? string.Empty;
            string scriptId = "02_event/" + eventNo;
            TelemetryModule.ActiveScriptId = scriptId;

            int textNum = EventTextNum.Get(__instance);
            string line;
            LineKind kind = SafeReadLine(lines, textNum, out line);

            if (kind == LineKind.EndOfFile) return false;

            if (kind == LineKind.Empty)
            {
                TextMeshProUGUI msg = EventMsgText.Get(__instance);
                if (msg != null) msg.text = string.Empty;
                EventTextNum.Set(__instance, textNum + 1);
                return false;
            }

            bool processedCommand = false;
            if (kind == LineKind.Command)
            {
                processedCommand = true;
                while (kind == LineKind.Command)
                {
                    string wk = line.Replace("@", string.Empty);
                    EventWkSplitText.Set(__instance, wk);
                    string[] info = wk.Split(':');
                    EventImgChgInfo.Set(__instance, info);

                    bool scheduledTerminal = false;
                    if (info.Length >= 2)
                    {
                        string op = info[0];
                        if (op == "Img")
                        {
                            string path = "Image/02_CG/" + eventNo + "/" + info[1];
                            Texture2D tex = StoryCacheModule.ApplyTextureToImage(
                                EventBackImage.Get(__instance), path, Vector2.zero, 100f, scriptId + ":" + (textNum + 1));
                            if (tex != null) EventTexture.Set(__instance, tex);
                        }
                        else if (op == "Name")
                        {
                            GameObject nameObj = EventNameObj.Get(__instance);
                            if (info[1] == "Delete")
                            {
                                if (nameObj != null) nameObj.SetActive(false);
                                StoryCacheModule.ClearSlot(EventNameImg.Get(__instance));
                                TextMeshProUGUI msg = EventMsgText.Get(__instance);
                                if (msg != null) msg.text = string.Empty;
                            }
                            else
                            {
                                if (nameObj != null) nameObj.SetActive(true);
                                Image nameImg = EventNameImg.Get(__instance);
                                if (nameImg != null)
                                {
                                    Color c = nameImg.color;
                                    nameImg.color = new Color(c.r, c.g, c.b, 1f);
                                }
                                string path = "Image/04_Name/" + info[1];
                                Texture2D tex = StoryCacheModule.ApplyTextureToImage(
                                    nameImg, path, Vector2.zero, 100f, scriptId + ":" + (textNum + 1));
                                if (tex != null) EventTexture.Set(__instance, tex);
                            }
                        }
                        else if (op == "FontSize")
                        {
                            int fs;
                            if (int.TryParse(info[1], out fs))
                            {
                                TextMeshProUGUI msg = EventMsgText.Get(__instance);
                                if (msg != null) msg.fontSize = (float)fs;
                            }
                        }
                        else if (op == "Event")
                        {
                            string evName = info[1];
                            if (HasCallbackMethod(__instance, state, evName))
                            {
                                __instance.Invoke(evName, 0f);
                                EventWaitFlg.Set(__instance, 1);
                                if (IsTerminalEvent(evName)) scheduledTerminal = true;
                            }
                            else
                            {
                                GOS2ImprovePlugin.Log.LogWarning(string.Format(
                                    "[StoryBoundary] {0}:{1} missing Event callback '{2}'", scriptId, textNum + 1, evName));
                            }
                        }
                        else if (op == "BGM")
                        {
                            string cb = "BGM_" + info[1];
                            if (HasCallbackMethod(__instance, state, cb))
                                __instance.Invoke(cb, 0f);
                            else
                                GOS2ImprovePlugin.Log.LogWarning(string.Format("[StoryBoundary] {0}:{1} missing '{2}'", scriptId, textNum + 1, cb));
                        }
                        else if (op == "SE")
                        {
                            string cb = "SE_" + info[1];
                            if (HasCallbackMethod(__instance, state, cb))
                                __instance.Invoke(cb, 0f);
                            else
                                GOS2ImprovePlugin.Log.LogWarning(string.Format("[StoryBoundary] {0}:{1} missing '{2}'", scriptId, textNum + 1, cb));
                        }
                    }

                    textNum++;
                    EventTextNum.Set(__instance, textNum);
                    if (scheduledTerminal || state.IsTransitioning) return false;
                    kind = SafeReadLine(lines, textNum, out line);
                }

                if (EventWaitFlg.Get(__instance) != 0 || state.IsTransitioning)
                {
                    if (!state.IsTransitioning) StoryCacheModule.ScheduleLookaheadPreload(lines, textNum, "Event", eventNo);
                    return false;
                }
            }

            if (kind == LineKind.EndOfFile) return false;

            if (kind == LineKind.Empty)
            {
                TextMeshProUGUI msg = EventMsgText.Get(__instance);
                if (msg != null) msg.text = string.Empty;
                EventTextNum.Set(__instance, textNum + 1);
                return false;
            }

            string formatted = line.Replace("<>", "\n");
            EventAutoText.Set(__instance, formatted);
            IEnumerator prevRe = EventRe.Get(__instance);
            if (prevRe != null) __instance.StopCoroutine(prevRe);
            IEnumerator nextRe = (IEnumerator)EventCallMsgTextMethod.Invoke(__instance, new object[] { formatted });
            EventRe.Set(__instance, nextRe);
            if (nextRe != null) __instance.StartCoroutine(nextRe);

            int len = processedCommand ? formatted.Replace("<sprite=0>", "♡").Length : formatted.Length;
            int autoCnt = Math.Max(1, EventAutoCnt.Get(__instance));
            float interval = (float)(len / autoCnt);
            if (interval < 3f) interval = 3f;
            EventAutoInterval.Set(__instance, interval);

            EventTextNum.Set(__instance, textNum + 1);
            StoryCacheModule.ScheduleLookaheadPreload(lines, textNum + 1, "Event", eventNo);
            return false;
        }
    }
}
