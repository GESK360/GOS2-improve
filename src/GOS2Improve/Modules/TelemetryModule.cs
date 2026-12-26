using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GOS2Improve.Modules
{
    internal static class TelemetryModule
    {
        private static TelemetryRunner _runner;
        private static int _runSeq;

        // Per-segment counters (incremented by other modules with minimal overhead)
        internal static int LoadCount;
        internal static int SpriteCreateCount;
        internal static int CacheHitCount;
        internal static double TotalLoadMs;
        internal static double TotalSpriteCreateMs;
        internal static int ExceptionCount;
        internal static string ActiveScriptId = "";

        public static void Initialize(GameObject host)
        {
            if (_runner != null) return;
            _runner = host.AddComponent<TelemetryRunner>();
            UnityEngine.Object.DontDestroyOnLoad(host);
            GOS2ImprovePlugin.Log.LogInfo("[Telemetry] Buffered profiler active.");
        }

        internal static void RecordLoad(double elapsedMs)
        {
            LoadCount++;
            TotalLoadMs += elapsedMs;
        }

        internal static void RecordSpriteCreate(double elapsedMs)
        {
            SpriteCreateCount++;
            TotalSpriteCreateMs += elapsedMs;
        }

        internal static void RecordCacheHit()
        {
            CacheHitCount++;
        }

        internal static void ResetSegmentCounters()
        {
            LoadCount = 0;
            SpriteCreateCount = 0;
            CacheHitCount = 0;
            TotalLoadMs = 0.0;
            TotalSpriteCreateMs = 0.0;
            ExceptionCount = 0;
        }

        private class TelemetryRunner : MonoBehaviour
        {
            private readonly List<float> _frameMs = new List<float>(36000);
            private string _sceneName = "";
            private float _sceneStartRealtime;
            private float _firstFrameMs = -1f;
            private int _gc0Start;
            private int _gc1Start;
            private int _gc2Start;
            private long _peakPrivateBytes;
            private string _outputDir;
            private string _csvPath;
            private Process _proc;

            private void Awake()
            {
                _proc = Process.GetCurrentProcess();
                string cfgDir = GOS2ImprovePlugin.TelemetryOutputDir.Value;
                _outputDir = Path.IsPathRooted(cfgDir)
                    ? cfgDir
                    : Path.Combine(GOS2ImprovePlugin.GetGameRootDir(), cfgDir);
                Directory.CreateDirectory(_outputDir);
                _csvPath = Path.Combine(_outputDir, "bench_records.csv");

                if (!File.Exists(_csvPath))
                {
                    File.WriteAllText(_csvPath,
                        "版本,构建摘要,用例ID,开关组合,运行序号,首次或重复,阶段,分辨率,刷新率Hz,垂直同步,目标FPS,时长秒,帧数,P50毫秒,P95毫秒,P99毫秒,最长帧毫秒,超过33.3毫秒帧数,超过50毫秒帧数,超过100毫秒帧数,首次可操作毫秒,加载次数,创建Sprite次数,缓存命中次数,GC次数,私有内存峰值MiB,退场稳定内存MiB,显存峰值MiB,异常数,功能结果,原始记录路径,备注\r\n",
                        new UTF8Encoding(true));
                }

                Application.logMessageReceived += OnLogMessage;
                SceneManager.sceneLoaded += OnSceneLoaded;
                SceneManager.sceneUnloaded += OnSceneUnloaded;
                BeginSegment(SceneManager.GetActiveScene().name);
            }

            private void OnDestroy()
            {
                FlushSegment("exit");
                Application.logMessageReceived -= OnLogMessage;
                SceneManager.sceneLoaded -= OnSceneLoaded;
                SceneManager.sceneUnloaded -= OnSceneUnloaded;
            }

            private void OnApplicationQuit()
            {
                FlushSegment("quit");
            }

            private void OnLogMessage(string condition, string stackTrace, LogType type)
            {
                if (type == LogType.Exception)
                {
                    ExceptionCount++;
                }
            }

            private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
            {
                BeginSegment(scene.name);
            }

            private void OnSceneUnloaded(Scene scene)
            {
                FlushSegment(scene.name);
            }

            private void BeginSegment(string sceneName)
            {
                _sceneName = sceneName ?? "unknown";
                _frameMs.Clear();
                _sceneStartRealtime = Time.realtimeSinceStartup;
                _firstFrameMs = -1f;
                _gc0Start = GC.CollectionCount(0);
                _gc1Start = GC.CollectionCount(1);
                _gc2Start = GC.CollectionCount(2);
                _peakPrivateBytes = SamplePrivateBytes();
                ResetSegmentCounters();
            }

            private void Update()
            {
                float dtMs = Time.unscaledDeltaTime * 1000f;
                if (_firstFrameMs < 0f)
                {
                    _firstFrameMs = (Time.realtimeSinceStartup - _sceneStartRealtime) * 1000f;
                }
                _frameMs.Add(dtMs);

                if ((_frameMs.Count & 63) == 0)
                {
                    long cur = SamplePrivateBytes();
                    if (cur > _peakPrivateBytes) _peakPrivateBytes = cur;
                }
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct PROCESS_MEMORY_COUNTERS_EX
            {
                public uint cb;
                public uint PageFaultCount;
                public UIntPtr PeakWorkingSetSize;
                public UIntPtr WorkingSetSize;
                public UIntPtr QuotaPeakPagedPoolUsage;
                public UIntPtr QuotaPagedPoolUsage;
                public UIntPtr QuotaPeakNonPagedPoolUsage;
                public UIntPtr QuotaNonPagedPoolUsage;
                public UIntPtr PagefileUsage;
                public UIntPtr PeakPagefileUsage;
                public UIntPtr PrivateUsage;
            }

            [DllImport("psapi.dll", SetLastError = true)]
            private static extern bool GetProcessMemoryInfo(IntPtr hProcess, out PROCESS_MEMORY_COUNTERS_EX counters, uint size);

            [DllImport("kernel32.dll")]
            private static extern IntPtr GetCurrentProcess();

            private long SamplePrivateBytes()
            {
                try
                {
                    PROCESS_MEMORY_COUNTERS_EX counters;
                    uint cb = (uint)Marshal.SizeOf(typeof(PROCESS_MEMORY_COUNTERS_EX));
                    if (GetProcessMemoryInfo(GetCurrentProcess(), out counters, cb))
                    {
                        ulong priv = counters.PrivateUsage.ToUInt64();
                        if (priv > 0) return (long)priv;
                        return (long)counters.WorkingSetSize.ToUInt64();
                    }
                }
                catch { }
                try
                {
                    _proc.Refresh();
                    return _proc.PrivateMemorySize64;
                }
                catch
                {
                    return 0L;
                }
            }

            private void FlushSegment(string reason)
            {
                int n = _frameMs.Count;
                if (n < 5) return;

                _runSeq++;
                float durationSec = Mathf.Max(0.001f, Time.realtimeSinceStartup - _sceneStartRealtime);
                long endPrivateBytes = SamplePrivateBytes();
                if (endPrivateBytes > _peakPrivateBytes) _peakPrivateBytes = endPrivateBytes;

                int gcDelta = (GC.CollectionCount(0) - _gc0Start)
                            + (GC.CollectionCount(1) - _gc1Start)
                            + (GC.CollectionCount(2) - _gc2Start);

                int over33 = 0, over50 = 0, over100 = 0;
                float maxMs = 0f;
                float[] sorted = _frameMs.ToArray();
                for (int i = 0; i < n; i++)
                {
                    float v = sorted[i];
                    if (v > maxMs) maxMs = v;
                    if (v > 33.3f) over33++;
                    if (v > 50.0f) over50++;
                    if (v > 100.0f) over100++;
                }
                Array.Sort(sorted);
                float p50 = Percentile(sorted, 0.50);
                float p95 = Percentile(sorted, 0.95);
                float p99 = Percentile(sorted, 0.99);

                string rawFile = string.Format("frames_{0:D4}_{1}.csv", _runSeq, SanitizeFileName(_sceneName));
                string rawPath = Path.Combine(_outputDir, rawFile);
                try
                {
                    StringBuilder rawSb = new StringBuilder(n * 8);
                    rawSb.AppendLine("frame,ms");
                    for (int i = 0; i < n; i++)
                    {
                        rawSb.Append(i).Append(',').Append(_frameMs[i].ToString("F3", CultureInfo.InvariantCulture)).AppendLine();
                    }
                    File.WriteAllText(rawPath, rawSb.ToString(), Encoding.UTF8);
                }
                catch { rawPath = ""; }

                string resStr = string.Format("{0}x{1}", Screen.width, Screen.height);
                int refreshHz = Screen.currentResolution.refreshRate;
                string note = string.Format("script={0};loadMs={1:F2};spriteMs={2:F2};sceneLoadMs={3:F1};reason={4}",
                    ActiveScriptId, TotalLoadMs, TotalSpriteCreateMs, SceneLoadOptModule.LastSceneLoadMs, reason);

                string row = string.Format(CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10},{11:F2},{12},{13:F2},{14:F2},{15:F2},{16:F2},{17},{18},{19},{20:F2},{21},{22},{23},{24},{25:F2},{26:F2},{27},{28},{29},{30},{31}\r\n",
                    CsvEsc(GOS2ImprovePlugin.TelemetryBuildTag.Value),
                    CsvEsc(GOS2ImprovePlugin.PluginVersion),
                    CsvEsc(GOS2ImprovePlugin.TelemetryCaseId.Value),
                    CsvEsc(GOS2ImprovePlugin.ActiveSwitchProfile),
                    _runSeq,
                    _runSeq == 1 ? "first" : "repeat",
                    CsvEsc(_sceneName),
                    resStr,
                    refreshHz,
                    QualitySettings.vSyncCount,
                    Application.targetFrameRate,
                    durationSec,
                    n,
                    p50,
                    p95,
                    p99,
                    maxMs,
                    over33,
                    over50,
                    over100,
                    _firstFrameMs,
                    LoadCount,
                    SpriteCreateCount,
                    CacheHitCount,
                    gcDelta,
                    _peakPrivateBytes / 1048576.0,
                    endPrivateBytes / 1048576.0,
                    "",
                    ExceptionCount,
                    ExceptionCount == 0 ? "PASS" : "EX",
                    CsvEsc(rawPath),
                    CsvEsc(note));

                try
                {
                    File.AppendAllText(_csvPath, row, Encoding.UTF8);
                }
                catch { }

                _frameMs.Clear();
            }

            private static float Percentile(float[] sorted, double p)
            {
                if (sorted.Length == 0) return 0f;
                int idx = (int)Math.Floor((sorted.Length - 1) * p);
                if (idx < 0) idx = 0;
                if (idx >= sorted.Length) idx = sorted.Length - 1;
                return sorted[idx];
            }

            private static string CsvEsc(string s)
            {
                if (string.IsNullOrEmpty(s)) return "";
                if (s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0)
                {
                    return "\"" + s.Replace("\"", "\"\"") + "\"";
                }
                return s;
            }

            private static string SanitizeFileName(string name)
            {
                if (string.IsNullOrEmpty(name)) return "scene";
                char[] invalid = Path.GetInvalidFileNameChars();
                StringBuilder sb = new StringBuilder(name.Length);
                for (int i = 0; i < name.Length; i++)
                {
                    char c = name[i];
                    bool bad = false;
                    for (int j = 0; j < invalid.Length; j++)
                    {
                        if (c == invalid[j]) { bad = true; break; }
                    }
                    sb.Append(bad ? '_' : c);
                }
                return sb.ToString();
            }
        }
    }
}
