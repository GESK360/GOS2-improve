# GOS2-improve 技术架构与优化实现说明

本项目针对 **Guns of Succubus 2**（Unity 2019.4.3f1、Windows x86、Mono 发行版）提供**零侵入、可逐开关回滚**的托管代码优化插件（基于 BepInEx 5 x86 + HarmonyX）与**离线资源无损去重/差分试点工具链**。

> 原版游戏目录 `G:\game\Guns of Succubus 2` 全程保持**只读不修改**，所有测试与构建均在独立副本与隔离存档中完成。

---

## 一、总体架构

```text
GOS2 improve/
├── src/GOS2Improve/                 # BepInEx 5 + HarmonyX C# 插件（直接由 .NET Framework csc.exe 编译）
│   ├── Plugin.cs                    # 插件入口与分阶段独立开关配置（com.gos2improve.plugin.cfg）
│   ├── FastField.cs                 # 基于 DynamicMethod 的零装箱私有字段访问器（C# 5 兼容）
│   └── Modules/
│       ├── SaveIsolationModule.cs   # Stage 0：重定向 ES3IO.persistentDataPath 隔离测试存档
│       ├── TelemetryModule.cs       # Stage 0：内存缓冲帧间隔/加载/Sprite/GC/私有内存/异常采集器
│       ├── StoryBoundaryModule.cs   # Stage 1 (P0)：三套剧情安全读行、单次转场锁、特定脚本纠错
│       ├── StoryCacheModule.cs      # Stage 2 (P1)：按场景 LRU 纹理/Sprite 缓存 + 2 组对白异步预读
│       ├── TypewriterModule.cs      # Stage 2 (P1)：零 GC WaitForSeconds 替代，按 TMP 可见字数逐帧推进
│       └── LogicOptModule.cs        # Stage 4：Player/Collision/Cursor/Boss011 高频热路径 IL 转译优化
├── tools/
│   ├── build_plugin.ps1             # 编译 GOS2Improve.dll（输出 SHA-256）
│   ├── setup_builds.ps1             # 生成 baseline 与 builds/01..04 分阶段可运行副本及清单
│   ├── validate_scripts.py          # S06 离线全量脚本（94 份 + 7 组边界合成用例）校验器
│   ├── optimize_assets.py           # Stage 3 (P1)：sharedassets19.assets 纹理无损去重与 UnityFS 重打包 + A01 校验
│   ├── delta_pilot.py               # Stage 3 (P2)：Grenadia_Stand_ 20 张立绘 32×32 无损差分试点 + A02 校验
│   └── verify_all.ps1               # 原版目录只读 SHA-256 核验与构建完整性自检
├── plan/                            # 优化计划、静态检查依据、验收用例、测试记录表及审计 CSV
├── audit/                           # 原版静态审计脚本（assets.py, il.py, detail.py, check.py）
├── bench/                           # 离线验证与性能基准报告输出
└── docs/                            # 技术架构与优化交付报告
```

---

## 二、各阶段核心实现

### Stage 0：存档隔离与内存缓冲遥测

- **SaveIsolationModule**：拦截 `ES3IO.persistentDataPath` 与 `ES3Settings.FullPath`，将 EasySave3 读写自动重定向到 `<GameRoot>\GOS2_IsolatedSave\`，确保所有测试不污染现有 `SaveFile.es3` 或触发云存档覆盖。
- **TelemetryModule**：预分配 `List<float>(36000)` 在帧循环中零分配记录 `Time.unscaledDeltaTime * 1000f`，同步统计 `Resources.Load` 次数与耗时、`Sprite.Create` 次数与耗时、缓存命中、GC 次数、进程私有内存峰值与退场稳定值、未处理异常数，并在退场时按 `plan/测试记录.csv` 表头格式落盘汇总及原始帧时间序列 CSV。

### Stage 1 (P0)：剧情边界、空行与回调修复

对 `OP_LoadText`、`Intro_LoadText`、`Event_LoadText` 的 `LoadText` 及转场入口（`NextScene`、`GotoTitle`、`ReStartScene`）统一接入：

1. **安全读行器 (`SafeReadLine`)**：先判断数组与下标边界，再归一化 `\r` 并区分 `EndOfFile` / `Empty` / `Command` / `Dialogue`，彻底消除 82 处 `empty_tail`、1 处 `empty_middle`（`007_01:360`）、3 处 `EOF`（`003_02:8`、`005_02:8`、`007_03:303`）引发的 `Substring(0, 1)` 与数组越界异常。
2. **单次转场锁 (`TryCommitTransition`)**：执行 `NextScene` / `GotoTitle` / `ReStartScene` 时立即置 `IsTransitioning = true`、`WaitFlg = 1`，调用 `CancelInvoke()` 并停止残留打字协程，防止重复切场和过期回调。
3. **验证通过的脚本定向修复**：
   - `01_intro/006_06` 第 203 行：`@Right2:Delete` → `@Vector:Right2`（对照前后 `Name/Img:Right2` 与第 211 行 `@Vector:Delete` 确认）。
   - `01_intro/009_02` 第 323 行：`@Event:OffMesageBacks` → `OffMesageBack`（防止 `WaitFlg` 置位后回调缺失）。
   - `@Vector:` 目标名去除尾部空白（含全角空格 `\u3000`），同步修复 `003_02_banish:17`、`003_01:56`、`004_01:39`。
4. **安全参数与缺失资源保护**：所有指令参数先验长度与 `int.TryParse`；缺失回调不再错误锁死 `WaitFlg`；缺失纹理记录定位日志而不抛出空引用。

### Stage 2 (P1)：按场景缓存、预读与零 GC 打字机

- **StoryCacheModule**：
  - 按 `(path, width, height, pivot, ppu)` 缓存自建 `Sprite` 与 `Texture2D`，相同显示状态跳过重复赋值。
  - 维护屏上槽位钉选集合（当前可见立绘/名牌不驱逐），超出 64 MiB 软上限时按 LRU 淘汰并调用 `UnityEngine.Object.Destroy` 仅释放本模块创建的 `Sprite`。
  - 向后扫描 2 组对白发起 `Resources.LoadAsync` 异步预读（16 MiB 预算），遇到 `NextScene`、`GotoTitle`、`OnFinishSelect_*`、`ChoiceText*` 立即停止，不跨分支预读；场景卸载或切场时清空缓存与过期预读。
- **TypewriterModule**：
  - 替换三套 `CallMsgText` 协程，去除冗余 `MsgText.text = ""` 双次网格重建与每字 `new WaitForSeconds(0.03f)` 堆分配。
  - 基于 `yield return null` + `Time.deltaTime` 累计推进，按 TMP `textInfo.characterCount` 同帧最多更新一次 `maxVisibleCharacters`，完整保留点按补全、自动模式、暂停与跳过语义。

### Stage 3 (P1 & P2)：无损纹理去重与局部差分试点

- **P1 (`tools/optimize_assets.py`)**：
  - 全属性校验（`SHA-256`、`Width/Height`、`TextureFormat`、`MipCount`、`ColorSpace`、`IsReadable`、采样与环绕参数）+ 跨文件外部引用检查。
  - 在 `sharedassets19.assets` 内部将重复纹理的内部 PPtr 重定向至规范对象，完整保留所有 Sprite 的 `PathID`、`Rect`、`Pivot`、网格及 `AnimationClip` 时间轴与事件（A01），并压缩重建 `sharedassets19.assets.resS` 消除冗余载荷，重新打包为标准 UnityFS v6（LZ4 块压缩）并回读校验全部 21 个场景和动画帧哈希。
- **P2 (`tools/delta_pilot.py`)**：
  - 针对 `Grenadia_Stand_` 20 张 785×1024 RGBA32 立绘，选取最优固定底图（随机访问，不依赖上一帧），按 32×32 图块保存完整变化 RGBA（含透明擦除像素），大变化姿势保留整帧，验证正序/倒序/随机 60 次重建**逐像素零误差（A02）**。

### Stage 4：高频热路径 IL 转译重构

通过 Harmony Transpiler 在保持原有分支逻辑、同帧优先级、伤害/无敌判定及随机数调用顺序 100% 不变的前提下消除热点开销：

- **`PlayerController.Update`**：`Transform.Find`（15 处高频查子对象）→ 场景级缓存查找；`GameObject.SetActive`（59+ 处）与 `Behaviour.set_enabled` → 状态未变化时跳过原生调用。
- **`PlayerCollisionController.OnTriggerStay2D`**：将 66 处 `Component.get_tag + ldstr + String.op_Equality` 原地转译为 `Component.CompareTag`，消除每物理步 66 次托管字符串分配。
- **`CursorController.Update`**：缓存 `SceneManager.GetActiveScene().name`（随 `activeSceneChanged` 刷新）与 `GameObject.Find("GameSystem")` 查找结果。
- **`Boss011Controller.Update`**：缓存查找与状态守卫，所有 `UnityEngine.Random` 与阶段计时调用零改动。
