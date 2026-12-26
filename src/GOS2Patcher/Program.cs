using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GOS2Patcher
{
    internal sealed class PatchOptions
    {
        public bool EnableCoreOpt = true;
        public bool EnableShiftFix = true;
        public bool ShowHitbox = true;
        public bool EnableFadeSpeed = true;
        public float FadeSpeed = 2.8f;
        public bool PatchDataBundle = true;
        public bool IsolateSaves = false; // False by default on Steam so Steam saves & Steam Cloud work normally!
    }

    internal static class Program
    {
        public const string PatcherVersion = "1.3.0";

        [STAThread]
        private static int Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                return RunCli(args);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new PatcherForm());
            return 0;
        }

        private static int RunCli(string[] args)
        {
            string mode = args[0].ToLowerInvariant();
            string path = args.Length > 1 ? args[1] : PatchEngine.DetectGameDir();
            if (string.IsNullOrEmpty(path))
            {
                Console.Error.WriteLine("[ERROR] Game directory not found. Pass path as second argument.");
                return 2;
            }

            Action<string> log = delegate(string msg) { Console.WriteLine(msg); };
            Action<int> prog = delegate(int p) { };

            try
            {
                if (mode == "--install" || mode == "-i")
                {
                    PatchOptions opt = new PatchOptions();
                    PatchEngine.Install(path, opt, log, prog);
                    return 0;
                }
                if (mode == "--uninstall" || mode == "-u")
                {
                    PatchEngine.Uninstall(path, log, prog);
                    return 0;
                }
                if (mode == "--status" || mode == "-s")
                {
                    Console.WriteLine(PatchEngine.InspectStatus(path));
                    return 0;
                }
                Console.Error.WriteLine("Usage: GOS2_Improve_Patcher.exe [--install|--uninstall|--status] [GameDir]");
                return 1;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[ERROR] " + ex.Message);
                return 3;
            }
        }
    }

    internal static class PatchEngine
    {
        private const string RevertFileName = "data.unity3d.gos2_revert.bin";
        private const string MarkerFileName = "gos2_improve_installed.json";

        private sealed class BlockPatchSpec
        {
            public string OrigSha;
            public string NewSha;
            public uint HdrPrefixLen;
            public ulong OrigDataOff;
            public ulong NewTotalSize;
            public uint NewUncompInfoSz;
            public uint Flags;
            public byte[] NewCompInfo;
            public List<BlockEdit> Blocks = new List<BlockEdit>();
        }

        private sealed class BlockEdit
        {
            public ulong OrigCompOff;
            public uint OrigCompSz;
            public byte[] NewPayload;
        }

        public static string DetectGameDir()
        {
            List<string> candidates = new List<string>();
            candidates.Add(AppDomain.CurrentDomain.BaseDirectory);
            candidates.Add(@"G:\SteamLibrary\steamapps\common\Guns of Succubus 2");

            // Read Steam install path & libraryfolders.vdf from Registry
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    if (key != null)
                    {
                        string steamPath = key.GetValue("SteamPath") as string;
                        if (!string.IsNullOrEmpty(steamPath))
                        {
                            steamPath = steamPath.Replace('/', '\\');
                            candidates.Add(Path.Combine(steamPath, @"steamapps\common\Guns of Succubus 2"));
                            string vdf = Path.Combine(steamPath, @"steamapps\libraryfolders.vdf");
                            if (File.Exists(vdf))
                            {
                                string txt = File.ReadAllText(vdf, Encoding.UTF8);
                                MatchCollection matches = Regex.Matches(txt, "\"path\"\\s+\"([^\"]+)\"");
                                foreach (Match m in matches)
                                {
                                    string lib = m.Groups[1].Value.Replace(@"\\", @"\");
                                    candidates.Add(Path.Combine(lib, @"steamapps\common\Guns of Succubus 2"));
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            string[] drives = new[] { "C", "D", "E", "F", "G", "H" };
            foreach (string d in drives)
            {
                candidates.Add(d + @":\SteamLibrary\steamapps\common\Guns of Succubus 2");
                candidates.Add(d + @":\Program Files (x86)\Steam\steamapps\common\Guns of Succubus 2");
            }

            foreach (string c in candidates)
            {
                if (IsValidGameDir(c)) return Path.GetFullPath(c);
            }
            return string.Empty;
        }

        public static bool IsValidGameDir(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            return File.Exists(Path.Combine(dir, "Guns_of_Succubus2.exe"))
                && File.Exists(Path.Combine(dir, @"Guns_of_Succubus2_Data\Managed\Assembly-CSharp.dll"));
        }

        public static string InspectStatus(string dir)
        {
            if (!IsValidGameDir(dir))
            {
                return "未检测到 Guns of Succubus 2 游戏主程序（Guns_of_Succubus2.exe）";
            }

            bool hasPlugin = File.Exists(Path.Combine(dir, @"BepInEx\plugins\GOS2Improve.dll"))
                          && File.Exists(Path.Combine(dir, "winhttp.dll"));
            bool hasRevert = File.Exists(Path.Combine(dir, @"Guns_of_Succubus2_Data\" + RevertFileName));
            string pluginStatus = hasPlugin ? "已安装优化插件" : "未安装优化插件";
            string assetStatus = hasRevert ? "已应用音频/纹理优化（支持一键无损还原）" : "资源包为原版或未打补丁";
            return string.Format("检测通过 | {0} | {1}", pluginStatus, assetStatus);
        }

        private static Stream OpenEmbeddedResource(string suffix)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            string[] names = asm.GetManifestResourceNames();
            foreach (string n in names)
            {
                if (n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    return asm.GetManifestResourceStream(n);
                }
            }
            throw new FileNotFoundException("Embedded resource not found: " + suffix);
        }

        private static BlockPatchSpec ReadPatchSpec(Stream s)
        {
            using (BinaryReader br = new BinaryReader(s, Encoding.ASCII, true))
            {
                string magic = Encoding.ASCII.GetString(br.ReadBytes(8));
                if (magic != "GOS2UFS1")
                {
                    throw new InvalidDataException("Invalid unityfs patch magic: " + magic);
                }
                BlockPatchSpec spec = new BlockPatchSpec();
                spec.OrigSha = Encoding.ASCII.GetString(br.ReadBytes(64));
                spec.NewSha = Encoding.ASCII.GetString(br.ReadBytes(64));
                spec.HdrPrefixLen = br.ReadUInt32();
                spec.OrigDataOff = br.ReadUInt64();
                spec.NewTotalSize = br.ReadUInt64();
                spec.NewUncompInfoSz = br.ReadUInt32();
                spec.Flags = br.ReadUInt32();
                uint compInfoSz = br.ReadUInt32();
                spec.NewCompInfo = br.ReadBytes((int)compInfoSz);
                uint numBlocks = br.ReadUInt32();
                for (uint i = 0; i < numBlocks; i++)
                {
                    BlockEdit be = new BlockEdit();
                    be.OrigCompOff = br.ReadUInt64();
                    be.OrigCompSz = br.ReadUInt32();
                    uint newSz = br.ReadUInt32();
                    be.NewPayload = br.ReadBytes((int)newSz);
                    spec.Blocks.Add(be);
                }
                return spec;
            }
        }

        private static string ComputeSha256(string filePath)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1048576))
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(64);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("X2"));
                return sb.ToString();
            }
        }

        private static void WriteBigEndianUInt64(Stream s, ulong v)
        {
            byte[] b = BitConverter.GetBytes(v);
            if (BitConverter.IsLittleEndian) Array.Reverse(b);
            s.Write(b, 0, 8);
        }

        private static void WriteBigEndianUInt32(Stream s, uint v)
        {
            byte[] b = BitConverter.GetBytes(v);
            if (BitConverter.IsLittleEndian) Array.Reverse(b);
            s.Write(b, 0, 4);
        }

        private static ulong ReadBigEndianUInt64(Stream s)
        {
            byte[] b = new byte[8];
            ReadExact(s, b, 8);
            if (BitConverter.IsLittleEndian) Array.Reverse(b);
            return BitConverter.ToUInt64(b, 0);
        }

        private static uint ReadBigEndianUInt32(Stream s)
        {
            byte[] b = new byte[4];
            ReadExact(s, b, 4);
            if (BitConverter.IsLittleEndian) Array.Reverse(b);
            return BitConverter.ToUInt32(b, 0);
        }

        private static void ReadExact(Stream s, byte[] buf, int count)
        {
            int off = 0;
            while (off < count)
            {
                int r = s.Read(buf, off, count - off);
                if (r <= 0) throw new EndOfStreamException("Unexpected EOF while reading stream.");
                off += r;
            }
        }

        private static void CopyExact(Stream src, Stream dst, long count, byte[] buffer)
        {
            long rem = count;
            while (rem > 0)
            {
                int toRead = (int)Math.Min(buffer.Length, rem);
                int r = src.Read(buffer, 0, toRead);
                if (r <= 0) throw new EndOfStreamException("Unexpected EOF while copying data.unity3d.");
                dst.Write(buffer, 0, r);
                rem -= r;
            }
        }

        public static void Install(string gameDir, PatchOptions opt, Action<string> log, Action<int> progress)
        {
            if (!IsValidGameDir(gameDir))
            {
                throw new InvalidOperationException("所选目录不是有效的 Guns of Succubus 2 安装目录：" + gameDir);
            }

            progress(5);
            log("[1/4] 校验目标游戏目录：" + gameDir);

            // Step 1: Extract BepInEx 5 x86 + GOS2Improve.dll
            log("[2/4] 释放 BepInEx 运行时与 GOS2Improve v" + Program.PatcherVersion + " 优化插件...");
            ExtractBepInExPayload(gameDir, log);
            progress(30);

            // Step 2: Write Steam-compatible config
            log("[3/4] 写入插件配置（保留 Steam 存档与云同步，默认启用全部优化）...");
            WritePluginConfig(gameDir, opt);
            progress(45);

            // Step 3: Optionally apply minimal in-place UnityFS block patch (AudioClip Streaming + 688 Texture Dedup)
            string dataPath = Path.Combine(gameDir, @"Guns_of_Succubus2_Data\data.unity3d");
            if (opt.PatchDataBundle && File.Exists(dataPath))
            {
                log("[4/4] 检查 data.unity3d 摘要并应用音频流式化 + 纹理去重补丁...");
                ApplyUnityFsBlockPatch(gameDir, dataPath, log, progress);
            }
            else
            {
                log("[4/4] 已跳过 data.unity3d 资源补丁（仅使用插件优化）。");
            }

            // Write install marker
            string markerPath = Path.Combine(gameDir, @"BepInEx\" + MarkerFileName);
            File.WriteAllText(markerPath,
                string.Format("{{\"version\":\"{0}\",\"installed_at\":\"{1}\"}}",
                    Program.PatcherVersion, DateTime.Now.ToString("o")),
                Encoding.UTF8);

            progress(100);
            log("=== 安装完成！现在可以直接从 Steam 启动游戏！ ===");
        }

        private static void ExtractBepInExPayload(string gameDir, Action<string> log)
        {
            using (Stream res = OpenEmbeddedResource("payload_bepinex.zip"))
            using (ZipArchive zip = new ZipArchive(res, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    string destPath = Path.Combine(gameDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                    string destDir = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
                    using (Stream inStream = entry.Open())
                    using (FileStream outStream = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        inStream.CopyTo(outStream);
                    }
                }
            }
            log("  已安装 winhttp.dll、doorstop_config.ini、BepInEx core 及 GOS2Improve.dll");
        }

        private static void WritePluginConfig(string gameDir, PatchOptions opt)
        {
            string cfgDir = Path.Combine(gameDir, @"BepInEx\config");
            Directory.CreateDirectory(cfgDir);
            string cfgPath = Path.Combine(cfgDir, "com.gos2improve.plugin.cfg");

            string bCore = opt.EnableCoreOpt ? "true" : "false";
            string bShift = opt.EnableShiftFix ? "true" : "false";
            string bHitbox = opt.ShowHitbox ? "true" : "false";
            string bFade = opt.EnableFadeSpeed ? "true" : "false";
            string bIso = opt.IsolateSaves ? "true" : "false";

            string content = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
@"[Stage0_Isolation]
EnableSaveIsolation = {0}
IsolatedSaveSubdir = GOS2_IsolatedSave

[Stage0_Telemetry]
EnableTelemetry = false
BuildTag = steam
CaseId = STEAM
OutputDir = GOS2_BenchLogs

[Stage1_StoryBoundary]
EnableStoryBoundaryFix = {1}
FixScript00606Right2 = {1}
FixScript00902OffMesageBacks = {1}
TrimVectorWhitespace = {1}

[Stage2_StoryCache]
EnableSpriteCache = {1}
EnablePreload = {1}
SceneCacheBudgetMiB = 64
PreloadBudgetMiB = 16
PreloadLookaheadBlocks = 2
EnableTypewriterOpt = {1}
TypewriterCharInterval = 0.03

[Stage2_SceneLoad]
EnableSceneLoadOpt = {1}
EnableOpPreloadIntro = false
EnableTransitionSpeedOpt = {2}
TransitionSpeedMultiplier = {3:F1}

[Stage4_LogicOpt]
EnablePlayerOpt = {1}
EnableCollisionOpt = {1}
EnableCursorOpt = {1}
EnableBoss011Opt = {1}

[Stage4_GameplayQoL]
ShowPlayerHitbox = {4}
EnableShiftBurstFix = {5}
",
                bIso, bCore, bFade, opt.FadeSpeed, bHitbox, bShift);

            File.WriteAllText(cfgPath, content, Encoding.UTF8);
        }

        private static void ApplyUnityFsBlockPatch(string gameDir, string dataPath, Action<string> log, Action<int> progress)
        {
            BlockPatchSpec spec;
            using (Stream res = OpenEmbeddedResource("unityfs_patch.bin"))
            {
                spec = ReadPatchSpec(res);
            }

            string curSha = ComputeSha256(dataPath);
            progress(60);

            if (string.Equals(curSha, spec.NewSha, StringComparison.OrdinalIgnoreCase))
            {
                log("  data.unity3d 已是最新优化版本（音频流式化 + 688 纹理去重已生效），跳过重复写入。");
                progress(95);
                return;
            }

            if (!string.Equals(curSha, spec.OrigSha, StringComparison.OrdinalIgnoreCase))
            {
                log("  [提示] 检测到当前 data.unity3d 为其他版本（SHA256=" + curSha.Substring(0, 12) + "...），");
                log("         为确保安全已跳过二进制资源包补丁；BepInEx 优化插件（Shift修复/判定框/剧情/缓存/逻辑优化）已正常安装！");
                progress(95);
                return;
            }

            string revertPath = Path.Combine(Path.GetDirectoryName(dataPath), RevertFileName);
            string tmpPath = dataPath + ".gos2tmp";
            if (File.Exists(tmpPath)) File.Delete(tmpPath);

            log(string.Format("  正在应用极速块级补丁（仅替换 {0} / 41113 个压缩块，约 1~3 秒）...", spec.Blocks.Count));

            // Build tiny revert file (stores original header + original ~30 blocks) while streaming patched data.unity3d!
            using (FileStream src = new FileStream(dataPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4 * 1048576))
            using (FileStream dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 4 * 1048576))
            using (FileStream rev = new FileStream(revertPath + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
            using (BinaryWriter revW = new BinaryWriter(rev, Encoding.ASCII))
            {
                // Read original header
                byte[] hdrPrefix = new byte[spec.HdrPrefixLen];
                ReadExact(src, hdrPrefix, hdrPrefix.Length);
                ulong origTotalSz = ReadBigEndianUInt64(src);
                uint origCompInfoSz = ReadBigEndianUInt32(src);
                uint origUncompInfoSz = ReadBigEndianUInt32(src);
                uint origFlags = ReadBigEndianUInt32(src);
                byte[] origCompInfo = new byte[origCompInfoSz];
                ReadExact(src, origCompInfo, origCompInfo.Length);

                // Write new UnityFS header to dst
                dst.Write(hdrPrefix, 0, hdrPrefix.Length);
                WriteBigEndianUInt64(dst, spec.NewTotalSize);
                WriteBigEndianUInt32(dst, (uint)spec.NewCompInfo.Length);
                WriteBigEndianUInt32(dst, spec.NewUncompInfoSz);
                WriteBigEndianUInt32(dst, spec.Flags);
                dst.Write(spec.NewCompInfo, 0, spec.NewCompInfo.Length);

                // Record inverse (revert) block table so Uninstall restores bit-for-bit original data.unity3d!
                ulong newDataOff = (ulong)dst.Position;
                List<BlockEdit> revBlocks = new List<BlockEdit>(spec.Blocks.Count);

                byte[] copyBuf = new byte[4 * 1048576];
                long srcCursor = (long)spec.OrigDataOff;
                for (int i = 0; i < spec.Blocks.Count; i++)
                {
                    BlockEdit be = spec.Blocks[i];
                    long gap = (long)be.OrigCompOff - srcCursor;
                    if (gap > 0)
                    {
                        src.Position = srcCursor;
                        CopyExact(src, dst, gap, copyBuf);
                    }

                    // Capture original compressed block for revert file
                    src.Position = (long)be.OrigCompOff;
                    byte[] origBlk = new byte[be.OrigCompSz];
                    ReadExact(src, origBlk, origBlk.Length);

                    ulong dstBlockOff = (ulong)dst.Position;
                    dst.Write(be.NewPayload, 0, be.NewPayload.Length);

                    revBlocks.Add(new BlockEdit
                    {
                        OrigCompOff = dstBlockOff,
                        OrigCompSz = (uint)be.NewPayload.Length,
                        NewPayload = origBlk
                    });

                    srcCursor = (long)be.OrigCompOff + be.OrigCompSz;
                }

                // Copy remaining tail verbatim
                src.Position = srcCursor;
                long remaining = src.Length - srcCursor;
                if (remaining > 0)
                {
                    CopyExact(src, dst, remaining, copyBuf);
                }

                // Write revert patch spec in the EXACT same GOS2UFS1 format!
                revW.Write(Encoding.ASCII.GetBytes("GOS2UFS1"));
                revW.Write(Encoding.ASCII.GetBytes(spec.NewSha));
                revW.Write(Encoding.ASCII.GetBytes(spec.OrigSha));
                revW.Write(spec.HdrPrefixLen);
                revW.Write(newDataOff);
                revW.Write(origTotalSz);
                revW.Write(origUncompInfoSz);
                revW.Write(origFlags);
                revW.Write((uint)origCompInfo.Length);
                revW.Write(origCompInfo);
                revW.Write((uint)revBlocks.Count);
                for (int i = 0; i < revBlocks.Count; i++)
                {
                    BlockEdit rb = revBlocks[i];
                    revW.Write(rb.OrigCompOff);
                    revW.Write(rb.OrigCompSz);
                    revW.Write((uint)rb.NewPayload.Length);
                    revW.Write(rb.NewPayload);
                }
            }

            progress(85);
            log("  正在校验补丁后 data.unity3d 完整性...");
            string actualSha = ComputeSha256(tmpPath);
            if (!string.Equals(actualSha, spec.NewSha, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(tmpPath);
                if (File.Exists(revertPath + ".tmp")) File.Delete(revertPath + ".tmp");
                throw new InvalidDataException("data.unity3d 校验失败！已中止替换以保护原文件。");
            }

            File.Replace(tmpPath, dataPath, null);
            if (File.Exists(revertPath)) File.Delete(revertPath);
            File.Move(revertPath + ".tmp", revertPath);

            progress(95);
            log("  [PASS] data.unity3d 补丁完成（SHA256=" + actualSha.Substring(0, 12) + "...），已生成无损还原信息。");
        }

        public static void Uninstall(string gameDir, Action<string> log, Action<int> progress)
        {
            if (!IsValidGameDir(gameDir))
            {
                throw new InvalidOperationException("所选目录不是有效的 Guns of Succubus 2 安装目录：" + gameDir);
            }

            progress(10);
            log("[1/2] 检查是否需要无损还原 data.unity3d...");

            string dataPath = Path.Combine(gameDir, @"Guns_of_Succubus2_Data\data.unity3d");
            string revertPath = Path.Combine(gameDir, @"Guns_of_Succubus2_Data\" + RevertFileName);

            if (File.Exists(revertPath) && File.Exists(dataPath))
            {
                BlockPatchSpec revSpec;
                using (FileStream fs = new FileStream(revertPath, FileMode.Open, FileAccess.Read))
                {
                    revSpec = ReadPatchSpec(fs);
                }

                string curSha = ComputeSha256(dataPath);
                if (string.Equals(curSha, revSpec.OrigSha, StringComparison.OrdinalIgnoreCase))
                {
                    string tmpPath = dataPath + ".gos2revtmp";
                    if (File.Exists(tmpPath)) File.Delete(tmpPath);

                    using (FileStream src = new FileStream(dataPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4 * 1048576))
                    using (FileStream dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 4 * 1048576))
                    {
                        byte[] hdrPrefix = new byte[revSpec.HdrPrefixLen];
                        ReadExact(src, hdrPrefix, hdrPrefix.Length);
                        dst.Write(hdrPrefix, 0, hdrPrefix.Length);
                        WriteBigEndianUInt64(dst, revSpec.NewTotalSize);
                        WriteBigEndianUInt32(dst, (uint)revSpec.NewCompInfo.Length);
                        WriteBigEndianUInt32(dst, revSpec.NewUncompInfoSz);
                        WriteBigEndianUInt32(dst, revSpec.Flags);
                        dst.Write(revSpec.NewCompInfo, 0, revSpec.NewCompInfo.Length);

                        byte[] copyBuf = new byte[4 * 1048576];
                        long srcCursor = (long)revSpec.OrigDataOff;
                        for (int i = 0; i < revSpec.Blocks.Count; i++)
                        {
                            BlockEdit be = revSpec.Blocks[i];
                            long gap = (long)be.OrigCompOff - srcCursor;
                            if (gap > 0)
                            {
                                src.Position = srcCursor;
                                CopyExact(src, dst, gap, copyBuf);
                            }
                            dst.Write(be.NewPayload, 0, be.NewPayload.Length);
                            srcCursor = (long)be.OrigCompOff + be.OrigCompSz;
                        }
                        src.Position = srcCursor;
                        long remaining = src.Length - srcCursor;
                        if (remaining > 0) CopyExact(src, dst, remaining, copyBuf);
                    }

                    string restoredSha = ComputeSha256(tmpPath);
                    if (!string.Equals(restoredSha, revSpec.NewSha, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(tmpPath);
                        throw new InvalidDataException("还原后 data.unity3d 摘要不匹配，已中止替换。");
                    }

                    File.Replace(tmpPath, dataPath, null);
                    File.Delete(revertPath);
                    log("  [PASS] data.unity3d 已逐字节还原至原版（SHA256=" + restoredSha.Substring(0, 12) + "...）");
                }
                else
                {
                    log("  [提示] data.unity3d 摘要已变更，跳过还原并清理旧还原记录。");
                    File.Delete(revertPath);
                }
            }
            else
            {
                log("  data.unity3d 无需还原。");
            }

            progress(70);
            log("[2/2] 清理 BepInEx 与 GOS2Improve 插件文件（存档完全保留）...");

            string[] filesToRemove = new[]
            {
                Path.Combine(gameDir, "winhttp.dll"),
                Path.Combine(gameDir, "doorstop_config.ini"),
                Path.Combine(gameDir, @"BepInEx\plugins\GOS2Improve.dll"),
                Path.Combine(gameDir, @"BepInEx\config\com.gos2improve.plugin.cfg"),
                Path.Combine(gameDir, @"BepInEx\" + MarkerFileName)
            };
            foreach (string f in filesToRemove)
            {
                if (File.Exists(f)) File.Delete(f);
            }

            // Remove BepInEx folder only if no other third-party plugins exist
            string pluginsDir = Path.Combine(gameDir, @"BepInEx\plugins");
            string bepDir = Path.Combine(gameDir, "BepInEx");
            bool hasOtherPlugins = Directory.Exists(pluginsDir) && Directory.GetFiles(pluginsDir, "*.dll").Length > 0;
            if (!hasOtherPlugins && Directory.Exists(bepDir))
            {
                try { Directory.Delete(bepDir, true); } catch { }
            }

            progress(100);
            log("=== 卸载与还原完成！游戏已恢复原版状态。 ===");
        }
    }

    internal sealed class PatcherForm : Form
    {
        private TextBox _txtPath;
        private Button _btnBrowse;
        private Label _lblStatus;
        private CheckBox _chkCore;
        private CheckBox _chkShift;
        private CheckBox _chkHitbox;
        private CheckBox _chkFade;
        private CheckBox _chkData;
        private CheckBox _chkIsolate;
        private Button _btnInstall;
        private Button _btnUninstall;
        private ProgressBar _progress;
        private TextBox _txtLog;
        private bool _busy;

        public PatcherForm()
        {
            Text = "Guns of Succubus 2 一键优化补丁 v" + Program.PatcherVersion + " (Steam 版)";
            Size = new Size(680, 560);
            MinimumSize = new Size(640, 520);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9.5f);

            Label lblTitle = new Label
            {
                Text = "Guns of Succubus 2 优化补丁安装器（支持 Steam 原版 / 汉化版）",
                Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold),
                Location = new Point(18, 14),
                Size = new Size(620, 28)
            };
            Controls.Add(lblTitle);

            Label lblPath = new Label { Text = "游戏目录：", Location = new Point(18, 52), Size = new Size(80, 24) };
            Controls.Add(lblPath);

            _txtPath = new TextBox { Location = new Point(98, 49), Size = new Size(452, 26), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            _txtPath.TextChanged += delegate { RefreshStatus(); };
            Controls.Add(_txtPath);

            _btnBrowse = new Button { Text = "浏览...", Location = new Point(558, 48), Size = new Size(88, 28), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _btnBrowse.Click += OnBrowse;
            Controls.Add(_btnBrowse);

            _lblStatus = new Label { Location = new Point(18, 82), Size = new Size(628, 22), ForeColor = Color.DarkSlateBlue };
            Controls.Add(_lblStatus);

            GroupBox grp = new GroupBox
            {
                Text = "优化项目开关（安装后可在 BepInEx/config/com.gos2improve.plugin.cfg 随时微调）",
                Location = new Point(18, 110),
                Size = new Size(628, 178),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            Controls.Add(grp);

            _chkCore = new CheckBox { Text = "剧情边界修复 + 立绘 LRU 缓存 + 零 GC 打字机 + 战斗/菜单高频逻辑优化", Checked = true, Location = new Point(14, 24), Size = new Size(595, 22) };
            _chkShift = new CheckBox { Text = "修复 Shift 爆发（按下即触发 + 150ms 输入缓冲 + 彻底杜绝扣次数无效果）", Checked = true, Location = new Point(14, 50), Size = new Size(595, 22) };
            _chkHitbox = new CheckBox { Text = "战斗主角橙色实际受击判定框（可在游戏内 OPTION 设置界面或按 F8 随时开关）", Checked = true, Location = new Point(14, 76), Size = new Size(595, 22) };
            _chkFade = new CheckBox { Text = "加快黑/白屏过场渐入渐出（2.8x，保持背景漩涡/商店/战斗背景/子弹原速）", Checked = true, Location = new Point(14, 102), Size = new Size(595, 22) };
            _chkData = new CheckBox { Text = "极速优化 data.unity3d（音频流式化省 1.44 GB 硬解码 + 688 纹理去重，支持无损还原）", Checked = true, Location = new Point(14, 128), Size = new Size(595, 22) };
            _chkIsolate = new CheckBox { Text = "隔离测试存档（Steam 玩家请保持不勾选，直接使用 Steam 正式存档与云同步）", Checked = false, Location = new Point(14, 152), Size = new Size(595, 22) };

            grp.Controls.AddRange(new Control[] { _chkCore, _chkShift, _chkHitbox, _chkFade, _chkData, _chkIsolate });

            _btnInstall = new Button
            {
                Text = "一键安装 / 更新补丁",
                Location = new Point(18, 298),
                Size = new Size(304, 40),
                BackColor = Color.FromArgb(255, 130, 20),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold)
            };
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.Click += OnInstall;
            Controls.Add(_btnInstall);

            _btnUninstall = new Button
            {
                Text = "一键还原 / 卸载补丁",
                Location = new Point(342, 298),
                Size = new Size(304, 40),
                Font = new Font("Microsoft YaHei UI", 10f)
            };
            _btnUninstall.Click += OnUninstall;
            Controls.Add(_btnUninstall);

            _progress = new ProgressBar { Location = new Point(18, 348), Size = new Size(628, 18), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            Controls.Add(_progress);

            _txtLog = new TextBox
            {
                Location = new Point(18, 374),
                Size = new Size(628, 132),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.FromArgb(24, 26, 32),
                ForeColor = Color.FromArgb(225, 232, 240),
                Font = new Font("Consolas", 9f),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };
            Controls.Add(_txtLog);

            string detected = PatchEngine.DetectGameDir();
            if (!string.IsNullOrEmpty(detected))
            {
                _txtPath.Text = detected;
                AppendLog("自动检测到游戏目录：" + detected);
            }
            else
            {
                AppendLog("未自动检测到游戏目录，请点击「浏览...」选择 Guns of Succubus 2 所在文件夹。");
            }
            RefreshStatus();
        }

        private void RefreshStatus()
        {
            string dir = _txtPath.Text.Trim();
            bool valid = PatchEngine.IsValidGameDir(dir);
            _lblStatus.Text = PatchEngine.InspectStatus(dir);
            _lblStatus.ForeColor = valid ? Color.DarkGreen : Color.Firebrick;
            _btnInstall.Enabled = !_busy && valid;
            _btnUninstall.Enabled = !_busy && valid;
        }

        private void AppendLog(string msg)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(AppendLog), msg);
                return;
            }
            _txtLog.AppendText(msg + Environment.NewLine);
        }

        private void SetProgress(int value)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<int>(SetProgress), value);
                return;
            }
            _progress.Value = Math.Max(0, Math.Min(100, value));
        }

        private void OnBrowse(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "请选择 Guns of Succubus 2 游戏根目录（包含 Guns_of_Succubus2.exe）";
                if (Directory.Exists(_txtPath.Text)) dlg.SelectedPath = _txtPath.Text;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _txtPath.Text = dlg.SelectedPath;
                }
            }
        }

        private void RunAsync(Action work, string doneTitle)
        {
            _busy = true;
            _btnInstall.Enabled = false;
            _btnUninstall.Enabled = false;
            _btnBrowse.Enabled = false;
            _progress.Value = 0;

            ThreadPool.QueueUserWorkItem(delegate
            {
                Exception err = null;
                try { work(); }
                catch (Exception ex) { err = ex; }

                BeginInvoke(new Action(delegate
                {
                    _busy = false;
                    _btnBrowse.Enabled = true;
                    RefreshStatus();
                    if (err != null)
                    {
                        AppendLog("[错误] " + err.Message);
                        MessageBox.Show(this, err.Message, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    else
                    {
                        MessageBox.Show(this, doneTitle, "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }));
            });
        }

        private void OnInstall(object sender, EventArgs e)
        {
            string dir = _txtPath.Text.Trim();
            PatchOptions opt = new PatchOptions
            {
                EnableCoreOpt = _chkCore.Checked,
                EnableShiftFix = _chkShift.Checked,
                ShowHitbox = _chkHitbox.Checked,
                EnableFadeSpeed = _chkFade.Checked,
                FadeSpeed = 2.8f,
                PatchDataBundle = _chkData.Checked,
                IsolateSaves = _chkIsolate.Checked
            };

            RunAsync(delegate
            {
                PatchEngine.Install(dir, opt, AppendLog, SetProgress);
            }, "优化补丁安装成功！现在可以直接通过 Steam 启动 Guns of Succubus 2。");
        }

        private void OnUninstall(object sender, EventArgs e)
        {
            string dir = _txtPath.Text.Trim();
            RunAsync(delegate
            {
                PatchEngine.Uninstall(dir, AppendLog, SetProgress);
            }, "补丁已卸载，游戏文件已还原为原版状态（存档未受影响）。");
        }
    }
}
