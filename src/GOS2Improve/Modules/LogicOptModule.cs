using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GOS2Improve.Modules
{
    internal static class LogicOptModule
    {
        private static readonly Dictionary<long, Transform> _childCache = new Dictionary<long, Transform>();
        private static readonly Dictionary<string, GameObject> _goFindCache = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private static string _cachedActiveSceneName = string.Empty;
        private static bool _sceneHooked;

        private static readonly MethodInfo MiTransformFind = AccessTools.Method(typeof(Transform), "Find", new[] { typeof(string) });
        private static readonly MethodInfo MiGameObjectSetActive = AccessTools.Method(typeof(GameObject), "SetActive", new[] { typeof(bool) });
        private static readonly MethodInfo MiBehaviourSetEnabled = AccessTools.PropertySetter(typeof(Behaviour), "enabled");
        private static readonly MethodInfo MiGameObjectFind = AccessTools.Method(typeof(GameObject), "Find", new[] { typeof(string) });
        private static readonly MethodInfo MiComponentGetTag = AccessTools.PropertyGetter(typeof(Component), "tag");
        private static readonly MethodInfo MiComponentCompareTag = AccessTools.Method(typeof(Component), "CompareTag", new[] { typeof(string) });
        private static readonly MethodInfo MiStringEq = AccessTools.Method(typeof(string), "op_Equality", new[] { typeof(string), typeof(string) });
        private static readonly MethodInfo MiSceneGetName = AccessTools.PropertyGetter(typeof(Scene), "name");

        private static readonly MethodInfo MiCachedFindChild = AccessTools.Method(typeof(LogicOptModule), "CachedFindChild");
        private static readonly MethodInfo MiFastSetActive = AccessTools.Method(typeof(LogicOptModule), "FastSetActive");
        private static readonly MethodInfo MiFastSetEnabled = AccessTools.Method(typeof(LogicOptModule), "FastSetEnabled");
        private static readonly MethodInfo MiCachedFindGameObject = AccessTools.Method(typeof(LogicOptModule), "CachedFindGameObject");
        private static readonly MethodInfo MiCachedSceneName = AccessTools.Method(typeof(LogicOptModule), "GetCachedSceneName");

        public static void Initialize(Harmony harmony)
        {
            if (!_sceneHooked)
            {
                _sceneHooked = true;
                _cachedActiveSceneName = SceneManager.GetActiveScene().name;
                SceneManager.activeSceneChanged += OnActiveSceneChanged;
                SceneManager.sceneUnloaded += OnSceneUnloaded;
            }

            if (GOS2ImprovePlugin.EnablePlayerOpt.Value)
            {
                MethodInfo m = AccessTools.Method(typeof(PlayerController), "Update");
                if (m != null)
                {
                    harmony.Patch(m, transpiler: new HarmonyMethod(typeof(LogicOptModule), "PlayerUpdateTranspiler"));
                }
            }

            if (GOS2ImprovePlugin.EnableCollisionOpt.Value)
            {
                MethodInfo m = AccessTools.Method(typeof(PlayerCollisionController), "OnTriggerStay2D");
                if (m != null)
                {
                    harmony.Patch(m, transpiler: new HarmonyMethod(typeof(LogicOptModule), "CollisionTriggerTranspiler"));
                }
            }

            if (GOS2ImprovePlugin.EnableCursorOpt.Value)
            {
                MethodInfo m = AccessTools.Method(typeof(CursorController), "Update");
                if (m != null)
                {
                    harmony.Patch(m, transpiler: new HarmonyMethod(typeof(LogicOptModule), "CursorUpdateTranspiler"));
                }
            }

            if (GOS2ImprovePlugin.EnableBoss011Opt.Value)
            {
                MethodInfo m = AccessTools.Method(typeof(Boss011Controller), "Update");
                if (m != null)
                {
                    harmony.Patch(m, transpiler: new HarmonyMethod(typeof(LogicOptModule), "Boss011UpdateTranspiler"));
                }
            }

            GOS2ImprovePlugin.Log.LogInfo(string.Format(
                "[LogicOpt] Active (Player={0}, Collision={1}, Cursor={2}, Boss011={3})",
                GOS2ImprovePlugin.EnablePlayerOpt.Value,
                GOS2ImprovePlugin.EnableCollisionOpt.Value,
                GOS2ImprovePlugin.EnableCursorOpt.Value,
                GOS2ImprovePlugin.EnableBoss011Opt.Value));
        }

        private static void OnActiveSceneChanged(Scene prev, Scene next)
        {
            _cachedActiveSceneName = next.name ?? string.Empty;
            _childCache.Clear();
            _goFindCache.Clear();
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            _childCache.Clear();
            _goFindCache.Clear();
        }

        // ==================== Runtime Helpers ====================
        public static Transform CachedFindChild(Transform parent, string path)
        {
            if (parent == null || string.IsNullOrEmpty(path)) return null;
            long key = (((long)parent.GetInstanceID()) << 32) ^ (uint)path.GetHashCode();
            Transform cached;
            if (_childCache.TryGetValue(key, out cached) && cached != null)
            {
                return cached;
            }
            Transform found = parent.Find(path);
            if (found != null)
            {
                _childCache[key] = found;
            }
            return found;
        }

        public static void FastSetActive(GameObject go, bool active)
        {
            if (go == null) return;
            if (go.activeSelf != active)
            {
                go.SetActive(active);
            }
        }

        public static void FastSetEnabled(Behaviour b, bool enabled)
        {
            if (b == null) return;
            if (b.enabled != enabled)
            {
                b.enabled = enabled;
            }
        }

        public static GameObject CachedFindGameObject(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            GameObject cached;
            if (_goFindCache.TryGetValue(name, out cached) && cached != null)
            {
                return cached;
            }
            GameObject found = GameObject.Find(name);
            if (found != null)
            {
                _goFindCache[name] = found;
            }
            return found;
        }

        public static string GetCachedSceneName(ref Scene scene)
        {
            if (!string.IsNullOrEmpty(_cachedActiveSceneName))
            {
                return _cachedActiveSceneName;
            }
            _cachedActiveSceneName = scene.name ?? string.Empty;
            return _cachedActiveSceneName;
        }

        // ==================== Transpilers ====================
        private static IEnumerable<CodeInstruction> PlayerUpdateTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            int findCount = 0, setActiveCount = 0, setEnabledCount = 0;
            foreach (CodeInstruction ci in instructions)
            {
                if (ci.Calls(MiTransformFind))
                {
                    findCount++;
                    yield return new CodeInstruction(OpCodes.Call, MiCachedFindChild) { labels = ci.labels, blocks = ci.blocks };
                }
                else if (ci.Calls(MiGameObjectSetActive))
                {
                    setActiveCount++;
                    yield return new CodeInstruction(OpCodes.Call, MiFastSetActive) { labels = ci.labels, blocks = ci.blocks };
                }
                else if (ci.Calls(MiBehaviourSetEnabled))
                {
                    setEnabledCount++;
                    yield return new CodeInstruction(OpCodes.Call, MiFastSetEnabled) { labels = ci.labels, blocks = ci.blocks };
                }
                else
                {
                    yield return ci;
                }
            }
            GOS2ImprovePlugin.Log.LogInfo(string.Format(
                "[LogicOpt] PlayerController.Update patched: Find={0}, SetActive={1}, SetEnabled={2}",
                findCount, setActiveCount, setEnabledCount));
        }

        private static IEnumerable<CodeInstruction> CollisionTriggerTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            int replaced = 0;

            for (int i = 0; i < list.Count; i++)
            {
                // Pattern: callvirt Component.get_tag -> ldstr "Tag" -> call String.op_Equality
                // Replace with: ldstr "Tag" -> callvirt Component.CompareTag (zero managed string allocation!)
                if (i + 2 < list.Count
                    && list[i].Calls(MiComponentGetTag)
                    && list[i + 1].opcode == OpCodes.Ldstr
                    && list[i + 2].Calls(MiStringEq))
                {
                    CodeInstruction ldstr = new CodeInstruction(OpCodes.Ldstr, list[i + 1].operand);
                    ldstr.labels.AddRange(list[i].labels);
                    ldstr.blocks.AddRange(list[i].blocks);

                    CodeInstruction cmp = new CodeInstruction(OpCodes.Callvirt, MiComponentCompareTag);
                    yield return ldstr;
                    yield return cmp;
                    replaced++;
                    i += 2;
                    continue;
                }
                yield return list[i];
            }

            GOS2ImprovePlugin.Log.LogInfo(string.Format(
                "[LogicOpt] PlayerCollisionController.OnTriggerStay2D patched: CompareTag={0}", replaced));
        }

        private static IEnumerable<CodeInstruction> CursorUpdateTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            int findCount = 0, sceneNameCount = 0;
            foreach (CodeInstruction ci in instructions)
            {
                if (ci.Calls(MiGameObjectFind))
                {
                    findCount++;
                    yield return new CodeInstruction(OpCodes.Call, MiCachedFindGameObject) { labels = ci.labels, blocks = ci.blocks };
                }
                else if (ci.Calls(MiSceneGetName))
                {
                    sceneNameCount++;
                    yield return new CodeInstruction(OpCodes.Call, MiCachedSceneName) { labels = ci.labels, blocks = ci.blocks };
                }
                else
                {
                    yield return ci;
                }
            }
            GOS2ImprovePlugin.Log.LogInfo(string.Format(
                "[LogicOpt] CursorController.Update patched: GameObject.Find={0}, Scene.name={1}",
                findCount, sceneNameCount));
        }

        private static IEnumerable<CodeInstruction> Boss011UpdateTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            int findCount = 0, goFindCount = 0, setActiveCount = 0;
            foreach (CodeInstruction ci in instructions)
            {
                if (ci.Calls(MiTransformFind))
                {
                    findCount++;
                    yield return new CodeInstruction(OpCodes.Call, MiCachedFindChild) { labels = ci.labels, blocks = ci.blocks };
                }
                else if (ci.Calls(MiGameObjectFind))
                {
                    goFindCount++;
                    yield return new CodeInstruction(OpCodes.Call, MiCachedFindGameObject) { labels = ci.labels, blocks = ci.blocks };
                }
                else if (ci.Calls(MiGameObjectSetActive))
                {
                    setActiveCount++;
                    yield return new CodeInstruction(OpCodes.Call, MiFastSetActive) { labels = ci.labels, blocks = ci.blocks };
                }
                else
                {
                    yield return ci;
                }
            }
            GOS2ImprovePlugin.Log.LogInfo(string.Format(
                "[LogicOpt] Boss011Controller.Update patched: Transform.Find={0}, GO.Find={1}, SetActive={2}",
                findCount, goFindCount, setActiveCount));
        }
    }
}
