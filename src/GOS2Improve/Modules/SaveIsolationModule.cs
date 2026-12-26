using System;
using System.IO;
using System.Reflection;
using HarmonyLib;

namespace GOS2Improve.Modules
{
    internal static class SaveIsolationModule
    {
        private static string _isolatedRoot;

        public static string IsolatedRoot
        {
            get { return _isolatedRoot; }
        }

        public static void Initialize(Harmony harmony)
        {
            string subdir = GOS2ImprovePlugin.IsolatedSaveSubdir.Value;
            if (string.IsNullOrEmpty(subdir))
            {
                subdir = "GOS2_IsolatedSave";
            }

            _isolatedRoot = Path.IsPathRooted(subdir)
                ? subdir
                : Path.Combine(GOS2ImprovePlugin.GetGameRootDir(), subdir);

            try
            {
                Directory.CreateDirectory(_isolatedRoot);
            }
            catch (Exception ex)
            {
                GOS2ImprovePlugin.Log.LogError("[SaveIsolation] Failed to create dir: " + ex);
                return;
            }

            ApplyES3Redirect(harmony);
            GOS2ImprovePlugin.Log.LogInfo("[SaveIsolation] Active -> " + _isolatedRoot);
        }

        private static void ApplyES3Redirect(Harmony harmony)
        {
            try
            {
                Type es3IoType = AccessTools.TypeByName("ES3Internal.ES3IO") ?? AccessTools.TypeByName("ES3IO");
                if (es3IoType != null)
                {
                    FieldInfo field = AccessTools.Field(es3IoType, "persistentDataPath");
                    if (field != null)
                    {
                        field.SetValue(null, _isolatedRoot);
                    }

                    ConstructorInfo cctor = es3IoType.TypeInitializer;
                    if (cctor != null)
                    {
                        harmony.Patch(cctor, postfix: new HarmonyMethod(typeof(SaveIsolationModule), "ES3IOCctorPostfix"));
                    }
                }

                Type es3SettingsType = AccessTools.TypeByName("ES3Settings");
                if (es3SettingsType != null)
                {
                    MethodInfo fullPathGetter = AccessTools.PropertyGetter(es3SettingsType, "FullPath");
                    if (fullPathGetter != null)
                    {
                        harmony.Patch(fullPathGetter, postfix: new HarmonyMethod(typeof(SaveIsolationModule), "ES3FullPathPostfix"));
                    }
                }
            }
            catch (Exception ex)
            {
                GOS2ImprovePlugin.Log.LogWarning("[SaveIsolation] Partial ES3 hook warning: " + ex.Message);
            }
        }

        private static void ES3IOCctorPostfix()
        {
            try
            {
                Type es3IoType = AccessTools.TypeByName("ES3Internal.ES3IO") ?? AccessTools.TypeByName("ES3IO");
                if (es3IoType != null)
                {
                    FieldInfo field = AccessTools.Field(es3IoType, "persistentDataPath");
                    if (field != null && !string.IsNullOrEmpty(_isolatedRoot))
                    {
                        field.SetValue(null, _isolatedRoot);
                    }
                }
            }
            catch { }
        }

        private static void ES3FullPathPostfix(ref string __result)
        {
            if (string.IsNullOrEmpty(__result) || string.IsNullOrEmpty(_isolatedRoot))
            {
                return;
            }

            string origPersistent = UnityEngine.Application.persistentDataPath;
            if (!string.IsNullOrEmpty(origPersistent))
            {
                string normOrig = origPersistent.Replace('\\', '/').TrimEnd('/');
                string normRes = __result.Replace('\\', '/');
                if (normRes.StartsWith(normOrig, StringComparison.OrdinalIgnoreCase))
                {
                    string rel = normRes.Substring(normOrig.Length).TrimStart('/');
                    __result = Path.Combine(_isolatedRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                }
            }
        }
    }
}
