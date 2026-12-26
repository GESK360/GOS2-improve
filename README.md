# GOS2-improve

**Guns of Succubus 2**（Unity 2019.4.3f1 · Windows x86 · Mono · Steam / 中文汉化版）全链路性能优化、音频流式化、过场加速、战斗判定框与 Shift 爆发修复补丁工程。

> 本仓库仅包含优化插件源代码、一键安装器源码、离线构建/校验/重打包工具链、静态审计脚本与优化分析文档，**不包含任何原版游戏二进制或美术/音频资源**。

---

## 一键下载与使用（Steam 玩家推荐）

前往 [**Releases 页面**](https://github.com/GESK360/GOS2-improve/releases/latest) 下载单文件安装器 **`GOS2_Improve_Patcher.exe`**（仅约 3 MiB，零依赖）：

1. 双击运行 `GOS2_Improve_Patcher.exe`，自动识别 Steam 游戏目录（也可点击「浏览...」手动选择含 `Guns_of_Succubus2.exe` 的文件夹）。
2. 按需勾选优化项（默认已全部启用，且**默认不隔离存档**，完整兼容 Steam 正式存档与云同步）。
3. 点击 **「一键安装 / 更新补丁」**（约 3 秒完成），直接从 Steam 启动游戏即可。
4. 如需恢复原版，点击 **「一键还原 / 卸载补丁」** 可在约 3 秒内逐字节无损还原 `data.unity3d` 并清理插件，存档完全保留。

---

## 核心优化内容与实测数据（v1.3.0）

| 阶段 / 模块 | 优化内容 | 实测效果 / 校验结果 |
|---|---|---|
| **Stage 1 (P0)** · `StoryBoundaryModule` | 统一修复 `OP_LoadText` / `Intro_LoadText` / `Event_LoadText` 的空行 `Substring(0,1)`、EOF 越界、重复切场与 5 处脚本缺陷（含 `006_06:203`、`009_02:323` 与 3 处 `@Vector` 尾部空白） | **94/94 真实脚本 + 7/7 合成用例离线校验 0 错误（S06）** |
| **Stage 2 (P1)** · `StoryCacheModule` + `TypewriterModule` | 按场景 LRU 纹理/Sprite 缓存（64 MiB 软上限、屏上钉选、等待期提前预读 2 组对白）；零 GC 累计时间打字机 | 消除换图重复 `Sprite.Create` 与每字 `WaitForSeconds` 分配 |
| **Stage 2b** · `SceneLoadOptModule` + `TransitionSpeedModule` | 切场加载期间提权至 `ThreadPriority.High` + `priority=100`；纯黑/白屏过场遮罩与配对 `Invoke` 延时 **2.8× 同步加速**（严格排除选关漩涡、商店霓虹、战斗背景 `BackGroundAnim`、Boss 出场与子弹速度） | 彻底告别拖沓的黑屏渐入渐出，场景与战斗动画 100% 保持原速 |
| **Stage 3 (P1)** · 音频流式化 + 纹理去重 | 全游戏 9 个资产包 127 首长/中音频改为 `Streaming` / `CompressedInMemory`（保留 112 首 <4s 战斗短音效 `DecompressOnLoad` 零延迟）+ `sharedassets19.assets` **688 份重复纹理去重** | 消除 **1,476.36 MiB（1.44 GiB）** 切场 Vorbis→PCM 硬解码：`002_Stage004` 加载 **6,233 ms → 318 ms（19.6×）**，`003_Op→003_Intro` **3,583 ms → 402 ms（8.9×）**，峰值私有内存 **1,880 MiB → 517 MiB（省 1.36 GiB）**；21 场景与 A01 校验 100% PASS |
| **Stage 3 (P2)** · `tools/delta_pilot.py` | `Grenadia_Stand_` 20 张立绘固定底图 + 32×32 图块无损差分试点 | 原始 RGBA 降 **49.37%**、LZ4 降 **48.21%**，60/60 次重建逐像素零误差（A02） |
| **Stage 4** · `LogicOptModule` | Harmony Transpiler 优化 `PlayerController.Update`（缓存 `Transform.Find` + 守卫 59 处 `SetActive`）、`PlayerCollisionController.OnTriggerStay2D`（66 处 `get_tag==` → 零分配 `CompareTag`）、`CursorController.Update` 与 `Boss011Controller.Update` | 零逻辑/随机数顺序偏移，显著降低战斗与菜单热路径开销 |
| **Stage 4b (QoL)** · `HitboxDisplayModule` + `ShiftBurstFixModule` | **战斗主角橙色实际受击判定框**（1:1 映射 `PlayerCollision` 碰撞器，无敌帧自动变淡，内置游戏 `OPTION` 界面开关 + `F8` 快捷键）；**修复 `Shift` 爆发**（改为按下即触发 + 150ms 输入缓冲 + 先校验后扣次数 + 零白扣补执行兜底 + 1.35s 防软锁看门狗） | 彻底解决 `Shift` 爆发没反应与扣次数无效果问题 |

---

## 从源码构建（开发者）

### 环境要求

- Windows（内置 `.NET Framework v4.0.30319\csc.exe`，无需额外安装 .NET SDK）
- Python 3.12（`UnityPy==1.25.4`、`dnfile==0.18.0`、`dncil==1.0.2`、`lz4==4.4.5`、`numpy==2.3.5`）
- [BepInEx 5.x win_x86](https://github.com/BepInEx/BepInEx/releases) 解压至 `deps/bepinex/`

### 构建与验证命令

```powershell
# 1. 编译优化插件 GOS2Improve.dll (v1.3.0)
powershell -ExecutionPolicy Bypass -File .\tools\build_plugin.ps1

# 2. 生成极速原地块级 UnityFS 补丁数据 (unityfs_patch.bin, 仅 41/41113 块)
python .\tools\build_patcher_payload.py

# 3. 打包单文件独立一键安装器 release\GOS2_Improve_Patcher.exe
powershell -ExecutionPolicy Bypass -File .\tools\build_patcher_exe.ps1

# 4. 离线全量脚本校验 (S06) & 原版只读完整性核验 (R01)
python .\tools\validate_scripts.py
powershell -ExecutionPolicy Bypass -File .\tools\verify_all.ps1
```

---

## 文档索引

- [游戏优化计划](plan/游戏优化计划.md) · [静态检查依据](plan/检查依据.md) · [验收用例](plan/验收用例.md)
- [技术架构与实现说明](docs/architecture.md)
- [优化实施与实测验收报告](docs/optimization_report.md)
