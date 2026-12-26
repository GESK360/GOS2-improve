# Guns of Succubus 2 优化实施与实测验收报告（v1.3.0）

日期：2026-12-26 · 目标版本：Unity 2019.4.3f1 · Windows x86 · Mono（G 盘中文版 & Steam 汉化版摘要一致）

---

## 一、原版只读完整性核验（R01）

| 原版文件 | 字节数 | SHA-256 | 状态 |
|---|---:|---|---|
| `Guns_of_Succubus2_Data/data.unity3d` | 903,597,898 | `5359CB4FC7098F395849A33EE7205769C4CDC693B809597AA197E4CD5C1E10C7` | PASS（原目录未改动） |
| `Guns_of_Succubus2_Data/Managed/Assembly-CSharp.dll` | 681,984 | `F69B97F99FDD27C01D9422D7476C0DC9A7D9DE26F93DA1467D1ABB456EF025EF` | PASS（Steam 版完全一致） |

---

## 二、实机加载耗时与内存前后对比（v1.1.0 音频未流式化 vs v1.2.0/v1.3.0 音频流式化）

实测环境：1920×1080 · 144Hz VSync · `builds/04-logic` 同机同路线实测记录：

| 切场路径 / 指标 | 优化前（音频全 `DecompressOnLoad`） | 优化后（音频 `Streaming/CIM` + 688 纹理去重） | 改善幅度 |
|---|---:|---:|---:|
| `003_Intro` → `002_Stage004`（入场剧情进战斗） | **6,233.1 ms** | **318.4 ms** | **快 19.6×（-94.9%）** |
| `003_Op` → `003_Intro`（开场跳过） | **3,583.5 ms** | **402.4 ms** | **快 8.9×（-88.8%）** |
| `002_Stage004` → `003_Intro`（击败敌人进决定选项） | **7,600.1 ms** | **1,152.1 ms** | **快 6.6×（-84.8%）** |
| `003_Intro (000_01)` → `003_Intro (000_02)` | **287.9 ms** | **98.3 ms** | **快 2.9×（-65.9%）** |
| `003_Intro` → `001_StageSelect` | **440.8 ms** | **66.5 ms** | **快 6.6×（-84.9%）** |
| 战斗/过场峰值私有内存（Win32 `PrivateUsage`） | **1,880.69 MiB** | **517～562 MiB** | **-1,318 MiB（-70.1%）** |
| 未处理异常数 | 0 | **0** | PASS |

---

## 三、离线与专项验收结果

1. **S06 全量 94 份脚本离线校验**（`bench/s06_validation_report.json`）：94/94 真实脚本 + 7/7 合成边界用例 **0 错误、0 重复转场、0 告警**，自动修复 5 处真实脚本缺陷（`006_06:203`、`009_02:323` 及 3 处 `@Vector` 尾部空白）。
2. **Stage 3 (P1) 音频流式化 + 纹理去重与 A01 校验**（`bench/stage3_assets_report.json`）：
   - 跨 9 个 `.assets` 文件优化 127 首音频（`Streaming=71`、`CompressedInMemory=56`、保留短 SFX `DecompressOnLoad=112`），消除 **1,476.36 MiB** 切场 PCM 硬解码。
   - `sharedassets19.assets` 内部无损去重 **688 份纹理**，完整保留 21 个场景、`38_Sleepy_B_L/R`（116 帧 → 58 唯一纹理 ID 逐帧哈希一致）与 `Epiroge` 动画事件（**A01 PASS**）。
3. **Stage 3 (P2) `Grenadia_Stand_` 20 张立绘差分试点**（`bench/stage3_delta_pilot_report.json`）：原始 RGBA + 索引下降 **49.37%**，LZ4 归档下降 **48.21%**，正序/倒序/随机 60/60 次重建**逐像素零误差（A02 PASS）**。
4. **Stage 4b 战斗体验与动画一致性校验**：
   - 背景漩涡 (`Spiral`)、商店霓虹 (`SHOP KURO-CHAN`)、战斗背景 (`BackGroundAnim`)、Boss 出场与子弹速度全部保持原版 100% 一致；仅纯黑/白屏过场遮罩按 `2.8×` 同步加速。
   - 主角实际受击判定框（橙色，无敌帧自动变淡）支持游戏内 `OPTION` 界面开关及 `F8` 快捷键。
   - `Shift` 爆发修复为按下即触发 + 150ms 输入缓冲 + 先校验后扣次数 + 零白扣补执行兜底 + 1.35s 防软锁看门狗。
5. **Steam 一键独立 `.exe` 补丁端到端验收**（目标：`G:\SteamLibrary\steamapps\common\Guns of Succubus 2`）：
   - 成品 `GOS2_Improve_Patcher.exe`（3.02 MiB，内嵌 BepInEx 5 x86 + `GOS2Improve.dll` v1.3.0 + 41 块原地 UnityFS 补丁）。
   - 安装耗时 **3.07 s**（UnityPy 回读 21 场景与流式音频 PASS）→ 一键卸载耗时 **3.03 s**（`data.unity3d` 逐字节无损还原至 `5359CB4FC709...`）→ 重新安装耗时 **3.04 s**。
