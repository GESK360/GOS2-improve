# GOS2-improve

**Guns of Succubus 2**（Unity 2019.4.3f1 · Windows x86 · Mono）性能优化、剧情脚本边界修复、无损资源去重与运行时插桩验证工程。

> 本仓库仅包含优化插件源代码、离线构建/校验/重打包工具链、静态审计脚本与优化分析文档，**不包含任何原版游戏二进制或美术/音频资源**。

---

## 核心优化内容

| 阶段 | 模块 / 工具 | 优化目标与结果 |
|---|---|---|
| **Stage 0** | `SaveIsolationModule` + `TelemetryModule` | 拦截 `ES3IO.persistentDataPath` 隔离测试存档至独立目录，零风险保护原存档；提供内存缓冲帧耗时/加载/Sprite/GC/私有内存/异常采集器，退场时自动导出符合 `plan/测试记录.csv` 标准的报表 |
| **Stage 1 (P0)** | `StoryBoundaryModule` + `tools/validate_scripts.py` | 统一修复 `OP_LoadText` / `Intro_LoadText` / `Event_LoadText` 的空行 `Substring(0,1)`、末尾越界与重复切场问题；定向修复 `01_intro/006_06:203`（`@Right2:Delete` → `@Vector:Right2`）、`01_intro/009_02:323`（`OffMesageBacks` → `OffMesageBack`）及 3 处 `@Vector` 尾部空白。**94/94 真实脚本 + 7/7 合成边界用例离线验证 0 错误通过（S06）** |
| **Stage 2 (P1)** | `StoryCacheModule` + `TypewriterModule` | 按场景建立 LRU 纹理与 Sprite 缓存（软上限 64 MiB，屏上槽位钉选防驱逐，退场精准销毁自建 Sprite）；支持 2 组对白异步预读（16 MiB 预算，不跨分支）；用零 GC 累计时间推进替代每字 `new WaitForSeconds(0.03f)`，按 TMP 可见字数同帧最多提交一次 |
| **Stage 3 (P1)** | `tools/optimize_assets.py` | 全属性校验 + 跨文件引用审计后，完成 `sharedassets19.assets` 内部 **688 份完全重复纹理无损去重**，重写 688 处内部 PPtr 并压缩重建 `.resS`：**纹理载荷减少 59.234 MiB**，`data.unity3d` 压缩包减少 **3.473 MiB**；回读验证 21 个场景、`38_Sleepy_B_L/R`（116 → 58 唯一纹理 ID）与 `Epiroge` 动画事件 100% 一致（A01） |
| **Stage 3 (P2)** | `tools/delta_pilot.py` | 对 `Grenadia_Stand_` 20 张 785×1024 RGBA32 立绘执行固定底图 + 32×32 图块无损差分试点：**原始 RGBA 体积下降 49.37%**，LZ4 差分归档下降 **48.21%**（双双超过 40% 门槛）；正序/倒序/随机 60 次重建**逐像素零误差（A02）** |
| **Stage 4** | `LogicOptModule` | 通过 Harmony Transpiler 零行为偏移优化四大高频方法：`PlayerController.Update`（缓存 `Transform.Find`、守卫 59+ 处冗余 `SetActive`）、`PlayerCollisionController.OnTriggerStay2D`（66 处 `get_tag ==` 原地转译为零分配 `CompareTag`）、`CursorController.Update`（缓存场景名与 `GameObject.Find("GameSystem")`）、`Boss011Controller.Update`（缓存查找并严格保留随机数调用顺序） |

---

## 快速构建与部署

### 环境要求

- Windows（自带 `.NET Framework v4.0.30319\csc.exe`，无需额外安装 .NET SDK）
- Python 3.12（`UnityPy==1.25.4`、`dnfile==0.18.0`、`dncil==1.0.2`、`lz4==4.4.5`、`numpy==2.3.5`）
- [BepInEx 5.x win_x86](https://github.com/BepInEx/BepInEx/releases)（解压至 `deps/bepinex/`）
- 原版游戏目录（默认只读路径 `G:\game\Guns of Succubus 2`）

### 常用命令

```powershell
# 1. 编译优化插件 GOS2Improve.dll
powershell -ExecutionPolicy Bypass -File .\tools\build_plugin.ps1

# 2. 创建隔离基线与分阶段可运行副本 (baseline/, builds/01-story .. 04-logic)
powershell -ExecutionPolicy Bypass -File .\tools\setup_builds.ps1

# 3. 离线全量脚本校验 (S06: 94 份脚本 + 7 组边界合成用例)
python .\tools\validate_scripts.py

# 4. Stage 3 (P1) 无损纹理去重与 UnityFS 重打包验证 (A01)
python .\tools\optimize_assets.py

# 5. Stage 3 (P2) Grenadia_Stand_ 20 张立绘差分试点与 A02 逐像素校验
python .\tools\delta_pilot.py

# 6. 原版目录只读 SHA-256 完整性核验与分阶段构建自检 (R01)
powershell -ExecutionPolicy Bypass -File .\tools\verify_all.ps1
```

### 独立开关与回滚

每个阶段构建目录均自带 `BepInEx/config/com.gos2improve.plugin.cfg` 与 `build_manifest.json`，所有优化项均可逐项开关进行 A/B 对照测试；移除 `winhttp.dll` 或 `BepInEx/plugins/GOS2Improve.dll` 即可瞬间回滚至原版运行时。

---

## 文档索引

- [游戏优化计划](plan/游戏优化计划.md)
- [静态检查依据与复查方法](plan/检查依据.md)
- [优化版验收用例](plan/验收用例.md)
- [技术架构与实现说明](docs/architecture.md)
- [优化实施与离线验收报告](docs/optimization_report.md)
